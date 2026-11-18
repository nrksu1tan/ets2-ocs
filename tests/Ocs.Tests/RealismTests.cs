using Ocs.Core;
using Ocs.Sii;

namespace Ocs.Tests;

public class RealismTests
{
    static readonly GameDefs Defs = GameDefs.FromCargo([
        new("nonalco_beer", 0.604, 0, 0.6), new("transmis", 0.735, 0, 0.9), new("post_packag", 0.733, 0, 0.2),
        new("beverages", 0.604, 0, 0.9), new("prosciutto", 0.638, 0, 0.4),
    ]);

    static (SaveSnapshot, Market, Economics) Load(IReadOnlySet<string>? exclude = null)
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        return (snap, Market.Load(snap.Doc), Economics.Load(snap.Doc, Defs, exclude));
    }

    [SamplesFact]
    public void Cargo_damage_keeps_the_average_payment()
    {
        var (_, _, econ) = Load();
        var sk = econ.SkillsOf("driver.108");
        var avg = econ.Estimate("driver.108", sk, "post_packag", 1854, 52, 0);
        double sum = 0;
        const int n = 1000;
        for (int i = 0; i < n; i++)
            sum += econ.WithDamage("driver.108", sk, avg, econ.CargoDamage(sk, (i + 0.5) / n)).Revenue;
        Assert.InRange(sum / n, avg.Revenue * 0.995, avg.Revenue * 1.005);
        Assert.True(econ.WithDamage("driver.108", sk, avg, 5).Revenue < econ.WithDamage("driver.108", sk, avg, 0).Revenue);
    }

    [SamplesFact]
    public void Empty_run_home_is_written_like_the_game_writes_it()
    {
        var (snap, market, econ) = Load();
        SimResult? sim = null;
        DriverPlan? plan = null;
        for (int seed = 0; seed < 200 && plan == null; seed++)
        {
            sim = OfflineSim.Run(snap, market, econ, 7 * 1440, "seed" + seed, NextJobPolicy.Offline);
            plan = sim.Drivers.FirstOrDefault(d => d.Completed.Any(j => j.Empty));
        }
        Assert.NotNull(plan);
        var empty = plan!.Completed.First(j => j.Empty);
        Assert.Equal(plan.Driver.Hometown, empty.Offer.TargetCity);
        Assert.Equal(0, empty.Pay.Revenue);
        Assert.Equal(0, empty.Xp);
        Assert.True(empty.Pay.Fuel > 0);
        int i = plan.Completed.ToList().IndexOf(empty);
        Assert.Equal(plan.Completed[i - 1].Offer.TargetCity, empty.Offer.SourceCity);
        Assert.Equal(empty.Schedule.End + JobSchedule.SearchMinutes, plan.Completed.ElementAtOrDefault(i + 1)?.Schedule.Start
            ?? (plan.Current?.Schedule.Start ?? empty.Schedule.End + JobSchedule.SearchMinutes));

        var outp = SyncBuilder.Build(snap, sim!);
        Assert.Equal(snap.Money + sim!.MoneyChange, outp.MoneyAfter);
        var log = outp.Document.ById(outp.Document.ById(plan.Driver.Id)!.Get("profit_log"))!;
        var written = log.GetArray("stats_data").Select(outp.Document.ById).OfType<SiiUnit>()
            .Single(e => e.Get("distance_on_job") == "false" && e.Get("distance") == empty.Offer.DistanceKm.ToString()
                         && e.Get("destination_city") == empty.Offer.TargetCity);
        Assert.Equal("0", written.Get("revenue"));
        Assert.Equal("0", written.Get("wage"));
        Assert.Equal("", written.Get("cargo"));
        Assert.Equal(empty.Pay.Fuel.ToString(), written.Get("fuel"));
    }

    [SamplesFact]
    public void Entries_written_by_ocs_are_left_out_of_the_calibration()
    {
        var (snap, market, econ) = Load();
        var sim = OfflineSim.Run(snap, market, econ, 4320, "t", NextJobPolicy.Offline);
        var outp = SyncBuilder.Build(snap, sim);
        Assert.NotEmpty(outp.WrittenEntries);

        var path = Path.Combine(Path.GetTempPath(), "ocs-calib-" + Guid.NewGuid().ToString("N") + ".bsii");
        try
        {
            File.WriteAllBytes(path, outp.Document.Payload);
            var polluted = Economics.Load(BsiiDocument.Load(path), Defs);
            var clean = Economics.Load(BsiiDocument.Load(path), Defs, outp.WrittenEntries.ToHashSet());
            Assert.True(polluted.History.Count > econ.History.Count);
            Assert.Equal(econ.History.Count, clean.History.Count);
            Assert.Equal(econ.RevenueFactor("driver.108"), clean.RevenueFactor("driver.108"), 9);
        }
        finally { File.Delete(path); }
    }

    [SamplesFact]
    public void Compatibility_check_passes_on_the_tested_version_only()
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        var ok = GameCompat.Check(snap, "1.62.3.3", GameCompat.SaveVersion(Samples.Info("autosave")));
        Assert.True(ok.Ok, string.Join("; ", ok.Problems));
        Assert.True(ok.Tested);
        Assert.Equal("105", ok.SaveVersion);
        Assert.False(GameCompat.Check(snap, "1.63.1.0", "105").Tested);
        Assert.False(GameCompat.Check(snap, "1.62.3.3", "106").Tested);
    }
}
