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
            var s = DriverSkills.From(d.AllFields, Rules);
            int points = DriverSkills.All.Sum(k => s[k]);
            Assert.True(s.Level(Rules) == points, $"{d.Id}: level {s.Level(Rules)} vs {points} skill points (xp {s.Xp})");
        }
    }

    [SamplesFact]
    public void Adr_is_a_class_mask_in_every_driver_of_the_save_hire_pool_included()
    {
        var doc = SaveSnapshot.Load(Samples.Game("autosave")).Doc;
        var units = doc.OfType("driver_ai").ToList();
        Assert.Contains(units, u => u.Get("adr") == "3");
        foreach (var u in units)
        {
            var s = DriverSkills.From(u.Fields.Where(f => !f.IsArray).ToDictionary(f => f.Name, f => f.Value), Rules);
            Assert.True(s.Level(Rules) == DriverSkills.All.Sum(k => s[k]), $"{u.Id}: adr {u.Get("adr")}, level {s.Level(Rules)}");
            Assert.Equal(int.Parse(u.Get("adr")), DriverSkills.AdrMask(int.Parse(u.Get("adr")), s.Adr));
        }
    }

    [Fact]
    public void Adr_reads_as_the_number_of_classes_and_writes_as_their_mask()
    {
        DriverSkills Read(int adr, int longDist, int level) => DriverSkills.From(new Dictionary<string, string>
        {
            ["adr"] = adr.ToString(), ["long_dist"] = longDist.ToString(), ["experience_points"] = XpOfLevel(level).ToString(),
        }, Rules);
        Assert.Equal(3, Read(7, 0, 3).Adr);
        Assert.Equal(2, Read(3, 1, 3).Adr);
        Assert.Equal(1, Read(1, 0, 1).Adr);
        // written by OCS up to 0.3.0 as the rank: the level only adds up that way
        Assert.Equal(4, Read(4, 4, 8).Adr);
        Assert.Equal(2, Read(2, 1, 3).Adr);
        // the same raw values in a driver whose level adds up as a mask
        Assert.Equal(1, Read(4, 4, 5).Adr);
        Assert.Equal(1, Read(2, 0, 1).Adr);

        Assert.Equal(1, DriverSkills.AdrMask(0, 1));
        Assert.Equal(7, DriverSkills.AdrMask(3, 3));
        Assert.Equal(15, DriverSkills.AdrMask(7, 4));
        Assert.Equal(15, DriverSkills.AdrMask(4, 4));
        Assert.Equal(7, DriverSkills.AdrMask(7, 3));
        Assert.Equal(63, DriverSkills.AdrMask(31, 6));
    }

    static long XpOfLevel(int level)
    {
        long xp = 0;
        while (Rules.Level(xp) < level && xp < 10_000_000) xp += 10;
        Assert.Equal(level, Rules.Level(xp));
        return xp;
    }

    [SamplesFact]
    public void A_driver_with_three_adr_classes_syncs_and_an_adr_gain_is_written_as_a_mask()
    {
        var src = SaveSnapshot.Load(Samples.Game("autosave"));
        var ed = new PayloadEditor(src.Doc);
        foreach (var d in src.Drivers)
        {
            var u = src.Doc.ById(d.Id)!;
            ed.SetValue(u, "adr", "7");
            ed.SetValue(u, "training_policy", "3");
            // keep the level equal to the skill points: ADR rank 3 instead of what the driver had
            var s = DriverSkills.From(d.AllFields, Rules);
            int points = DriverSkills.All.Where(k => k != Skill.Adr).Sum(k => s[k]) + 3;
            ed.SetValue(u, "experience_points", XpOfLevel(points).ToString());
        }
        var dir = Directory.CreateTempSubdirectory("ocs-adr-");
        try
        {
            var path = Path.Combine(dir.FullName, "game.sii");
            File.WriteAllBytes(path, ed.Apply());
            var snap = SaveSnapshot.Load(path);
            var econ = Economics.Load(snap.Doc, GameDefs.FromCargo([]));
            Assert.All(snap.Drivers, d => Assert.Equal(3, econ.SkillsOf(d.Id).Adr));
            var sim = OfflineSim.Run(snap, Market.Load(snap.Doc), econ, 7 * 1440, "adr", NextJobPolicy.Offline);
            Assert.Contains(sim.Drivers, p => p.SkillsAfter.Adr > 3);
            var outp = SyncBuilder.Build(snap, sim);
            foreach (var p in sim.Drivers)
                Assert.Equal(((1 << p.SkillsAfter.Adr) - 1).ToString(), outp.Document.ById(p.Driver.Id)!.Get("adr"));
        }
        finally { dir.Delete(true); }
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
                    var sk = DriverSkills.From(p.Driver.AllFields, Rules);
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
