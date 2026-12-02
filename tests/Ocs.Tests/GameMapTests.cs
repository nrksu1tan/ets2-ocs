using Ocs.Core;
using static Ocs.Core.GameMapBuilder;

namespace Ocs.Tests;

public class GameMapTests
{
    // A mainland road 1-2-3-4 along x (3 pieces of 1000), an island road 10-11, a ferry 4 <-> 10,
    // and a long way round by road from 4 to 11 (9000).
    static Parts Sample()
    {
        var p = new Parts();
        p.Roads.Add(new(1001, 1, 2, [0, 0, 500, 0, 1000, 0], 1000));
        p.Roads.Add(new(1002, 2, 3, [1000, 0, 2000, 0], 1000));
        p.Roads.Add(new(1003, 3, 4, [2000, 0, 3000, 0], 1000));
        p.Roads.Add(new(1004, 10, 11, [0, 5000, 1000, 5000], 1000));
        p.Roads.Add(new(1005, 4, 11, [3000, 0, 3000, 5000, 1000, 5000], 9000));
        // one-node prefabs: the yards and the ports
        p.Junctions.Add(new(200, [1], [0, 0]));
        p.Junctions.Add(new(201, [4], [3000, 0]));
        p.Junctions.Add(new(202, [11], [1000, 5000]));
        p.Junctions.Add(new(300, [4], [3000, 0]));
        p.Junctions.Add(new(301, [10], [0, 5000]));
        p.Yards.Add(new("c1", "a", 200, 0, 0));
        p.Yards.Add(new("c2", "b", 201, 3000, 0));
        p.Yards.Add(new("c3", "c", 202, 1000, 5000));
        p.Ports.Add(new("p1", 300, 3000, 0));
        p.Ports.Add(new("p2", 301, 0, 5000));
        p.Ferries.Add(new("p1", "p2", []));
        p.Cities.Add(new("a", 10, 10, true));
        p.Cities.Add(new("a", 900, 900, false));
        p.BackdropCentre = (0, 0);
        p.BackdropSize = (10000, 10000);
        return p;
    }

    [Fact]
    public void Road_pieces_between_junctions_become_one_edge()
    {
        var map = Build(Sample());
        // nodes 2 and 3 are only links in a chain; 1, 4, 10, 11 stay
        Assert.Equal(4, map.NodeCount);
        Assert.Equal(1, map.EdgeKind.Count(k => k == MapEdgeKind.Ferry));
        var route = map.Route("c1.a", "a", "c2.b", "b", ferries: false)!;
        Assert.Equal(3000, route.Length, 1);
        Assert.Empty(route.Ferries);
        // the straight pieces lose their middle points
        Assert.Equal(2, route.Count);
    }

    [Fact]
    public void Ferries_are_taken_only_when_asked_or_when_there_is_no_road()
    {
        var map = Build(Sample());
        var byRoad = map.Route("c1.a", "a", "c3.c", "c", ferries: false)!;
        Assert.Empty(byRoad.Ferries);
        Assert.Equal(3000 + 7000, byRoad.Length, 1);

        var byBoat = map.Route("c1.a", "a", "c3.c", "c", ferries: true)!;
        Assert.Single(byBoat.Ferries);
        Assert.True(byBoat.Length < byRoad.Length);

        var parts = Sample();
        parts.Roads.RemoveAll(r => r.Uid == 1005);
        var island = Build(parts).Route("c1.a", "a", "c3.c", "c", ferries: false);
        Assert.NotNull(island);
        Assert.Single(island!.Ferries);
    }

    [Fact]
    public void A_city_is_where_its_main_area_is_and_routes_fall_back_to_it()
    {
        var map = Build(Sample());
        Assert.Equal((10f, 10f), map.Cities["a"]);
        // an unknown yard starts at the city's nearest junction
        var route = map.Route("unknown.a", "a", "c2.b", "b", ferries: false)!;
        Assert.Equal(3000, route.Length, 1);
        Assert.Null(map.Route(null, "nowhere", "c2.b", "b", ferries: false));
    }

    [Fact]
    public void Route_point_at_a_share_of_the_way()
    {
        var r = new MapRoute([0, 0, 10, 0, 10, 10]);
        Assert.Equal(20, r.Length, 3);
        Assert.Equal((0f, 0f, 0), r.At(0));
        Assert.Equal((10f, 0f, 1), r.At(0.5));
        var (x, z, i) = r.At(0.75);
        Assert.Equal(10, x, 3);
        Assert.Equal(5, z, 3);
        Assert.Equal(1, i);
        Assert.Equal((10f, 10f, 1), r.At(2));
    }

    [Fact]
    public void Simplify_keeps_the_bends()
    {
        List<float> line = [0, 0, 1, 0.1f, 2, 0, 3, 0, 3, 5];
        Assert.Equal([0, 0, 3, 0, 3, 5], Simplify(line, 0.5f));
        Assert.Equal(line, Simplify(line, 0));
    }

    [Fact]
    public void Map_file_round_trip_and_damaged_files()
    {
        var map = Build(Sample());
        var file = Path.Combine(Path.GetTempPath(), "ocs-map-" + Guid.NewGuid().ToString("N") + ".bin");
        try
        {
            map.Save(file);
            var back = GameMap.TryLoad(file)!;
            Assert.Equal(map.NodeCount, back.NodeCount);
            Assert.Equal(map.EdgeKind, back.EdgeKind);
            Assert.Equal(map.Anchors.OrderBy(a => a.Key), back.Anchors.OrderBy(a => a.Key));
            Assert.Equal(map.BackdropSize, back.BackdropSize);
            Assert.Equal(map.Route("c1.a", "a", "c3.c", "c", true)!.Length, back.Route("c1.a", "a", "c3.c", "c", true)!.Length);

            var bytes = File.ReadAllBytes(file);
            File.WriteAllBytes(file, bytes[..(bytes.Length / 2)]);
            Assert.Null(GameMap.TryLoad(file));
            File.WriteAllBytes(file, [1, 2, 3]);
            Assert.Null(GameMap.TryLoad(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Ferry_lines_and_the_map_picture_come_from_the_game_defs()
    {
        var line = GameMapReader.ParseFerry("""
            SiiNunit
            {
            ferry_connection : conn.ancona.trieste {
            	time: 620
            	connection_positions[0]: (2818304, 0, 9998336)
            	connection_positions[1]: (2348544, 0, 8771584)
            }
            }
            """)!;
        Assert.Equal("ancona", line.From);
        Assert.Equal("trieste", line.To);
        Assert.Equal([11009f, 39056f, 9174f, 34264f], line.Via);
        Assert.Null(GameMapReader.ParseFerry("nothing here"));

        var parts = new Parts();
        GameMapReader.ReadBackdrop("\tui_map_center:\t(-13500.0, -4950.0)\t# in editor coordinates\n\tui_map_size:\t(5308.2, 5200.0)\t# map texture in real km\n", parts);
        Assert.Equal((-13500f, -4950f), parts.BackdropCentre);
        Assert.Equal(5308.2f * 1000 / 19, parts.BackdropSize.W, 1);
        Assert.Equal(5200f * 1000 / 19, parts.BackdropSize.H, 1);
    }
}

public class SteamConfigTests
{
    const string Vdf = """
        "UserLocalConfigStore"
        {
        	"Software"
        	{
        		"Valve"
        		{
        			"Steam"
        			{
        				"apps"
        				{
        					"270880"
        					{
        						"LaunchOptions"		"-other"
        					}
        					"227300"
        					{
        						"LastPlayed"		"1795984180"
        						"LaunchOptions"		"\"C:\\Games\\OCS\\OCS.exe\" --sync %command%"
        					}
        				}
        			}
        		}
        	}
        }
        """;

    [Fact]
    public void Reads_the_launch_options_of_ets2()
    {
        Assert.Equal("\"C:\\Games\\OCS\\OCS.exe\" --sync %command%", SteamConfig.LaunchOptions(Vdf));
        Assert.Equal("-other", SteamConfig.LaunchOptions(Vdf, "270880"));
        Assert.Equal("", SteamConfig.LaunchOptions(Vdf.Replace("227300", "111")));
    }

    [Fact]
    public void Tells_set_moved_and_missing_apart()
    {
        var options = SteamConfig.LaunchOptions(Vdf);
        Assert.Equal(LaunchOptionState.Set, SteamConfig.Judge(options, @"C:\Games\OCS\OCS.exe"));
        Assert.Equal(LaunchOptionState.Set, SteamConfig.Judge(options, @"c:/games/ocs/OCS.exe"));
        Assert.Equal(LaunchOptionState.OtherPath, SteamConfig.Judge(options, @"D:\OCS\OCS.exe"));
        Assert.Equal(LaunchOptionState.Missing, SteamConfig.Judge("-nointro", @"C:\Games\OCS\OCS.exe"));
        Assert.Equal(LaunchOptionState.Missing, SteamConfig.Judge(null, @"C:\Games\OCS\OCS.exe"));
    }

    [Fact]
    public void Checks_every_steam_user()
    {
        var steam = Path.Combine(Path.GetTempPath(), "ocs-steam-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Equal(LaunchOptionState.Unknown, SteamConfig.Check(@"C:\Games\OCS\OCS.exe", steam).State);
            var a = Directory.CreateDirectory(Path.Combine(steam, "userdata", "1", "config")).FullName;
            File.WriteAllText(Path.Combine(a, "localconfig.vdf"), Vdf.Replace("227300", "111"));
            Assert.Equal(LaunchOptionState.Missing, SteamConfig.Check(@"C:\Games\OCS\OCS.exe", steam).State);
            var b = Directory.CreateDirectory(Path.Combine(steam, "userdata", "2", "config")).FullName;
            File.WriteAllText(Path.Combine(b, "localconfig.vdf"), Vdf);
            Assert.Equal(LaunchOptionState.Set, SteamConfig.Check(@"C:\Games\OCS\OCS.exe", steam).State);
            Assert.Equal(LaunchOptionState.OtherPath, SteamConfig.Check(@"D:\OCS\OCS.exe", steam).State);
        }
        finally { Directory.Delete(steam, true); }
    }
}
