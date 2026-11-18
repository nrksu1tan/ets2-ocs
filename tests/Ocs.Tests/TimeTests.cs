using System.Globalization;
using Ocs.Core;
using Ocs.Sii;

namespace Ocs.Tests;

// What has to keep happening while the game is closed: loan payments, truck mileage, the freight market.
public class TimeTests
{
    static readonly GameDefs Defs = GameDefs.FromCargo([
        new("nonalco_beer", 0.604, 0, 0.6), new("transmis", 0.735, 0, 0.9), new("post_packag", 0.733, 0, 0.2),
        new("beverages", 0.604, 0, 0.9), new("prosciutto", 0.638, 0, 0.4),
    ]);

    static (SaveSnapshot, Market, Economics) Load()
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        return (snap, Market.Load(snap.Doc), Economics.Load(snap.Doc, Defs));
    }

    static long Amount(BsiiDocument doc, string loanId) => doc.ById(loanId)!.GetLong("amount");

    [SamplesFact]
    public void One_daily_payment_matches_what_the_game_took()
    {
        var (snap, _, _) = Load();
        var plan = Loans.Plan(snap.Doc, snap.GameTime, 30)!;
        Assert.Equal(1, plan.Payments);
        // the game took 13 304 at this payment
        Assert.InRange(plan.Total, 13304 - 5, 13304 + 5);
        // 400 000 over 10 weeks: ceil(400000 / 70) = 5715 a day
        var big = snap.Doc.OfType("bank_loan").Single(l => l.Get("original_amount") == "400000");
        Assert.Equal(199975 - 5715, plan.AmountsAfter[big.Id]);
        // taken 907 game minutes before the payment: not charged yet
        var fresh = snap.Doc.OfType("bank_loan").Single(l => l.Get("time_stamp") == "57422");
        Assert.Equal(100000, plan.AmountsAfter[fresh.Id]);
        // the next payment comes a game day after this one: timer + 86400 s - 30 min
        Assert.Equal(1466.3759 + 86400 - 1800, plan.TimerAfter, 1);
    }

    [SamplesFact]
    public void Without_a_payment_the_timer_still_runs_down()
    {
        var (snap, _, _) = Load();
        var plan = Loans.Plan(snap.Doc, snap.GameTime, 10)!;
        Assert.Equal(0, plan.Payments);
        Assert.Equal(1466.3759 - 600, plan.TimerAfter, 1);
    }

    [SamplesFact]
    public void The_last_installment_is_left_for_the_game()
    {
        var (snap, _, _) = Load();
        var plan = Loans.Plan(snap.Doc, snap.GameTime, 40 * 1440)!;
        foreach (var l in snap.Doc.OfType("bank_loan"))
        {
            long daily = Loans.DailyPrincipal(l.GetLong("original_amount"), int.Parse(l.Get("duration"), CultureInfo.InvariantCulture));
            Assert.InRange(plan.AmountsAfter[l.Id], 1, l.GetLong("amount"));
            if (plan.AmountsAfter[l.Id] < l.GetLong("amount") - 30 * daily) Assert.True(plan.AmountsAfter[l.Id] <= daily);
        }
    }

    [SamplesFact]
    public void Sync_writes_loans_mileage_and_spreads_deliveries_over_the_days()
    {
        var (snap, market, econ) = Load();
        var sim = OfflineSim.Run(snap, market, econ, 4 * 1440, "t", NextJobPolicy.Offline);
        var outp = SyncBuilder.Build(snap, sim);
        var doc = outp.Document;

        Assert.Equal(4, sim.Loans!.Payments);
        Assert.Equal(snap.Money + sim.EstimatedNet - sim.Loans.Total, outp.MoneyAfter);
        foreach (var (id, amount) in sim.Loans.AmountsAfter) Assert.Equal(amount, Amount(doc, id));
        var bank = doc.ById(doc.OfType("economy").Single().Get("bank"))!;
        Assert.Equal((float)sim.Loans.TimerAfter, float.Parse(bank.Get("payment_timer"), CultureInfo.InvariantCulture));

        foreach (var p in sim.Drivers.Where(p => p.Outcome is DriverOutcome.NewJobInProgress or DriverOutcome.Idle && p.Completed.Count > 0))
        {
            var truck = TruckOf(snap.Doc, p.Driver.Id)!;
            int km = p.Completed.Sum(c => c.Offer.DistanceKm);
            Assert.Equal(truck.GetLong("odometer") + km, doc.ById(truck.Id)!.GetLong("odometer"));
            Assert.Equal(truck.GetLong("integrity_odometer") + km, doc.ById(truck.Id)!.GetLong("integrity_odometer"));
        }
        // the owner's own truck is never touched
        var own = TruckOf(snap.Doc, "driver.236");
        if (own != null) Assert.Equal(own.GetLong("odometer"), doc.ById(own.Id)!.GetLong("odometer"));

        int today = (int)(snap.GameTime / 1440);
        var days = doc.OfType("profit_log_entry").Where(e => !snap.Doc.OfType("profit_log_entry").Any(o => o.Id == e.Id))
            .Select(e => int.Parse(e.Get("timestamp_day"), CultureInfo.InvariantCulture)).Distinct().ToList();
        Assert.True(days.Count > 1, "deliveries of four days are booked on more than one day");
        Assert.All(days, d => Assert.InRange(d, today - 4, today));
    }

    static SiiUnit? TruckOf(BsiiDocument doc, string driver)
    {
        var g = doc.OfType("garage").FirstOrDefault(x => x.GetArray("drivers").Contains(driver));
        if (g == null) return null;
        int i = Array.IndexOf(g.GetArray("drivers"), driver);
        var v = g.GetArray("vehicles");
        return i < v.Length && v[i] != "null" ? doc.ById(v[i]) : null;
    }

    [SamplesFact]
    public void Drivers_share_the_market_and_it_renews()
    {
        var (snap, market, econ) = Load();
        var sim = OfflineSim.Run(snap, market, econ, 10 * 1440, "t", NextJobPolicy.Offline);
        var jobs = sim.Drivers.SelectMany(p => p.Completed.Concat(p.Current is { } c ? [c] : [])).Where(j => !j.Native).ToList();
        // an offer that was on the market when the game closed is taken once at most
        var fromSave = jobs.Where(j => j.Offer.Origin == "market").Select(j => j.Offer with { Origin = "" }).ToList();
        Assert.Equal(fromSave.Count, fromSave.Distinct().Count());
        // over ten days drivers also get offers that appeared later
        Assert.Contains(jobs, j => j.Offer.Origin == JobOffer.Regenerated);
        // the same market route is not taken over and over (routes the game itself gave a driver may come back)
        var routes = jobs.Where(j => !j.Empty && j.Offer.Origin != "history").GroupBy(j => (j.Offer.SourceCompany, j.Offer.TargetCompany, j.Offer.Cargo));
        Assert.All(routes, g => Assert.True(g.Count() <= 3, $"{g.Key} taken {g.Count()} times"));
    }

    [SamplesFact]
    public void Longer_absence_keeps_what_already_happened()
    {
        var (snap, market, econ) = Load();
        var a = OfflineSim.Run(snap, market, econ, 2 * 1440, "seed", NextJobPolicy.Offline);
        var b = OfflineSim.Run(snap, Market.Load(snap.Doc), econ, 3 * 1440, "seed", NextJobPolicy.Offline);
        foreach (var pa in a.Drivers)
        {
            var pb = b.Drivers.Single(x => x.Driver.Id == pa.Driver.Id);
            for (int i = 0; i < pa.Completed.Count; i++)
                Assert.Equal(Describe(pa.Completed[i]), Describe(pb.Completed[i]));
        }
        static string Describe(OfflineJob j) => $"{j.Offer.SourceCompany}>{j.Offer.TargetCompany}:{j.Offer.Cargo}@{j.Schedule.Start}";
    }
}
