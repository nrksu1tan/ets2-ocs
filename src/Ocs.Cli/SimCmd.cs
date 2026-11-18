using Ocs.Core;
using Ocs.Sii;

namespace Ocs.Cli;

static class SimCmd
{
    public static void Run(string gameSii, long minutes, string policy)
    {
        var snap = SaveSnapshot.Load(gameSii);
        var market = Market.Load(snap.Doc);
        var defs = GameDefs.Load();
        var econ = Economics.Load(snap.Doc, defs);
        Console.WriteLine($"defs: {defs.Source}; K company/108 = {econ.RevenueFactor("x"):F3}/{econ.RevenueFactor("driver.108"):F3}");
        Console.WriteLine($"base game_time {snap.GameTime}, money {snap.Money}, market offers {market.Count}, history entries {econ.History.Count} ({econ.History.Count(h => h.DriverId != null)} with driver)");
        var sim = OfflineSim.Run(snap, market, econ, minutes, "test", Enum.Parse<NextJobPolicy>(policy, true));
        foreach (var p in sim.Drivers)
        {
            Console.WriteLine($"\n{p.Driver.Id} [{p.Outcome}] {p.Note}");
            var sk = p.SkillsBefore;
            Console.WriteLine($"  level {sk.Level(defs.Skills)} xp {sk.Xp}, policy {sk.Policy} ({DriverSkills.PolicyName(sk.Policy)}), ADR {sk.Adr} LD {sk.LongDist} VAL {sk.Valuable} URG {sk.Urgent} FRG {sk.Fragile} ECO {sk.Eco}, max km {econ.MaxKm(sk)}");
            foreach (var g in p.Gains) Console.WriteLine($"  LEVEL UP after job #{g.JobSeq}: {DriverSkills.Name(g.Skill)} -> {g.NewRank}");
            foreach (var c in p.Completed)
                Console.WriteLine($"  done #{c.Seq} {c.Offer.SourceCity}->{c.Offer.TargetCity} {c.Offer.CargoToken} {c.Offer.DistanceKm}km urg{c.Offer.Urgency} [{c.Offer.Origin}] net {c.Pay.Net} xp {c.Xp} dmg {c.DamagePct}% skills[{string.Join(",", c.Skills)}]");
            if (p.Current is { } cur)
                Console.WriteLine($"  now  #{cur.Seq} {cur.Offer.SourceCity}->{cur.Offer.TargetCity} {cur.Offer.CargoToken} {cur.Offer.DistanceKm}km [{cur.Offer.Origin}] {cur.Schedule.Progress(sim.VirtualNow):P0}, left {cur.Schedule.End - sim.VirtualNow} min, phase {p.PhaseAtEnd}");
        }
        var outp = SyncBuilder.Build(snap, sim);
        Console.WriteLine($"\nsync OK: {outp.Editor.ChangedFields.Count} field changes, +{outp.Editor.AddedUnits.Count} units, -{outp.Editor.RemovedUnits.Count} units, money {outp.MoneyBefore} -> {outp.MoneyAfter}");
        foreach (var s in outp.Summary) Console.WriteLine("  " + s);
    }
}
