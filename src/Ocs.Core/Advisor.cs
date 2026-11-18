using System.Globalization;
using Ocs.Sii;

namespace Ocs.Core;

public enum AdviceKind { NoTruck, TruckBroken, LongIdle, NoJobs, Loans, Overdraft }

public sealed record Advice(AdviceKind Kind, string? DriverId, string Text);

public static class Advisor
{
    public const int LongIdleMinutes = 24 * 60;

    public static List<Advice> For(SaveSnapshot snap, SimResult? sim, long balanceAfter, Currency cur, Func<string, string> city)
    {
        var list = new List<Advice>();
        foreach (var d in snap.Drivers)
        {
            var num = Loc.T("№", "#") + d.Id.Replace("driver.", "");
            var plan = sim?.Drivers.FirstOrDefault(p => p.Driver.Id == d.Id);
            bool working = plan?.Current != null || plan?.EmptyRun != null || d.Job is { Cargo: not "null" };
            if (d.UndrivableTimer is not ("0" or ""))
                list.Add(new(AdviceKind.TruckBroken, d.Id, Loc.T($"{num}: грузовик не на ходу — водитель простаивает, нужен ремонт",
                    $"{num}: truck not drivable — the driver is idle, needs repair")));
            else if (!working && HasNoTruck(snap, d))
                list.Add(new(AdviceKind.NoTruck, d.Id, Loc.T($"{num}: нет грузовика в гараже {city(d.Garage.Replace("garage.", ""))} — водитель простаивает",
                    $"{num}: no truck in the {city(d.Garage.Replace("garage.", ""))} garage — the driver is idle")));
            else if (!working && int.TryParse(d.ReadinessTimer, out var idle) && idle >= LongIdleMinutes)
                list.Add(new(AdviceKind.LongIdle, d.Id, Loc.T($"{num}: без работы уже {idle / 60} игровых ч",
                    $"{num}: without work for {idle / 60} game hours")));
            if (plan is { NoJobs: true })
                list.Add(new(AdviceKind.NoJobs, d.Id, Loc.T($"{num}: {plan.Note}", $"{num}: {plan.Note}")));
        }

        long daily = DailyLoanPayment(snap.Doc, snap.GameTime);
        if (daily > 0 && balanceAfter < daily * 2)
            list.Add(new(AdviceKind.Loans, null, Loc.T(
                $"Платёж по кредитам ≈ {cur.Format(daily)} в игровой день, а на счету будет {cur.Format(balanceAfter)} — может не хватить",
                $"Loan payments ≈ {cur.Format(daily)} per game day, the balance will be {cur.Format(balanceAfter)} — it may not be enough")));
        var bank = snap.Doc.ById(snap.Doc.OfType("economy").Single().Get("bank"));
        if (bank?.Get("overdraft") == "true")
            list.Add(new(AdviceKind.Overdraft, null, Loc.T("Счёт в овердрафте", "The account is overdrawn")));
        return list;
    }

    static bool HasNoTruck(SaveSnapshot snap, DriverSnapshot d)
    {
        var garage = snap.Doc.ById(d.Garage);
        if (garage == null) return true;
        int slot = Array.IndexOf(garage.GetArray("drivers"), d.Id);
        var vehicles = garage.GetArray("vehicles");
        return slot < 0 || slot >= vehicles.Length || vehicles[slot] == "null";
    }

    public static long DailyLoanPayment(BsiiDocument doc, long gameTime) => Loans.DailyPayment(doc, gameTime);
}
