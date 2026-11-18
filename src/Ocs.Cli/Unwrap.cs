namespace Ocs.Cli;
static class UnwrapCmd
{
    public static void Run(string input, string? output)
    {
        var payload = Ocs.Sii.ScsCrypto.Unwrap(File.ReadAllBytes(input));
        if (output != null) File.WriteAllBytes(output, payload);
        else Console.Write(System.Text.Encoding.UTF8.GetString(payload));
    }
}
static class SchemaCmd
{
    public static void Run(string path, string type)
    {
        var doc = Ocs.Sii.BsiiDocument.Load(path);
        var u = doc.OfType(type).First();
        foreach (var f in u.Fields) Console.WriteLine($"  {f.Name,-28} 0x{f.Type:X2} len={f.Length,-4} {(f.IsArray ? "[]" : "")} {f.Value}");
    }
}

static class TrucksCmd
{
    public static void Run(string path)
    {
        var doc = Ocs.Sii.BsiiDocument.Load(path);
        var gt = doc.OfType("economy").Single().Get("game_time");
        foreach (var g in doc.OfType("garage"))
        {
            var drivers = g.GetArray("drivers");
            var vehicles = g.GetArray("vehicles");
            for (int i = 0; i < drivers.Length; i++)
            {
                if (drivers[i] == "null") continue;
                var v = i < vehicles.Length ? doc.ById(vehicles[i]) : null;
                var d = doc.ById(drivers[i]);
                Console.WriteLine(v == null
                    ? $"{gt} {g.Id} {drivers[i]}: no truck"
                    : $"{gt} {g.Id} {drivers[i]} odo={v.Get("odometer")} integ={v.Get("integrity_odometer")} eng={v.Get("engine_wear")} trn={v.Get("transmission_wear")} cab={v.Get("cabin_wear")} chs={v.Get("chassis_wear")} wheels={string.Join("/", v.GetArray("wheels_wear"))} undrivable={d?.TypeName}");
            }
        }
    }
}

static class DefCatCmd
{
    public static void Run(string gameDir, string path)
    {
        foreach (var scs in Directory.GetFiles(gameDir, "*.scs"))
        {
            TruckLib.HashFs.IHashFsReader r;
            try { r = TruckLib.HashFs.HashFsReader.Open(scs); } catch (Exception e) { Console.Error.WriteLine($"{Path.GetFileName(scs)}: {e.Message}"); continue; }
            using (r)
            {
                var kind = r.EntryExists(path);
                if (kind == TruckLib.HashFs.EntryType.Directory)
                {
                    var l = r.GetDirectoryListing(path, false, false);
                    Console.WriteLine($"// {Path.GetFileName(scs)}: " + string.Join(" ", l.Subdirectories.Concat(l.Files)));
                    continue;
                }
                if (kind == TruckLib.HashFs.EntryType.NotFound) continue;
                Console.WriteLine($"// {Path.GetFileName(scs)}");
                Console.WriteLine(System.Text.Encoding.UTF8.GetString(r.Extract(path)[0]));
            }
        }
    }
}

static class EntriesCmd
{
    public static void Run(string path)
    {
        var doc = Ocs.Sii.BsiiDocument.Load(path);
        var defs = Ocs.Core.GameDefs.Load();
        var player = doc.ById(doc.OfType("economy").Single().Get("player"))!;
        foreach (var id in player.GetArray("drivers"))
        {
            var d = doc.ById(id);
            if (d?.TypeName != "driver_ai") continue;
            var log = doc.ById(d.Get("profit_log"));
            if (log == null) continue;
            Console.WriteLine($"== {d.Id} adr={d.Get("adr")} long={d.Get("long_dist")} heavy={d.Get("heavy")} frag={d.Get("fragile")} urg={d.Get("urgent")} eco={d.Get("mechanical")} free={log.Get("acc_distance_free")} job={log.Get("acc_distance_on_job")}");
            foreach (var e in log.GetArray("stats_data").Select(doc.ById).OfType<Ocs.Sii.SiiUnit>())
            {
                double km = double.Parse(e.Get("distance"), System.Globalization.CultureInfo.InvariantCulture);
                double units = Math.Max(1, double.Parse(e.Get("cargo_count"), System.Globalization.CultureInfo.InvariantCulture));
                string k = defs.Cargo.TryGetValue(e.Get("cargo"), out var c) && km > 0
                    ? (e.GetLong("revenue") / (c.UnitRewardPerKm * units * km)).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + $" frag={c.Fragility:0.##} adr={c.AdrClass}"
                    : "-";
                Console.WriteLine($"  d{e.Get("timestamp_day"),-3} rev={e.Get("revenue"),-6} wage={e.Get("wage"),-6} mnt={e.Get("maintenance"),-5} fuel={e.Get("fuel"),-5} km={e.Get("distance"),-5} job={e.Get("distance_on_job"),-5} u={e.Get("cargo_count"),-3} {e.Get("cargo"),-14} {e.Get("source_city")}->{e.Get("destination_city")} K={k}");
            }
        }
    }
}

static class BankCmd
{
    public static void Run(string path)
    {
        var doc = Ocs.Sii.BsiiDocument.Load(path);
        var eco = doc.OfType("economy").Single();
        var bank = doc.ById(eco.Get("bank"))!;
        var loans = bank.GetArray("loans").Select(doc.ById).OfType<Ocs.Sii.SiiUnit>().Select(l => l.Get("amount"));
        Console.WriteLine($"gt={eco.Get("game_time")} secs={eco.Get("game_time_secs")} money={bank.Get("money_account")} timer={bank.Get("payment_timer")} od={bank.Get("overdraft")} odt={bank.Get("overdraft_timer")} loans=[{string.Join(",", loans)}]");
    }
}

static class ProfilesCmd
{
    public static void Run()
    {
        using var store = new Ocs.Core.Store(Ocs.Core.Store.DefaultPath);
        var svc = new Ocs.Core.LauncherService(store, new Ocs.Core.LauncherSettings());
        Console.WriteLine($"remembered: [{store.Meta("profile")}]");
        foreach (var p in svc.Profiles())
            Console.WriteLine($"[{p.Dir}] cloud={p.Cloud} connected={p.Connected} copy={svc.CopyOf(p)?.Name} original={svc.OriginalOf(p)?.Name}");
    }
}
