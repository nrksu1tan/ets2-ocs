using Ocs.Core;
using Ocs.Sii;

namespace Ocs.Tests;

public class SkillTests
{
    static readonly SkillDefs Rules = new();

    [SamplesFact]
    public void Level_from_xp_equals_skill_points_of_every_real_driver()
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        Assert.Equal(9, snap.Drivers.Count);
        foreach (var d in snap.Drivers)
        {
            var s = DriverSkills.From(d.AllFields);
            int points = DriverSkills.All.Sum(k => s[k]);
            Assert.True(s.Level(Rules) == points, $"{d.Id}: level {s.Level(Rules)} vs {points} skill points (xp {s.Xp})");
        }
    }

    [Fact]
    public void Level_up_goes_to_the_policy_skill_then_to_the_next_one()
    {
        var s = new DriverSkills(0, 5, 0, 0, 0, 0, Xp: 0, Policy: 4);
        long toNext = NextLevelXp(s);
        var (a, g) = s.AddXp(toNext, Rules, 1);
        Assert.Equal((Skill.LongDist, 6), (g.Single().Skill, a.LongDist));
        var (b, g2) = a.AddXp(NextLevelXp(a), Rules, 2);
        Assert.Equal((Skill.Valuable, 1), (g2.Single().Skill, b.Valuable));
        var u = new DriverSkills(0, 0, 0, 0, 0, 0, 0, Policy: 6);
        Assert.Equal(Skill.Urgent, u.AddXp(NextLevelXp(u), Rules, 1).Gains.Single().Skill);
    }

    static long NextLevelXp(DriverSkills s)
    {
        long xp = 1;
        while (Rules.Level(s.Xp + xp) == Rules.Level(s.Xp)) xp += 50;
        return xp;
    }

    [Fact]
    public void Distance_cap_and_bonuses_follow_skill_data()
    {
        Assert.Equal(400, Rules.MaxDistance(0));
        Assert.Equal(4000, Rules.MaxDistance(6));
        var defs = GameDefs.FromCargo([new("nonalco_beer", 0.604, 0, 0.6), new("glass", 0.5, 0, 0.9), new("acetylene", 0.266, 2, 0)]);
        var ld6 = new DriverSkills(0, 6, 0, 1, 1, 0, 0, 4);
        Assert.Equal([Skill.LongDist], SkillRules.Used(ld6, defs, "nonalco_beer", 1854, 0));
        Assert.Equal([Skill.LongDist, Skill.Urgent, Skill.Fragile], SkillRules.Used(ld6, defs, "glass", 1854, 1));
        Assert.Equal(0.30 + 0.05 + 0.05, SkillRules.RevenueBonus(ld6, Rules, [Skill.LongDist, Skill.Urgent, Skill.Fragile]), 6);
        Assert.False(defs.DriverMayHaul(1, "acetylene"));
        Assert.True(defs.DriverMayHaul(2, "acetylene"));
    }

    [Fact]
    public void Xp_matches_what_the_game_gave_in_E4_within_one_percent()
    {
        long xp = SkillRules.Xp(Rules, 1854, [Skill.LongDist]);
        Assert.InRange(xp, 38615 - 36278 - 25, 38615 - 36278 + 25);
    }

    [SamplesFact]
    public void Offline_jobs_respect_the_long_distance_rank_and_skilled_drivers_get_skilled_jobs()
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        var econ = Economics.Load(snap.Doc, GameDefs.FromCargo([]));
        var market = Market.Load(snap.Doc);
        int longJobs = 0, all = 0;
        for (int seed = 0; seed < 40; seed++)
        {
            var sim = OfflineSim.Run(snap, market, econ, 4320, "s" + seed, NextJobPolicy.Offline);
            foreach (var p in sim.Drivers)
                foreach (var j in p.Completed.Where(j => !j.Native).Append(p.Current).OfType<OfflineJob>().Where(j => !j.Native))
                {
                    var sk = DriverSkills.From(p.Driver.AllFields);
                    if (j.Offer.Origin != JobOffer.OverRange)
                        Assert.True(j.Offer.DistanceKm <= econ.MaxKm(p.SkillsAfter) , $"{p.Driver.Id} got {j.Offer.DistanceKm} km");
                    if (sk.LongDist == 6) { all++; if (j.Offer.DistanceKm > 400) longJobs++; }
                }
        }
        Assert.True(all > 20);
        Assert.True(longJobs >= all * 0.7, $"long-distance drivers got {longJobs}/{all} jobs over 400 km");
    }

    [SamplesFact]
    public void The_player_and_his_driver_unit_are_never_changed()
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        var econ = Economics.Load(snap.Doc, GameDefs.FromCargo([]));
        var sim = OfflineSim.Run(snap, Market.Load(snap.Doc), econ, 4320, "p", NextJobPolicy.Offline);
        var outp = SyncBuilder.Build(snap, sim);
        var doc = snap.Doc;
        var player = doc.ById(doc.OfType("economy").Single().Get("player"))!;
        var playerDriver = doc.OfType("driver_player").Single();
        Assert.DoesNotContain(sim.Drivers, d => d.Driver.Id == playerDriver.Id);
        var touched = outp.Editor.ChangedFields.Select(c => c.UnitId).ToHashSet();
        Assert.DoesNotContain(player.Id, touched);
        Assert.DoesNotContain(playerDriver.Id, touched);
        Assert.DoesNotContain(playerDriver.Get("profit_log"), touched);
        var after = outp.Document;
        Assert.Equal(SiiText.Unit(player), SiiText.Unit(after.ById(player.Id)!));
        Assert.Equal(SiiText.Unit(playerDriver), SiiText.Unit(after.ById(playerDriver.Id)!));
    }
}
