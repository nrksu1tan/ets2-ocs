using System.Text;
using Ocs.Sii;

namespace Ocs.Cli;

static class Commands
{
    public static int Run(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0) { Usage(); return 1; }
        try
        {
            switch (args[0])
            {
                case "stats": Stats(args[1]); return 0;
                case "mods": ModsCmd(args[1]); return 0;
                case "modinfo": ModInfoCmd(args[1], args.Contains("--files")); return 0;
                case "map": MapCmd(args[1..]); return 0;
                case "dump": Dump(args[1], args.Length > 2 ? args[2] : null); return 0;
                case "drivers": Drivers(args[1]); return 0;
                case "timeline": Timeline(args[1..]); return 0;
                case "profit": Profit(args[1], args[2]); return 0;
                case "unwrap": UnwrapCmd.Run(args[1], args.Length > 2 ? args[2] : null); return 0;
                case "schema": SchemaCmd.Run(args[1], args[2]); return 0;
                case "trucks": TrucksCmd.Run(args[1]); return 0;
                case "profiles": ProfilesCmd.Run(); return 0;
                case "bank": BankCmd.Run(args[1]); return 0;
                case "entries": EntriesCmd.Run(args[1]); return 0;
                case "defcat": DefCatCmd.Run(Ocs.Core.GameDefs.FindGameDir() ?? throw new DirectoryNotFoundException("ETS2 not found"), args[1]); return 0;
                case "sim": SimCmd.Run(args[1], long.Parse(args[2]), Opt(args, "--policy", "offline")); return 0;
                case "find-profiles": Experiments.FindProfiles(); return 0;
                case "make-test-profile": Experiments.MakeTestProfile(args[1], args.Length > 2 ? args[2] : null); return 0;
                case "plan": Experiments.Generate(args[1], Opt(args, "--format", "text"), dryRun: true); return 0;
                case "exp": Experiments.Generate(args[1], Opt(args, "--format", "text"), dryRun: false); return 0;
                case "verify": return Experiments.Verify(args[1], args[2], Array.IndexOf(args, "--slot") >= 0 ? Opt(args, "--slot", "") : null);
                default: Usage(); return 1;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"ERROR: {e.Message}");
            return 2;
        }
    }

    static string Opt(string[] args, string name, string def)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : def;
    }

    static void Usage() => Console.WriteLine("""
        Read-only:
          ocs find-profiles                         list ETS2 profiles (cloud + local)
          ocs stats    <game.sii>                   parse and print unit counts
          ocs dump     <game.sii> [type|id]         print units as SII text
          ocs drivers  <game.sii>                   hired drivers: state, timers, events, job
          ocs timeline <game.sii> <game.sii> ...    driver state across several saves
          ocs profit   <game.sii> <unit id>         profit log of a driver/garage
          ocs unwrap   <file.sii> [out]             decrypt ScsC container
          ocs mods     <profile dir>                active mods and the game versions they are made for
          ocs modinfo  <mod.scs|folder> [--files]   a mod's manifest, description and contents
          ocs map      [from to] [--fresh]          the game's road map: size, and the way between two cities or "company.city" yards
        Writes (only into a marked local test profile, only while ETS2 is closed):
          ocs make-test-profile <cloud profile dir> [name]   clone a profile into profiles\<hex(name)>
          ocs plan <test profile dir> [--format text|bsii|scsc]   show experiments without writing
          ocs exp  <test profile dir> [--format text|bsii|scsc]   write experiment save slots
          ocs verify <test profile dir> <E0b..E6> [--slot name]   compare the newest game save to the prediction
        """);

    static void MapCmd(string[] args)
    {
        var game = Ocs.Core.GameDefs.FindGameDir() ?? throw new DirectoryNotFoundException("ETS2 not found");
        var cacheDir = Path.GetDirectoryName(Ocs.Core.Store.DefaultPath)!;
        if (args.Contains("--fresh")) File.Delete(Ocs.Core.GameMapReader.CachePath(game, cacheDir));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int shown = -1;
        var map = Ocs.Core.GameMapReader.LoadOrRead(game, cacheDir, (done, all) =>
        {
            int pct = done * 100 / all;
            if (pct / 10 > Interlocked.Exchange(ref shown, Math.Max(shown, pct / 10))) Console.WriteLine($"  reading sectors {pct}%");
        }) ?? throw new InvalidDataException("no map in the game's archives");
        Console.WriteLine($"{map.NodeCount} junctions, {map.EdgeCount} edges ({map.EdgeKind.Count(k => k == Ocs.Core.MapEdgeKind.Ferry)} ferry lines), " +
                          $"{map.Points.Length / 2} points, {map.Cities.Count} cities, {map.Anchors.Count - map.Anchors.Keys.Count(map.Cities.ContainsKey)} company yards; {sw.Elapsed.TotalSeconds:F1} s");
        Console.WriteLine($"cities off the road network: {string.Join(", ", map.Cities.Keys.Where(c => !map.Anchors.ContainsKey(c)).Order())}");
        var places = args.Where(a => !a.StartsWith("--")).ToArray();
        if (places.Length < 2) return;
        (string? Company, string City) Place(string s) => s.Contains('.') ? (s, s.Split('.')[^1]) : (null, s);
        var (fc, fcity) = Place(places[0]);
        var (tc, tcity) = Place(places[1]);
        foreach (bool ferries in new[] { false, true })
        {
            sw.Restart();
            var route = map.Route(fc, fcity, tc, tcity, ferries);
            Console.WriteLine(route == null ? "no way" : $"{(ferries ? "with ferries" : "by road    ")}: {route.Length * 19 / 1000:F0} km on the map, {route.Count} points, {route.Ferries.Count} ferry legs; {sw.Elapsed.TotalMilliseconds:F0} ms");
        }
    }

    static void ModsCmd(string profileDir)
    {
        var docs = Ocs.Sii.SafeIo.GameDocsDir();
        var version = Ocs.Core.GameCompat.GameVersion(docs);
        Console.WriteLine($"ETS2 {version ?? "?"}");
        foreach (var m in Ocs.Core.Mods.Read(profileDir, docs))
            Console.WriteLine($"{(m.Active ? (m.Order + 1).ToString().PadLeft(3) : "  -")} {m.FitFor(version),-8} {(m.Workshop ? "ws " : "mod")} {m.Name} [{string.Join(", ", m.Compatible)}]");
    }

    static void ModInfoCmd(string path, bool files)
    {
        using var a = Ocs.Core.ModArchive.Open(path);
        var all = a.Files();
        Console.WriteLine($"{a.Kind}, {all.Count} files");
        Console.WriteLine(a.Text("manifest.sii") ?? "(no manifest.sii)");
        var desc = System.Text.RegularExpressions.Regex.Match(a.Text("manifest.sii") ?? "", @"description_file:\s*""([^""]+)""");
        foreach (var d in all.Where(f => !f.Contains('/') && (f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || (desc.Success && f == desc.Groups[1].Value))).Distinct())
            Console.WriteLine($"--- {d}\n{a.Text(d)}");
        Console.WriteLine("--- top folders");
        foreach (var g in all.GroupBy(f => string.Join('/', f.Split('/').Take(2))).OrderByDescending(g => g.Count()).Take(25))
            Console.WriteLine($"{g.Count(),7}  {g.Key}");
        if (files) foreach (var f in all.Order()) Console.WriteLine(f);
    }

    static void Stats(string path)
    {
        var doc = BsiiDocument.Load(path);
        Console.WriteLine($"BSII v{doc.Version}, payload {doc.Payload.Length} bytes, {doc.Units.Count} units");
        foreach (var g in doc.Units.GroupBy(u => u.TypeName).OrderByDescending(g => g.Count()).Take(40))
            Console.WriteLine($"  {g.Count(),6}  {g.Key}");
    }

    static void Drivers(string path)
    {
        var s = SaveSnapshot.Load(path);
        Console.WriteLine($"game_time {s.GameTime} ({SaveSnapshot.FormatGameTime(s.GameTime)}), money {s.Money}");
        foreach (var d in s.Drivers)
        {
            Console.WriteLine($"\n{d.Id}  garage={d.Garage} state={d.State} on_duty_timer={d.OnDutyTimer} city={d.CurrentCity} home={d.Hometown}");
            Console.WriteLine($"  player.driver_flags={d.Flags} readiness_timer={d.ReadinessTimer} undrivable_timer={d.UndrivableTimer} truck={d.AssignedTruck}");
            foreach (var e in d.Events)
                Console.WriteLine($"  event t={e.Time} (+{e.Time - s.GameTime} min) param={e.Param}");
            if (d.Job is { } j)
                Console.WriteLine($"  job {j.Cargo}: {j.SourceCompany} -> {j.TargetCompany}, start={j.StartTime} (-{s.GameTime - j.StartTime} min), {j.PlannedDistanceKm} km");
        }
    }

    static void Timeline(string[] paths)
    {
        var snaps = paths.Select(SaveSnapshot.Load).OrderBy(s => s.GameTime).ToList();
        var ids = snaps.SelectMany(s => s.Drivers.Select(d => d.Id)).Distinct().ToList();
        foreach (var id in ids)
        {
            Console.WriteLine($"\n== {id}");
            Console.WriteLine("  game_time  money       state odt    flags readiness  city            events(+min:param)         job");
            foreach (var s in snaps)
            {
                var d = s.Drivers.FirstOrDefault(x => x.Id == id);
                if (d == null) { Console.WriteLine($"  {s.GameTime,-10} (absent)"); continue; }
                var ev = string.Join(",", d.Events.Select(e => $"+{e.Time - s.GameTime}:{e.Param}"));
                var job = d.Job is { } j ? $"{j.SourceCompany}->{j.TargetCompany} st=-{s.GameTime - j.StartTime} {j.PlannedDistanceKm}km" : "-";
                Console.WriteLine($"  {s.GameTime,-10} {s.Money,-11} {d.State,-5} {d.OnDutyTimer,-6} {d.Flags,-5} {d.ReadinessTimer,-10} {d.CurrentCity,-15} {ev,-26} {job}");
            }
        }
    }

    static void Profit(string path, string unitId)
    {
        var doc = BsiiDocument.Load(path);
        var gt = doc.OfType("economy").Single().Get("game_time");
        var owner = doc.ById(unitId) ?? throw new ArgumentException($"unit {unitId} not found");
        var log = doc.ById(owner.Get("profit_log")) ?? throw new ArgumentException("no profit_log");
        var entries = log.GetArray("stats_data");
        Console.WriteLine($"game_time={gt} {unitId} profit_log={log.Id} entries={entries.Length} acc_free={log.Get("acc_distance_free")} acc_job={log.Get("acc_distance_on_job")}");
        foreach (var e in entries.Take(3).Select(doc.ById).OfType<SiiUnit>())
            Console.WriteLine($"  day={e.Get("timestamp_day")} rev={e.Get("revenue")} wage={e.Get("wage")} maint={e.Get("maintenance")} fuel={e.Get("fuel")} dist={e.Get("distance")} on_job={e.Get("distance_on_job")} cargos={e.Get("cargo_count")} {e.Get("source_city")}->{e.Get("destination_city")}");
    }

    static void Dump(string path, string? filter)
    {
        var doc = BsiiDocument.Load(path);
        foreach (var u in doc.Units)
        {
            if (filter != null && u.TypeName != filter && u.Id != filter) continue;
            Console.WriteLine(SiiText.Unit(u));
        }
    }
}
