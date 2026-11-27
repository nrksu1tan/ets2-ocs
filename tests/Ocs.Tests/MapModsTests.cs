using Ocs.Core;

namespace Ocs.Tests;

// The map's truck position, the mod list and the forecast's building blocks.
public class MapModsTests
{
    [Fact]
    public void Route_progress_stands_still_during_rest()
    {
        // 1000 km from a fresh shift: 660 min driving, 540 rest, the rest of the road, delivery
        var s = JobSchedule.Build(0, 0, 1000, 0);
        int drive = JobSchedule.DriveMinutesFor(1000);
        Assert.Equal(0, s.RouteProgress(0));
        Assert.Equal(660.0 / drive, s.RouteProgress(660), 6);
        Assert.Equal(660.0 / drive, s.RouteProgress(660 + 300), 6);   // asleep
        Assert.Equal(660.0 / drive, s.RouteProgress(660 + 540), 6);   // just woke up
        Assert.Equal(1, s.RouteProgress(s.End));
        Assert.Equal(1, s.RouteProgress(s.End + 1000));
        Assert.True(s.RouteProgress(660 + 540 + 10) > s.RouteProgress(660 + 540));
    }

    [Fact]
    public void Route_progress_when_the_shift_is_used_up_starts_with_rest()
    {
        var s = JobSchedule.Build(100, JobSchedule.ShiftMinutes, 200, 0);
        Assert.Equal(0, s.RouteProgress(100 + 300));
        Assert.True(s.RouteProgress(100 + JobSchedule.RestMinutes + 60) > 0);
        Assert.Equal(1, s.RouteProgress(s.End));
    }

    [Fact]
    public void Active_mods_are_read_with_their_names_in_order()
    {
        var sii = "profile : _nameless.1 {\n active_mods: 3\n" +
                  " active_mods[0]: \"mod_workshop_package.000000002A84AE38|Realistic Truck Physics Mod v9.0.3 (by Frkn64)\"\n" +
                  " active_mods[1]: \"vaz_2106|\\xd0\\x92\\xd0\\x90\\xd0\\x97\"\n" +
                  " active_mods[2]: \"plain\"\n}\n";
        var mods = Mods.ParseActive(sii);
        Assert.Equal(3, mods.Count);
        Assert.Equal(("mod_workshop_package.000000002A84AE38", "Realistic Truck Physics Mod v9.0.3 (by Frkn64)"), mods[0]);
        Assert.Equal(("vaz_2106", "ВАЗ"), mods[1]);
        Assert.Equal(("plain", "plain"), mods[2]);
    }

    [Theory]
    [InlineData("1.62.*", "1.62.3.3", true)]
    [InlineData("1.62", "1.62.3.3", true)]
    [InlineData("1.62.3.3", "1.62.3.3", true)]
    [InlineData("1.6.*", "1.62.3.3", false)]
    [InlineData("1.48.*", "1.62.3.3", false)]
    [InlineData("*", "1.62.3.3", false)]
    public void Version_patterns(string pattern, string game, bool fits) => Assert.Equal(fits, Mods.Matches(pattern, game));

    [Fact]
    public void Workshop_mods_are_found_by_their_decimal_id_and_judged_by_versions_sii()
    {
        var root = Path.Combine(Path.GetTempPath(), "ocs-mods-" + Guid.NewGuid().ToString("N"));
        try
        {
            var profile = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
            var docs = Directory.CreateDirectory(Path.Combine(root, "docs")).FullName;
            var ws = Directory.CreateDirectory(Path.Combine(root, "lib", "steamapps", "workshop", "content", "227300", "713338424")).FullName;
            Directory.CreateDirectory(Path.Combine(docs, "mod"));
            File.WriteAllText(Path.Combine(ws, "versions.sii"),
                "SiiNunit\n{\npackage_version_info : .latest {\n compatible_versions[]: \"1.61.*\"\n compatible_versions[]: \"1.62.*\"\n}\n}\n");
            File.WriteAllText(Path.Combine(docs, "mod", "old_car.scs"), "not a zip");
            File.WriteAllText(Path.Combine(profile, "profile.sii"),
                "SiiNunit\n{\nuser_profile : x {\n active_mods: 2\n" +
                " active_mods[0]: \"mod_workshop_package.000000002A84AE38|Physics\"\n" +
                " active_mods[1]: \"mod_workshop_package.0000000000000001|Gone\"\n}\n}\n");

            var mods = Mods.Read(profile, docs, [Path.Combine(root, "lib")]);
            Assert.Equal(3, mods.Count);
            Assert.Equal(ModFit.Fits, mods[0].FitFor("1.62.3.3"));
            Assert.Equal(ModFit.Outdated, mods[0].FitFor("1.63.0.1"));
            Assert.Equal(ModFit.Missing, mods[1].FitFor("1.62.3.3"));
            Assert.False(mods[2].Active);
            Assert.Equal(ModFit.Unknown, mods[2].FitFor("1.62.3.3"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Every_base_game_city_has_coordinates()
    {
        string[] baseGame = ["aberdeen", "amsterdam", "bern", "berlin", "sheffield", "salzburg", "prague", "wien", "verona", "groningen",
            "luxembourg", "rostock", "klagenfurt", "werlte", "winsen", "travemunde", "ijmuiden", "felixstowe", "harwich", "zurich"];
        foreach (var c in baseGame) Assert.True(CityCoords.TryGet(c, out _), c);
        Assert.All(CityCoords.All.Values, p => { Assert.InRange(p.Lat, 34, 72); Assert.InRange(p.Lon, -11, 32); });
    }
}
