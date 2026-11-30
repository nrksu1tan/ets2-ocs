using System.Text.Json;
using System.Text.Json.Serialization;
using Ocs.Core;
using Ocs.Sii;

namespace Ocs.Cli;

static class Experiments
{
    public sealed record Exp(
        string Id, string Folder, string Title, string Format,
        string? Driver, long Shift, string Mode, long MoneyDelta,
        long BaseGameTime, long BaseMoney, int BaseProfitEntries, string? JobTarget,
        List<ShiftedEvent>? Events, long Leftover, string Expect, string? JobSource = null, List<PlannedDriver>? Plans = null,
        Dictionary<string, long>? LoansAfter = null, double? TimerAfter = null, Dictionary<string, long>? Odometers = null);

    // loan and vehicle unit ids change with every save, so they are matched by what stays the same
    static string LoanKey(SiiUnit l) => l.Get("original_amount") + "@" + l.Get("time_stamp");

    static SiiUnit? TruckOf(BsiiDocument doc, string driver)
    {
        var g = doc.OfType("garage").FirstOrDefault(x => x.GetArray("drivers").Contains(driver));
        if (g == null) return null;
        int i = Array.IndexOf(g.GetArray("drivers"), driver);
        var v = g.GetArray("vehicles");
        return i < v.Length && v[i] != "null" ? doc.ById(v[i]) : null;
    }

    public sealed record PlannedEvent(long Time, int Param);
    public sealed record PlannedDriver(string Id, string Outcome, string? Cargo, string? Target, List<PlannedEvent> Events, int ProfitEntries, long Net,
        long Xp = 0, int[]? Skills = null);

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static void FindProfiles()
    {
        var docs = SafeIo.GameDocsDir();
        Console.WriteLine($"Game documents: {docs}");
        foreach (var kind in new[] { "profiles", "steam_profiles" })
        {
            var dir = Path.Combine(docs, kind);
            if (!Directory.Exists(dir)) continue;
            foreach (var p in Directory.GetDirectories(dir))
                Console.WriteLine($"  [{kind}] {Path.GetFileName(p)} = {Decode(Path.GetFileName(p))}{(File.Exists(Path.Combine(p, SafeIo.MarkerFile)) ? "  (OCS test profile)" : "")}");
        }
        var steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (steam == null) return;
        var ud = Path.Combine(steam.Replace('/', '\\'), "userdata");
        if (!Directory.Exists(ud)) return;
        foreach (var acc in Directory.GetDirectories(ud))
        {
            var remote = Path.Combine(acc, "227300", "remote", "profiles");
            if (!Directory.Exists(remote)) continue;
            foreach (var p in Directory.GetDirectories(remote))
                Console.WriteLine($"  [steam cloud] {p} = {Decode(Path.GetFileName(p))}");
        }
    }

    static string Decode(string hex)
    {
        try { return System.Text.Encoding.UTF8.GetString(Convert.FromHexString(hex)); } catch { return "?"; }
    }

    public static void MakeTestProfile(string cloudProfileDir, string? name)
    {
        var hex = Path.GetFileName(cloudProfileDir.TrimEnd('\\', '/'));
        name ??= "OCS " + Decode(hex);
        var local = Path.Combine(SafeIo.GameDocsDir(), "steam_profiles", hex);
        var dest = SafeIo.CreateTestProfile(cloudProfileDir, local, name);
        Console.WriteLine($"Created test profile '{name}': {dest}");
        Console.WriteLine("Source profile was only read. It is a local profile (no Steam Cloud).");
    }

    static string BaseSlot(string profileDir, bool dryRun)
    {
        var pinned = Path.Combine(profileDir, "ocs", "base");
        if (File.Exists(Path.Combine(pinned, "game.sii"))) return pinned;
        var slot = Path.Combine(profileDir, "save", "autosave");
        if (!File.Exists(Path.Combine(slot, "game.sii"))) throw new FileNotFoundException("test profile has no save/autosave");
        if (dryRun) return slot;
        SafeIo.AssertWritable(pinned);
        Directory.CreateDirectory(pinned);
        foreach (var f in new[] { "game.sii", "info.sii" }) File.Copy(Path.Combine(slot, f), Path.Combine(pinned, f));
        Console.WriteLine($"Pinned base save: {pinned}");
        return pinned;
    }

    static string? LastLoadedSlot(string profileDir)
    {
        var log = Path.Combine(SafeIo.GameDocsDir(), "game.log.txt");
        if (!File.Exists(log)) return null;
        var hex = Path.GetFileName(profileDir.TrimEnd('\\', '/'));
        string? last = null;
        using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sr = new StreamReader(fs);
        while (sr.ReadLine() is { } line)
        {
            var m = System.Text.RegularExpressions.Regex.Match(line, @"Loading save\. .*slot: ([^,]+), path: .*/profiles/" + hex + "/");
            if (m.Success) last = m.Groups[1].Value;
        }
        return last;
    }

    static string Folder(int n) => (9000 + n).ToString();

    public static void Generate(string profileDir, string formatName, bool dryRun)
    {
        var format = Enum.Parse<SaveFormat>(formatName, ignoreCase: true);
        SafeIo.AssertWritable(Path.Combine(profileDir, "save"), checkProcess: !dryRun);
        var baseSlot = BaseSlot(profileDir, dryRun);
        var gamePath = Path.Combine(baseSlot, "game.sii");
        var infoPath = Path.Combine(baseSlot, "info.sii");
        var snap = SaveSnapshot.Load(gamePath);
        var doc = snap.Doc;
        Console.WriteLine($"Base: {gamePath}\n  game_time {snap.GameTime} ({SaveSnapshot.FormatGameTime(snap.GameTime)}), money {snap.Money}, {snap.Drivers.Count} hired drivers");

        var d = snap.Drivers
            .Where(x => x.Job is { Cargo: not "null" } && x.Events.Count >= 3)
            .OrderByDescending(x => x.Events.Max(e => e.Time))
            .FirstOrDefault()
            ?? throw new InvalidOperationException("no hired driver with a full job schedule (rest + delivery) in the base save");
        var ev = d.Events.OrderBy(e => e.Time).ToList();
        long now = snap.GameTime, first = ev[0].Time - now, second = ev[1].Time - now, last = ev[^1].Time - now;
        Console.WriteLine($"  transfer driver {d.Id}: state {d.State}, job {d.Job!.SourceCompany} -> {d.Job.TargetCompany}, events {string.Join(", ", ev.Select(e => $"+{e.Time - now}min:p{e.Param}"))}");

        int plogBase = DriverProfitEntries(doc, d.Id);
        var exps = new List<(Exp exp, BsiiDocument doc)>();

        void Add(int n, string id, string title, SaveFormat fmt, PayloadEditor? ed, string? driver, long shift, OverdueMode mode, long money, ShiftPlan? plan, string expect)
        {
            var outDoc = ed == null ? doc : BsiiDocument.Parse(ed.Apply());
            if (ed != null)
            {
                SemanticDiff.VerifyIntent(doc, outDoc, ed);
            }
            exps.Add((new Exp(id, Folder(n), title, fmt.ToString(), driver, shift, mode.ToString(), money,
                now, snap.Money, plogBase, d.Job!.TargetCompany, plan?.Events.ToList(), plan?.LeftoverMinutes ?? 0, expect, d.Job.SourceCompany), outDoc));
        }

        Add(0, "E0b", "OCS E0 roundtrip BSII", SaveFormat.Bsii, null, null, 0, OverdueMode.Clamp, 0, null,
            "Slot loads; nothing changes. Tests whether the game accepts an unencrypted binary save.");
        Add(1, "E0s", "OCS E0 roundtrip ScsC", SaveFormat.ScsC, null, null, 0, OverdueMode.Clamp, 0, null,
            "Slot loads; nothing changes. Tests whether the game accepts our re-encryption (zero HMAC).");
        Add(2, "E0t", "OCS E0 roundtrip text", SaveFormat.Text, null, null, 0, OverdueMode.Clamp, 0, null,
            "Slot loads; nothing changes. Tests the plain-text writer.");

        {
            var ed = new PayloadEditor(doc);
            var bank = doc.ById(doc.OfType("economy").Single().Get("bank"))!;
            ed.SetInteger(bank, "money_account", snap.Money + 100_000);
            Add(3, "E1", "OCS E1 money +100000", format, ed, null, 0, OverdueMode.Clamp, 100_000, null,
                "Balance shows base + 100000.");
        }

        (string id, string title, long shift, OverdueMode mode, string expect)[] shifts =
        [
            ("E2", "no event crossed", first / 2, OverdueMode.Clamp,
                "Driver keeps the same phase; every pending event is exactly `shift` minutes earlier in the resave."),
            ("E3", "rest started offline", (first + second) / 2, OverdueMode.Clamp,
                "First event (start rest) fires right after load: state 4; later events at the shifted times."),
            ("E6", "rest finished offline", (second + last) / 2, OverdueMode.Clamp,
                "Rest start and end fire right after load: state 2 (driving), on_duty_timer reduced; delivery at the shifted time."),
            ("E4", "delivered offline (clamped)", last + 60, OverdueMode.Clamp,
                "All events fire after load: game pays the job itself (bank += revenue-wage-maintenance-fuel), +1 profit_log_entry, city = target."),
            ("E5", "delivered offline (past times)", last + 60, OverdueMode.Past,
                "Same as E4 but overdue events are left in the past: does the game catch up on them?"),
        ];
        int slotNo = 4;
        foreach (var s in shifts)
        {
            var plan = DriverTransfer.Plan(snap, d.Id, s.shift, s.mode);
            var ed = new PayloadEditor(doc);
            DriverTransfer.Apply(ed, snap, plan);
            Add(slotNo++, s.id, $"OCS {s.id} {d.Id} +{s.shift}min {s.title}", format, ed, d.Id, s.shift, s.mode, 0, plan, s.expect);
        }

        {
            var defs = GameDefs.Load();
            var sim = OfflineSim.Run(snap, Market.Load(doc), Economics.Load(doc, defs), 4320, "E7", NextJobPolicy.Offline);
            var outp = SyncBuilder.Build(snap, sim);
            var q = outp.Document.ById(outp.Document.OfType("economy").Single().Get("event_queue"))!;
            var plans = sim.Drivers.Where(p => p.Outcome != DriverOutcome.Unchanged).Select(p =>
            {
                var u = outp.Document.ById(p.Driver.Id)!;
                var j = outp.Document.ById(u.Get("driver_job"))!;
                var evs = q.GetArray("data").Select(outp.Document.ById).OfType<SiiUnit>().Where(x => x.Get("unit_link") == p.Driver.Id)
                    .Select(x => new PlannedEvent(x.GetLong("time"), int.Parse(x.Get("param")))).ToList();
                return new PlannedDriver(p.Driver.Id, p.Outcome.ToString(), j.Get("cargo"), j.Get("target_company"), evs,
                    DriverProfitEntries(outp.Document, p.Driver.Id), p.EstimatedNet,
                    p.SkillsAfter.Xp, DriverSkills.All.Select(k => p.SkillsAfter[k]).ToArray());
            }).ToList();
            var loansAfter = sim.Loans == null ? null : outp.Document.OfType("bank_loan").GroupBy(LoanKey).ToDictionary(g => g.Key, g => g.First().GetLong("amount"));
            var odometers = sim.Drivers.Where(p => p.Completed.Count > 0 && p.Outcome is DriverOutcome.NewJobInProgress or DriverOutcome.Idle)
                .Select(p => (p.Driver.Id, Truck: TruckOf(outp.Document, p.Driver.Id))).Where(x => x.Truck != null)
                .ToDictionary(x => x.Id, x => x.Truck!.GetLong("odometer"));
            exps.Add((new Exp("E7", Folder(9), "OCS E7 sync 72h new jobs", "Text", null, 4320, "Offline", outp.MoneyAfter - outp.MoneyBefore,
                now, snap.Money, 0, null, null, 0,
                "Launcher sync for 72 h offline: drivers got new jobs (written into job_info) and offline deliveries are in the logs, " +
                "three days of loan payments are taken and the trucks' odometers moved on. " +
                "The game must load it and keep the new jobs and their schedules.", null, plans, loansAfter, sim.Loans?.TimerAfter, odometers), outp.Document));
            foreach (var l in outp.Summary) Console.WriteLine("    E7 plan: " + l);
        }

        foreach (var (e, _) in exps)
        {
            Console.WriteLine($"\n{e.Id}  save folder {e.Folder}  \"{e.Title}\"  [{e.Format}]");
            if (e.Events != null)
            {
                foreach (var x in e.Events)
                    Console.WriteLine($"    event p{x.Param}: {x.OldTime} (+{x.OldTime - now}) -> {x.NewTime} (+{x.NewTime - now}){(x.Overdue ? "  overdue" : "")}");
                if (e.Leftover > 0) Console.WriteLine($"    leftover after job end: {e.Leftover} min (not representable in the save)");
            }
            Console.WriteLine($"    expect: {e.Expect}");
        }

        if (dryRun) { Console.WriteLine("\n(plan only, nothing written)"); return; }

        foreach (var (e, outDoc) in exps)
            SafeIo.WriteSlot(profileDir, e.Folder, e.Title, outDoc, Enum.Parse<SaveFormat>(e.Format), infoPath);
        var ocsDir = Path.Combine(profileDir, "ocs");
        SafeIo.AssertWritable(ocsDir);
        Directory.CreateDirectory(ocsDir);
        File.WriteAllText(Path.Combine(ocsDir, "experiments.json"), JsonSerializer.Serialize(exps.Select(x => x.exp), Json));
        Console.WriteLine($"\nWrote {exps.Count} slots and {Path.Combine(ocsDir, "experiments.json")}");
    }

    static int DriverProfitEntries(BsiiDocument doc, string driverId)
    {
        var d = doc.ById(driverId);
        var log = d == null ? null : doc.ById(d.Get("profit_log"));
        return log?.GetArray("stats_data").Length ?? 0;
    }

    static string? NewestGameSave(string profileDir)
    {
        var since = File.GetLastWriteTimeUtc(Path.Combine(profileDir, "ocs", "experiments.json"));
        return Directory.GetDirectories(Path.Combine(profileDir, "save"))
            .Where(d => !File.Exists(Path.Combine(d, SafeIo.SlotMarkerFile)) && File.Exists(Path.Combine(d, "game.sii")))
            .Select(d => (d, t: File.GetLastWriteTimeUtc(Path.Combine(d, "game.sii"))))
            .Where(x => x.t > since)
            .OrderByDescending(x => x.t)
            .Select(x => Path.GetFileName(x.d))
            .FirstOrDefault();
    }

    public static int Verify(string profileDir, string expId, string? slot)
    {
        var exps = JsonSerializer.Deserialize<List<Exp>>(File.ReadAllText(Path.Combine(profileDir, "ocs", "experiments.json")), Json)!;
        var e = exps.SingleOrDefault(x => x.Id.Equals(expId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"unknown experiment {expId}; known: {string.Join(", ", exps.Select(x => x.Id))}");
        slot ??= NewestGameSave(profileDir)
            ?? throw new InvalidOperationException(
                "the game has not written any save since the experiment slots were created. " +
                "Load the OCS slot, let time run 2-3 minutes, then save (F5) or exit to the main menu / quit the game.");
        var path = Path.Combine(profileDir, "save", slot, "game.sii");
        var r = SaveSnapshot.Load(path);
        if (r.GameTime < e.BaseGameTime)
            throw new InvalidOperationException(
                $"{path} is an older save (game_time {r.GameTime} < base {e.BaseGameTime}); it is not a result of this experiment");
        if (e.Driver != null && r.Drivers.All(x => x.Id != e.Driver))
            throw new InvalidOperationException($"{e.Driver} is not a hired driver in {path}; wrong save?");
        Console.WriteLine($"{e.Id} \"{e.Title}\"\n  result {path}\n  result game_time {r.GameTime} (base {e.BaseGameTime}, +{r.GameTime - e.BaseGameTime} min), money {r.Money} (base {e.BaseMoney}, {r.Money - e.BaseMoney:+#;-#;0})");
        var checks = new List<(string What, bool Ok, string Detail)>();
        var loaded = LastLoadedSlot(profileDir);
        if (loaded != null)
            checks.Add(($"the game last loaded slot {e.Folder} (game.log.txt)", loaded == e.Folder, $"last loaded: {loaded}"));
        checks.Add(("resave is newer than the base (game time moved on)", r.GameTime > e.BaseGameTime, $"{r.GameTime} > {e.BaseGameTime}"));

        if (e.Id == "E1")
            checks.Add(("money includes +100000", r.Money - e.BaseMoney > 50_000, $"delta {r.Money - e.BaseMoney}"));

        if (e.Plans != null)
        {
            long expect = e.BaseMoney + e.MoneyDelta;
            if (r.Money == expect) checks.Add(("balance = base + offline profit", true, $"{r.Money}"));
            else Console.WriteLine($"  [INFO] balance {r.Money}, expected {expect} (plus any in-game money movement since load)");
            foreach (var pd in e.Plans)
            {
                var d = r.Drivers.SingleOrDefault(x => x.Id == pd.Id);
                if (d == null) { checks.Add(($"{pd.Id} present", false, "missing")); continue; }
                int plog = DriverProfitEntries(r.Doc, pd.Id);
                checks.Add(($"{pd.Id}: offline deliveries kept in its profit log", plog >= pd.ProfitEntries, $"{plog} >= {pd.ProfitEntries}"));
                if (pd.Skills != null)
                {
                    var now = DriverSkills.From(d.AllFields, new SkillDefs());
                    checks.Add(($"{pd.Id}: experience and skills kept", now.Xp >= pd.Xp && DriverSkills.All.Select(k => now[k]).Zip(pd.Skills).All(x => x.First >= x.Second),
                        $"xp {now.Xp} (plan {pd.Xp}), skills {string.Join(",", DriverSkills.All.Select(k => now[k]))} (plan {string.Join(",", pd.Skills)})"));
                }
                if (pd.Outcome is not ("NewJobInProgress" or "NativeInProgress")) continue;
                if (pd.Events.Any(x => x.Param == 4 && x.Time <= r.GameTime)) { Console.WriteLine($"  [INFO] {pd.Id}: planned delivery already due in the resave"); continue; }
                checks.Add(($"{pd.Id}: job kept ({pd.Cargo} -> {pd.Target})", d.Job?.Cargo == pd.Cargo && d.Job?.TargetCompany == pd.Target,
                    $"{d.Job?.Cargo} -> {d.Job?.TargetCompany}"));
                var want = pd.Events.Where(x => x.Time > r.GameTime).Select(x => (x.Time, x.Param.ToString())).OrderBy(x => x.Time).ToList();
                var got = d.Events.Select(x => (x.Time, x.Param)).OrderBy(x => x.Time).ToList();
                checks.Add(($"{pd.Id}: schedule kept", got.SequenceEqual(want),
                    $"game {string.Join(",", got.Select(x => $"{x.Time}:p{x.Param}"))} vs plan {string.Join(",", want.Select(x => $"{x.Time}:p{x.Item2}"))}"));
            }
        }

        if (e.TimerAfter is { } timer && e.LoansAfter != null)
        {
            var bank = r.Doc.ById(r.Doc.OfType("economy").Single().Get("bank"))!;
            double ran = (r.GameTime - e.BaseGameTime) * 60.0;
            // the game takes its next payment when the written timer runs out, then one every game day
            int paid = ran < timer ? 0 : 1 + (int)((ran - timer) / 86400);
            double wantTimer = timer + paid * 86400.0 - ran;
            double gotTimer = double.Parse(bank.Get("payment_timer"), System.Globalization.CultureInfo.InvariantCulture);
            checks.Add(("loan payment timer runs on from the written value", Math.Abs(gotTimer - wantTimer) < 120,
                $"{gotTimer:0} s, expected {wantTimer:0} s ({paid} payment(s) in the game since load)"));
            foreach (var l in r.Doc.OfType("bank_loan"))
            {
                if (!e.LoansAfter.TryGetValue(LoanKey(l), out var written)) continue;
                long daily = Loans.DailyPrincipal(l.GetLong("original_amount"), int.Parse(l.Get("duration")));
                long got = l.GetLong("amount");
                checks.Add(($"loan {l.Get("original_amount")}: amount as written (minus in-game payments)",
                    got == written || got == Math.Max(0, written - paid * daily), $"{got}, written {written}, daily {daily}"));
            }
        }
        if (e.Odometers != null)
            foreach (var (driver, written) in e.Odometers)
                if (TruckOf(r.Doc, driver) is { } truck)
                    checks.Add(($"{driver}: truck odometer kept", truck.GetLong("odometer") >= written, $"{truck.GetLong("odometer")} >= {written}"));

        if (e.Driver != null && e.Events != null)
        {
            var d = r.Drivers.Single(x => x.Id == e.Driver);
            Console.WriteLine($"  {d.Id}: state {d.State}, on_duty_timer {d.OnDutyTimer}, city {d.CurrentCity}, events {string.Join(", ", d.Events.Select(x => $"{x.Time}:p{x.Param}"))}");
            if (d.Job is { } j) Console.WriteLine($"  job {j.SourceCompany} -> {j.TargetCompany}, start {j.StartTime}");
            var pending = e.Events.Where(x => x.NewTime > r.GameTime).ToList();
            var fired = e.Events.Where(x => x.NewTime <= r.GameTime).ToList();
            Console.WriteLine($"  predicted fired by now: {string.Join(", ", fired.Select(x => "p" + x.Param))}; pending: {string.Join(", ", pending.Select(x => $"{x.NewTime}:p{x.Param}"))}");

            bool delivered = fired.Any(x => x.Param == "4");
            if (!delivered)
            {
                var got = d.Events.Select(x => (x.Time, x.Param)).OrderBy(x => x.Time).ToList();
                var want = pending.Select(x => (x.NewTime, x.Param)).OrderBy(x => x.NewTime).ToList();
                checks.Add(("pending events kept at the shifted times", got.SequenceEqual(want),
                    $"game {string.Join(",", got.Select(x => $"{x.Time}:p{x.Param}"))} vs predicted {string.Join(",", want.Select(x => $"{x.NewTime}:p{x.Param}"))}"));
                var lastFired = fired.LastOrDefault()?.Param;
                string wantState = lastFired switch { "1" => "4", "2" => "2", _ => "(unchanged)" };
                if (lastFired != null)
                    checks.Add(($"state after fired p{lastFired}", d.State == wantState, $"state {d.State}, expected {wantState}"));
            }
            else
            {
                var target = e.JobTarget!.Split('.')[^1];
                int plog = DriverProfitEntries(r.Doc, d.Id);
                checks.Add(("game paid the job (+1 profit_log_entry)", plog == e.BaseProfitEntries + 1, $"{e.BaseProfitEntries} -> {plog}"));
                checks.Add(("driver is in the destination city", d.CurrentCity == target, $"{d.CurrentCity} vs {target}"));
                var log = r.Doc.ById(r.Doc.ById(d.Id)!.Get("profit_log"));
                var newest = log?.GetArray("stats_data").Select(r.Doc.ById).OfType<SiiUnit>().LastOrDefault();
                if (newest != null)
                {
                    long net = newest.GetLong("revenue") - newest.GetLong("wage") - newest.GetLong("maintenance") - newest.GetLong("fuel");
                    var src = e.JobSource?.Split('.')[^1];
                    Console.WriteLine($"  newest profit entry: {newest.Get("cargo")} {newest.Get("source_city")} -> {newest.Get("destination_city")}, day {newest.Get("timestamp_day")}, " +
                        $"revenue {newest.Get("revenue")} - wage {newest.Get("wage")} - maintenance {newest.Get("maintenance")} - fuel {newest.Get("fuel")} = net {net}");
                    checks.Add(("newest entry is this job", newest.Get("destination_city") == target && (src == null || newest.Get("source_city") == src),
                        $"{newest.Get("source_city")} -> {newest.Get("destination_city")}"));
                    long delta = r.Money - e.BaseMoney;
                    if (delta == net) checks.Add(("money delta equals the job's net profit (paid exactly once)", true, $"{delta} = {net}"));
                    else Console.WriteLine($"  [INFO] money delta {delta} != net {net}: other money movement in the same period (loan payment, player purchases), check manually");
                }
            }
        }

        foreach (var c in checks) Console.WriteLine($"  [{(c.Ok ? "PASS" : "FAIL")}] {c.What}: {c.Detail}");
        return checks.All(c => c.Ok) ? 0 : 3;
    }
}
