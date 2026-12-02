using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ocs.Sii;

namespace Ocs.Core;

public sealed record ProfileInfo(string Dir, string Name, bool Cloud, bool Connected)
{
    public override string ToString() => Name + (Cloud ? "  (Steam Cloud)" : Connected ? "" : Loc.T("  (не подключён)", "  (not connected)"));
}

public sealed record SaveRef(string Slot, string GamePath, DateTime WrittenUtc, long GameTime, string Hash);

public sealed record LauncherState(
    ProfileInfo Profile, SaveRef? Base, Period? Period, SimResult? Sim, long ElapsedMinutes,
    bool GameRunning, IReadOnlyList<string> Warnings, string? Blocker, long BaseMoney = 0, IReadOnlyList<Advice>? Advice = null,
    CompatReport? Compat = null, bool? LastSyncLoaded = null)
{
    public IReadOnlyList<Advice> Advices => Advice ?? [];
    public bool CanSync => Blocker == null && !GameRunning && Sim is { HasChanges: true };

    public DateTime? RealTime(long virtualMinute) =>
        Period == null || Base == null ? null : Period.StartedUtc.AddMinutes(virtualMinute - Base.GameTime).ToLocalTime();
}

public sealed record ForecastPoint(int Days, SimResult Sim, long Balance, bool Capped);

public sealed record BackupInfo(string Path, DateTime Created, bool Full, long Size, IReadOnlyList<string> Slots);

public sealed record SyncReport(string Slot, long MoneyBefore, long MoneyAfter, IReadOnlyList<string> Lines, string Backup);

public sealed class LauncherSettings
{
    public NextJobPolicy Policy { get; set; } = NextJobPolicy.Offline;
    public int MaxOfflineDays { get; set; } = 14;
}

public sealed class LauncherService(Store store, LauncherSettings settings, string? gameDocsDir = null,
    Func<bool>? gameRunning = null, string? backupDir = null, GameDefs? defs = null)
{
    readonly Func<bool> _running = gameRunning ?? SafeIo.GameRunning;
    readonly string _backups = backupDir ?? Path.Combine(Path.GetDirectoryName(Store.DefaultPath)!, "backups");
    public const string SyncSlot = "9900";
    const string LastSeenKey = "last_seen_utc";
    static string LoadedKey(string profileDir) => "sync_loaded:" + Path.GetFileName(profileDir);
    public static string CompatKey(CompatReport c) => $"allowed_version:{c.GameVersion}/{c.SaveVersion}";
    readonly string _docs = gameDocsDir ?? SafeIo.GameDocsDir();
    (string Hash, SaveSnapshot Snap, Market Market, Economics Econ)? _cache;
    GameDefs? _defs = defs;
    (string Hash, CompatReport Report)? _compat;

    public LauncherSettings Settings => settings;
    public GameDefs Defs => _defs ??= GameDefs.Load();

    // a Steam Cloud profile keeps config.cfg next to its saves in Steam's folder
    // g_currency is an index into the currency list of economy_data.sii, and a map mod can replace that file with a
    // longer list (ProMods The Great Steppe does): the index then has to be read against the mod's list
    public Currency CurrencyOf(ProfileInfo p)
    {
        var dir = SavesOf(p) ?? p.Dir;
        var list = CurrenciesOf(dir);
        int i = ProfileSettings.Read(dir).CurrencyIndex;
        return i >= 0 && i < list.Count ? list[i] : Currency.Euro;
    }

    (string Key, IReadOnlyList<Currency> List)? _currencies;

    IReadOnlyList<Currency> CurrenciesOf(string profileDir)
    {
        var sii = Path.Combine(profileDir, "profile.sii");
        // the game rewrites profile.sii whenever the active mods change
        var key = profileDir + "|" + (File.Exists(sii) ? File.GetLastWriteTimeUtc(sii).Ticks : 0);
        if (_currencies is { } c && c.Key == key) return c.List;
        IReadOnlyList<Currency> list = Defs.Currencies;
        try
        {
            if (Mods.EconomyData(Mods.Read(profileDir, _docs), GameCompat.GameVersion(_docs)) is { } eco && Currency.Parse(eco) is { Count: > 0 } fromMod)
                list = fromMod;
        }
        catch (IOException) { }
        _currencies = (key, list);
        return list;
    }

    public void UseLanguageOf(ProfileInfo p)
    {
        var lang = ProfileSettings.Read(SavesOf(p) ?? p.Dir).Language;
        if (lang != null && (_defs == null || _defs.Locale != lang)) { _defs = GameDefs.Load(locale: lang); _cache = null; }
    }
    public Store Store => store;

    public IReadOnlyList<ProfileInfo> Profiles()
    {
        var list = new List<ProfileInfo>();
        foreach (var (kind, cloud) in new[] { ("profiles", false), ("steam_profiles", true) })
        {
            var dir = Path.Combine(_docs, kind);
            if (!Directory.Exists(dir)) continue;
            foreach (var p in Directory.GetDirectories(dir))
            {
                if (p.EndsWith(".ocs_tmp", StringComparison.Ordinal)) continue;
                string name;
                try { name = Encoding.UTF8.GetString(Convert.FromHexString(Path.GetFileName(p))); } catch { name = Path.GetFileName(p); }
                list.Add(new ProfileInfo(p, name, cloud, !cloud && SafeIo.IsConnected(p)));
            }
        }
        return list.OrderBy(p => p.Cloud).ThenByDescending(p => p.Connected).ThenBy(p => p.Name).ToList();
    }

    public void Connect(ProfileInfo p)
    {
        if (p.Cloud) throw new InvalidOperationException(Loc.T("Профиль в Steam Cloud. Отключите в игре «Использовать Steam Cloud» для этого профиля — он станет локальным.",
            "This profile uses Steam Cloud. Turn off \"Use Steam Cloud\" for it in the game — it becomes a local profile."));
        if (_running()) throw new InvalidOperationException(Loc.T("Закройте ETS2.", "Close ETS2 first."));
        var full = FullBackup(p.Dir, "before-connect");
        File.WriteAllText(Path.Combine(p.Dir, SafeIo.MarkerFile), $"created={DateTime.UtcNow:O}\nconnected_by=launcher\nfull_backup={full}\n");
        store.Log(p.Dir, Loc.T($"Полная копия профиля: {full}", $"Full profile backup: {full}"));
        store.Log(p.Dir, Loc.T("Профиль подключён к OCS", "Profile connected to OCS"));
    }

    public SaveRef? NewestSave(string profileDir)
    {
        var save = Path.Combine(profileDir, "save");
        if (!Directory.Exists(save)) return null;
        var best = Directory.GetDirectories(save)
            .Where(d => !IsExperimentSlot(Path.GetFileName(d)) && !d.EndsWith(".ocs_tmp", StringComparison.Ordinal))
            .Select(d => Path.Combine(d, "game.sii"))
            .Where(File.Exists)
            .Select(f => (f, t: File.GetLastWriteTimeUtc(f)))
            .OrderByDescending(x => x.t)
            .FirstOrDefault();
        if (best.f == null) return null;
        var bytes = File.ReadAllBytes(best.f);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        long gt = Load(best.f, hash).Snap.GameTime;
        return new SaveRef(Path.GetFileName(Path.GetDirectoryName(best.f)!), best.f, best.t, gt, hash);
    }

    static bool IsExperimentSlot(string name) => name.Length == 4 && name.StartsWith("90", StringComparison.Ordinal);

    (string Hash, SaveSnapshot Snap, Market Market, Economics Econ) Load(string gamePath, string hash)
    {
        if (_cache is { } c && c.Hash == hash) return c;
        var snap = SaveSnapshot.Load(gamePath);
        _defs ??= GameDefs.Load();
        var profileDir = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(gamePath)!)!)!;
        _cache = (hash, snap, Market.Load(snap.Doc), Economics.Load(snap.Doc, _defs, store.WrittenEntries(profileDir)));
        return _cache.Value;
    }

    public LauncherState Refresh(ProfileInfo profile, DateTime nowUtc)
    {
        var warnings = new List<string>();
        bool running = _running();
        if (profile.Cloud)
            return new LauncherState(profile, null, null, null, 0, running, warnings,
                Loc.T($"Профиль в Steam Cloud — OCS в него не пишет. Нажмите «Создать {ProfileSync.Prefix}{profile.Name}» рядом со списком: OCS будет работать с копией, а прогресс можно вернуть в «{profile.Name}» в любой момент.",
                      $"Steam Cloud profile — OCS does not write to it. Press \"Create {ProfileSync.Prefix}{profile.Name}\" next to the list: OCS works with a copy, and the progress can go back to \"{profile.Name}\" at any time."));
        if (!profile.Connected)
            return new LauncherState(profile, null, null, null, 0, running, warnings,
                Loc.T("Профиль не подключён. Нажмите «Подключить профиль» вверху.", "Profile is not connected. Press \"Connect profile\" at the top."));

        if (store.Meta(LastSeenKey) is { } seen && DateTime.TryParse(seen, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var lastSeen)
            && nowUtc < lastSeen.ToUniversalTime().AddMinutes(-10))
            return new LauncherState(profile, null, null, null, 0, running, warnings,
                Loc.T($"Системное время ушло назад (было {lastSeen.ToLocalTime():dd.MM HH:mm}). Синхронизация заблокирована, пока часы не исправлены.",
                      $"The system clock went back (was {lastSeen.ToLocalTime():dd.MM HH:mm}). Sync is blocked until the clock is fixed."));
        store.SetMeta(LastSeenKey, nowUtc.ToString("O", CultureInfo.InvariantCulture));

        var b = NewestSave(profile.Dir);
        if (b == null) return new LauncherState(profile, null, null, null, 0, running, warnings,
            Loc.T("В профиле нет сохранений. Зайдите в него в ETS2 и выйдите в меню, игра сохранится.",
                  "The profile has no saves. Load it in ETS2 once and quit to the menu so the game saves."));
        if (running)
            return new LauncherState(profile, b, store.OpenPeriod(profile.Dir), null, 0, true, warnings, null);

        var period = store.PeriodByHash(b.Hash);
        if (period == null)
        {
            var applied = store.LastApplied(profile.Dir);
            if (applied?.ResultSlot != null && b.Slot != applied.ResultSlot && b.WrittenUtc > applied.SyncedUtc)
            {
                var loaded = LastLoadedSlot(profile.Dir);
                if (loaded == applied.ResultSlot)
                {
                    store.SetMeta(LoadedKey(profile.Dir), "yes");
                    store.Log(profile.Dir, Loc.T("Игра загрузила сохранение OCS: офлайн-результат теперь в игре.",
                        "The game loaded the OCS save: the offline result is now in your game."));
                }
                else if (loaded != null) store.SetMeta(LoadedKey(profile.Dir), "no");
                if (loaded != null && loaded != applied.ResultSlot)
                    warnings.Add(Loc.T("В игре загрузили другое сохранение, а не «OCS · офлайн …», поэтому прошлый офлайн-прогресс в игру не попал. " +
                                       "В следующий раз загружайте «OCS · офлайн …».",
                        "The game loaded another save, not \"OCS · offline …\", so the last offline progress did not reach the game. " +
                        "Next time load \"OCS · offline …\"."));
            }
            ResolveChecks(profile.Dir, Load(b.GamePath, b.Hash).Snap, nowUtc);
            period = store.StartPeriod(profile.Dir, b.Slot, b.Hash, b.GameTime, b.WrittenUtc);
            store.Log(profile.Dir, Loc.T($"Игра закрыта. Отсчёт идёт от сохранения «{b.Slot}», игровое время {SaveSnapshot.FormatGameTime(b.GameTime)}. Офлайн с {b.WrittenUtc.ToLocalTime():dd.MM HH:mm}.",
                $"Game closed. Counting from the save \"{b.Slot}\", game time {SaveSnapshot.FormatGameTime(b.GameTime)}. Offline since {b.WrittenUtc.ToLocalTime():dd.MM HH:mm}."));
        }
        if (period.Status == PeriodStatus.Applied)
            return new LauncherState(profile, b, period, null, 0, false, warnings,
                Loc.T("Офлайн-прогресс уже записан в сохранение «OCS · офлайн …». Запустите игру и загрузите его.",
                      "The offline progress is already written to \"OCS · offline …\". Start the game and load it."));

        long elapsed = (long)Math.Floor((nowUtc - period.StartedUtc).TotalMinutes);
        if (elapsed < 0)
        {
            warnings.Add(Loc.T("Сохранение новее, чем часы компьютера, поэтому офлайн-время не считается. Проверьте дату и время в Windows.",
                               "The save is dated later than your PC clock, so no offline time counts. Check the date and time in Windows."));
            elapsed = 0;
        }
        long cap = settings.MaxOfflineDays * 1440L;
        if (elapsed > cap) { warnings.Add(Loc.T($"Офлайн дольше {settings.MaxOfflineDays} дн. — учитываются первые {settings.MaxOfflineDays} дн.",
                $"Offline for more than {settings.MaxOfflineDays} days — only the first {settings.MaxOfflineDays} days count.")); elapsed = cap; }

        var (_, snap, market, econ) = Load(b.GamePath, b.Hash);
        bool? syncLoaded = store.Meta(LoadedKey(profile.Dir)) switch { "yes" => true, "no" => false, _ => null };
        var gameVersion = GameCompat.GameVersion(_docs);
        if (_compat is not { } cc || cc.Hash != b.Hash || cc.Report.GameVersion != gameVersion)
            _compat = (b.Hash, GameCompat.Check(snap, gameVersion, GameCompat.SaveVersion(Path.Combine(Path.GetDirectoryName(b.GamePath)!, "info.sii"))));
        var compat = _compat.Value.Report;
        if (!compat.Ok)
            return new LauncherState(profile, b, period, null, elapsed, false, warnings,
                Loc.T($"Формат сохранения изменился (ETS2 {compat.GameVersion ?? "?"}): {string.Join("; ", compat.Problems.Take(3))}. OCS в него не пишет — дождитесь обновления OCS.",
                      $"The save format has changed (ETS2 {compat.GameVersion ?? "?"}): {string.Join("; ", compat.Problems.Take(3))}. OCS does not write to it — wait for an OCS update."),
                snap.Money, null, compat, syncLoaded);
        if (!compat.Tested)
            warnings.Add(Loc.T($"ETS2 {compat.GameVersion ?? "?"} (сохранение v{compat.SaveVersion ?? "?"}) ещё не проверялась с OCS. Всё нужное в сохранении на месте; перед первой синхронизацией OCS попросит подтверждение.",
                $"ETS2 {compat.GameVersion ?? "?"} (save v{compat.SaveVersion ?? "?"}) has not been tested with OCS yet. Everything OCS needs is in the save; you'll be asked to confirm before the first sync."));
        var sim = OfflineSim.Run(snap, market, econ, elapsed, $"{period.Id}:{period.BaseHash}", settings.Policy);
        var advice = Advisor.For(snap, sim, snap.Money + sim.MoneyChange, CurrencyOf(profile), Defs.CityName);
        return new LauncherState(profile, b, period, sim, elapsed, false, warnings, null, snap.Money, advice, compat, syncLoaded);
    }

    public string GameDocs => _docs;

    public IReadOnlyList<ModInfo> ModsOf(ProfileInfo p) => Mods.Read(SavesOf(p) ?? p.Dir, _docs);

    // what the company does if the game stays closed for more days: the same simulation, run further on;
    // the offline cap applies as it would to a real sync
    public IReadOnlyList<ForecastPoint> Forecast(LauncherState st, IReadOnlyList<int> days)
    {
        if (st.Base == null || st.Period == null || st.Sim == null || st.GameRunning) return [];
        var (_, snap, market, econ) = Load(st.Base.GamePath, st.Base.Hash);
        long cap = settings.MaxOfflineDays * 1440L;
        return days.Select(d =>
        {
            long minutes = st.ElapsedMinutes + d * 1440L;
            var sim = d == 0 ? st.Sim : OfflineSim.Run(snap, market, econ, Math.Min(minutes, cap), $"{st.Period.Id}:{st.Period.BaseHash}", settings.Policy);
            return new ForecastPoint(d, sim, st.BaseMoney + sim.MoneyChange, minutes > cap);
        }).ToList();
    }

    public int CalibratedOn(LauncherState st) => st.Base == null ? 0 : Load(st.Base.GamePath, st.Base.Hash).Econ.History.Count;

    public SaveSnapshot? Snapshot(LauncherState st) => st.Base == null ? null : Load(st.Base.GamePath, st.Base.Hash).Snap;

    public (SyncBuilder.Output Output, SimResult Sim) Preview(LauncherState st)
    {
        if (st.Sim == null || st.Base == null) throw new InvalidOperationException(st.Blocker ?? Loc.T("нечего синхронизировать", "nothing to sync"));
        var (_, snap, _, _) = Load(st.Base.GamePath, st.Base.Hash);
        var cur = CurrencyOf(st.Profile);
        return (SyncBuilder.Build(snap, st.Sim, v => cur.Format(v), Defs), st.Sim);
    }

    public SyncReport Sync(LauncherState st, DateTime nowUtc)
    {
        if (!st.CanSync) throw new InvalidOperationException(st.Blocker ?? (st.GameRunning ? Loc.T("ETS2 запущена", "ETS2 is running") : Loc.T("нечего синхронизировать", "nothing to sync")));
        if (_running()) throw new InvalidOperationException(Loc.T("ETS2 запущена — закройте игру.", "ETS2 is running — close the game."));
        using var one = new Mutex(false, @"Local\OcsSync");
        try { if (!one.WaitOne(TimeSpan.FromSeconds(60))) throw new TimeoutException(Loc.T("Идёт другая синхронизация.", "Another sync is running.")); }
        catch (AbandonedMutexException) { }
        try { return SyncLocked(st, nowUtc); }
        finally { one.ReleaseMutex(); }
    }

    SyncReport SyncLocked(LauncherState st, DateTime nowUtc)
    {
        if (store.PeriodByHash(st.Base!.Hash) is not { Status: PeriodStatus.Open })
            throw new InvalidOperationException(Loc.T("Офлайн-прогресс уже записан в сохранение «OCS · офлайн …».",
                "The offline progress is already written to \"OCS · offline …\"."));
        var fresh = NewestSave(st.Profile.Dir);
        if (fresh?.Hash != st.Base!.Hash)
            throw new InvalidOperationException(Loc.T("Пока OCS готовил синхронизацию, игра записала новое сохранение. Подождите пару секунд и нажмите кнопку ещё раз.",
                "The game wrote a new save while OCS was preparing the sync. Wait a few seconds and press the button again."));

        if (st.Compat is { Tested: false } c && store.Meta(CompatKey(c)) != "yes")
            throw new InvalidOperationException(Loc.T($"ETS2 {c.GameVersion} не проверялась с OCS — подтвердите синхронизацию.", $"ETS2 {c.GameVersion} has not been tested with OCS — confirm the sync first."));
        var (output, sim) = Preview(st);
        var backup = Backup(st.Profile.Dir, st.Base.Slot);
        var title = Loc.T($"OCS · офлайн {DateTime.Now:dd.MM HH:mm}", $"OCS · offline {DateTime.Now:dd.MM HH:mm}");
        var info = Path.Combine(Path.GetDirectoryName(st.Base.GamePath)!, "info.sii");
        var slotDir = SafeIo.WriteSlot(st.Profile.Dir, SyncSlot, title, output.Document, SaveFormat.Text, info, _docs, checkProcess: false);
        BumpFileTime(Path.Combine(slotDir, "info.sii"));

        var cur = CurrencyOf(st.Profile);
        var lines = new List<string> { Loc.T($"Офлайн {FormatSpan(sim.Elapsed)}, баланс {cur.Format(output.MoneyBefore)} → {cur.Format(output.MoneyAfter)}",
                                               $"Offline {FormatSpan(sim.Elapsed)}, balance {cur.Format(output.MoneyBefore)} → {cur.Format(output.MoneyAfter)}") };
        lines.AddRange(output.Summary);
        store.MarkApplied(st.Period!.Id, nowUtc, SyncSlot, string.Join("\n", lines));
        store.AddWrittenEntries(st.Profile.Dir, output.WrittenEntries);
        store.SetMeta(LoadedKey(st.Profile.Dir), "pending");
        RecordStats(st, sim, output.Document);
        foreach (var l in lines) store.Log(st.Profile.Dir, l, nowUtc);
        store.Log(st.Profile.Dir, Loc.T($"Записано сохранение «{title}». Резервная копия: {backup}",
            $"Save \"{title}\" written. Backup: {backup}"), nowUtc);
        return new SyncReport(SyncSlot, output.MoneyBefore, output.MoneyAfter, lines, backup);
    }

    void RecordStats(LauncherState st, SimResult sim, BsiiDocument written)
    {
        var deliveries = new List<Store.Delivery>();
        foreach (var p in sim.Drivers)
        {
            if (p.Outcome != DriverOutcome.NativeDeliveredByGame)
                foreach (var j in p.Completed)
                    deliveries.Add(new Store.Delivery(p.Driver.Id, j.Offer.SourceCity, j.Offer.TargetCity, j.Empty ? "" : j.Offer.CargoToken, j.Offer.DistanceKm,
                        j.Pay.Revenue, j.Pay.Wage, j.Pay.Maintenance, j.Pay.Fuel, j.Pay.Net, j.Xp,
                        (st.RealTime(j.Schedule.End) ?? DateTime.Now).ToUniversalTime()));
            var paidByGame = p.Outcome == DriverOutcome.NativeDeliveredByGame ? p.Completed.FirstOrDefault() : p.Current;
            if (paidByGame != null && p.Outcome != DriverOutcome.Unchanged)
            {
                var log = written.ById(written.ById(p.Driver.Id)!.Get("profit_log"));
                store.AddCheck(st.Profile.Dir, st.Period!.Id, p.Driver.Id, paidByGame.Offer.CargoToken, paidByGame.Offer.TargetCompany,
                    paidByGame.Pay.Net, log?.GetArray("stats_data").Length ?? 0, paidByGame.Offer.DistanceKm);
            }
        }
        store.AddDeliveries(st.Profile.Dir, st.Period!.Id, deliveries);
    }

    void ResolveChecks(string profileDir, SaveSnapshot snap, DateTime nowUtc)
    {
        foreach (var c in store.Checks(profileDir, pendingOnly: true))
        {
            var driver = snap.Doc.ById(c.Driver);
            var log = driver == null ? null : snap.Doc.ById(driver.Get("profit_log"));
            if (log == null) continue;
            var parts = c.Target.Split('.');
            foreach (var e in log.GetArray("stats_data").Skip(c.LogCount).Select(snap.Doc.ById).OfType<SiiUnit>())
            {
                if (e.Get("cargo") != c.Cargo || e.Get("destination_city") != parts[^1] || e.Get("destination_company") != parts[^2]) continue;
                if (c.Km > 0 && int.TryParse(e.Get("distance"), out var km) && Math.Abs(km - c.Km) > c.Km * 0.2) continue;
                long actual = e.GetLong("revenue") - e.GetLong("wage") - e.GetLong("maintenance") - e.GetLong("fuel");
                store.ResolveCheck(c.Id, actual, nowUtc);
                break;
            }
        }
    }

    // ---- the original profile and its "OCS <name>" copy ----

    public static string? SavesOf(ProfileInfo p) => p.Cloud ? ProfileSync.SteamCloudSaves(Path.GetFileName(p.Dir)) : p.Dir;

    // the profile an OCS copy was made from (matched by folder, so it is still found after Steam Cloud is turned off)
    public ProfileInfo? OriginalOf(ProfileInfo copy, IReadOnlyList<ProfileInfo>? all = null)
    {
        if (copy.Cloud || ProfileSync.SourceOf(copy.Dir) is not { } src) return null;
        var folder = Path.GetFileName(src.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        all ??= Profiles();
        var same = all.Where(p => p.Dir != copy.Dir && Path.GetFileName(p.Dir).Equals(folder, StringComparison.OrdinalIgnoreCase)).ToList();
        return same.FirstOrDefault(p => !p.Cloud) ?? same.FirstOrDefault();
    }

    // the "OCS <name>" copy of this profile (other copies, like a test profile, don't count)
    public ProfileInfo? CopyOf(ProfileInfo original)
    {
        var all = Profiles();
        return all.FirstOrDefault(p => p.Connected && !p.Cloud && p.Name == ProfileSync.Prefix + original.Name && OriginalOf(p, all)?.Dir == original.Dir);
    }

    public ProfileInfo CreateCopy(ProfileInfo original)
    {
        if (_running()) throw new InvalidOperationException(Loc.T("Закройте ETS2.", "Close ETS2 first."));
        if (CopyOf(original) is { } existing) return existing;
        var saves = SavesOf(original) ?? throw new InvalidOperationException(Loc.T("Не нашёл сохранения профиля.", "The profile's saves were not found."));
        var dir = SafeIo.CreateTestProfile(saves, original.Cloud ? original.Dir : null, ProfileSync.Prefix + original.Name, _docs, checkProcess: false);
        store.Log(dir, Loc.T($"Создана копия «{ProfileSync.Prefix}{original.Name}» из «{original.Name}». Оригинал не изменялся.",
            $"Created \"{ProfileSync.Prefix}{original.Name}\" from \"{original.Name}\". The original was not changed."));
        return Profiles().Single(p => p.Dir == dir);
    }

    // the original's newest save becomes the base of the copy
    public string TakeFromOriginal(ProfileInfo copy)
    {
        if (_running()) throw new InvalidOperationException(Loc.T("Закройте ETS2.", "Close ETS2 first."));
        var original = OriginalOf(copy) ?? throw new InvalidOperationException(Loc.T("Исходный профиль не найден.", "The original profile was not found."));
        var src = (SavesOf(original) is { } root ? ProfileSync.Newest(root) : null)
            ?? throw new InvalidOperationException(Loc.T($"В «{original.Name}» нет сохранений.", $"\"{original.Name}\" has no saves."));
        var backup = FullBackup(copy.Dir, "before-take");
        // the save keeps its time, so the offline period starts when the original was last played;
        // a save older than what the copy has would not become the base, so it is dated now
        var newestHere = NewestSave(copy.Dir);
        var when = newestHere != null && src.WrittenUtc <= newestHere.WrittenUtc ? DateTime.UtcNow : src.WrittenUtc;
        SafeIo.CopySlot(src.Dir, copy.Dir, ProfileSync.TakenSlot, Loc.T($"Из {original.Name} · {DateTime.Now:dd.MM HH:mm}", $"From {original.Name} · {DateTime.Now:dd.MM HH:mm}"),
            when, setGameFileTime: true, _docs, checkProcess: false);
        _cache = null;
        _compat = null;
        store.Log(copy.Dir, Loc.T($"Взят прогресс из «{original.Name}» (сохранение {src.Slot}, {src.WrittenUtc.ToLocalTime():dd.MM HH:mm}). Копия до этого: {backup}",
            $"Took the progress of \"{original.Name}\" (save {src.Slot}, {src.WrittenUtc.ToLocalTime():dd.MM HH:mm}). The copy before that: {backup}"));
        return backup;
    }

    // the copy's newest save goes into the original as one extra slot, after a full backup of the original
    public string HandBack(ProfileInfo copy)
    {
        if (_running()) throw new InvalidOperationException(Loc.T("Закройте ETS2.", "Close ETS2 first."));
        var original = OriginalOf(copy) ?? throw new InvalidOperationException(Loc.T("Исходный профиль не найден.", "The original profile was not found."));
        if (original.Cloud)
            throw new InvalidOperationException(Loc.T(
                $"«{original.Name}» хранится в Steam Cloud. Steam ведёт свой список этих файлов, и запись туда в обход игры он может затереть. " +
                $"В игре: Профиль → Редактировать «{original.Name}» → снять «Использовать Steam Cloud». После переноса галочку можно вернуть — игра сама зальёт профиль в облако.",
                $"\"{original.Name}\" is kept in Steam Cloud. Steam keeps its own list of those files and may overwrite anything written there behind the game's back. " +
                $"In the game: Profile → Edit \"{original.Name}\" → untick \"Use Steam Cloud\". After the transfer you can tick it again and the game uploads the profile."));
        var src = ProfileSync.Newest(copy.Dir) ?? throw new InvalidOperationException(Loc.T("В копии нет сохранений.", "The copy has no saves."));
        var backup = FullBackup(original.Dir, "before-handback");
        SafeIo.CopySlot(src.Dir, original.Dir, ProfileSync.BackSlot, Loc.T($"Из OCS · {DateTime.Now:dd.MM HH:mm}", $"From OCS · {DateTime.Now:dd.MM HH:mm}"),
            DateTime.UtcNow, setGameFileTime: true, _docs, checkProcess: false);
        var text = Loc.T($"Прогресс перенесён в «{original.Name}»: сохранение «Из OCS». Полная копия «{original.Name}» до переноса: {backup}",
            $"Progress moved to \"{original.Name}\": save \"From OCS\". Full backup of \"{original.Name}\" before that: {backup}");
        store.Log(copy.Dir, text);
        store.Log(original.Dir, text);
        return backup;
    }

    public IReadOnlyList<BackupInfo> Backups(ProfileInfo p)
    {
        var dir = Path.Combine(_backups, Path.GetFileName(p.Dir));
        if (!Directory.Exists(dir)) return [];
        var list = new List<BackupInfo>();
        foreach (var f in Directory.GetFiles(dir, "*.zip"))
        {
            try
            {
                using var z = ZipFile.OpenRead(f);
                var slots = z.Entries.Select(e => e.FullName.Replace(Path.DirectorySeparatorChar, '/').Split('/'))
                    .Select(parts => Array.IndexOf(parts, "save") is var i and >= 0 && i + 2 < parts.Length ? parts[i + 1] : null)
                    .OfType<string>().Distinct().Order(StringComparer.Ordinal).ToList();
                bool full = Path.GetFileName(f).StartsWith("before-", StringComparison.Ordinal);
                list.Add(new BackupInfo(f, File.GetCreationTime(f), full, new FileInfo(f).Length, slots));
            }
            catch (InvalidDataException) { }
        }
        return list.OrderByDescending(b => b.Created).ToList();
    }

    // puts the files from a backup back into the profile; nothing is deleted, and the current state is zipped first
    public string Restore(ProfileInfo p, string zip)
    {
        if (p.Cloud) throw new InvalidOperationException(Loc.T("Профиль в Steam Cloud.", "This is a Steam Cloud profile."));
        if (_running()) throw new InvalidOperationException(Loc.T("Закройте ETS2.", "Close ETS2 first."));
        var own = Path.GetFullPath(Path.Combine(_backups, Path.GetFileName(p.Dir))) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(zip).StartsWith(own, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(Loc.T("Эта копия не от этого профиля.", "This backup belongs to another profile."));
        var root = Path.GetFullPath(p.Dir) + Path.DirectorySeparatorChar;
        var before = FullBackup(p.Dir, "before-restore");
        int files = 0;
        using (var z = ZipFile.OpenRead(zip))
        {
            string prefix = Path.GetFileName(p.Dir) + "/";
            foreach (var e in z.Entries)
            {
                if (e.FullName.EndsWith('/')) continue;
                var name = e.FullName.Replace(Path.DirectorySeparatorChar, '/');
                if (name.StartsWith(prefix, StringComparison.Ordinal)) name = name[prefix.Length..];
                var target = Path.GetFullPath(Path.Combine(p.Dir, name));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, overwrite: true);
                files++;
            }
        }
        _cache = null;
        _compat = null;
        store.Log(p.Dir, Loc.T($"Восстановлено из {Path.GetFileName(zip)}: файлов {files}. Состояние до восстановления: {before}",
            $"Restored from {Path.GetFileName(zip)}: {files} files. State before the restore: {before}"));
        return before;
    }

    static string FreeName(string dir, string stem)
    {
        var path = Path.Combine(dir, stem + ".zip");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{stem}-{i}.zip");
        return path;
    }

    string FullBackup(string profileDir, string reason)
    {
        var dir = Path.Combine(_backups, Path.GetFileName(profileDir));
        Directory.CreateDirectory(dir);
        var zip = FreeName(dir, $"{reason}-{DateTime.Now:yyyyMMdd-HHmmss}");
        ZipFile.CreateFromDirectory(profileDir, zip, CompressionLevel.Optimal, includeBaseDirectory: true);
        return zip;
    }

    static void BumpFileTime(string infoPath)
    {
        var text = File.ReadAllText(infoPath);
        var unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        File.WriteAllText(infoPath, Regex.Replace(text, @"(?m)^ file_time: \d+", " file_time: " + unix), new UTF8Encoding(false));
    }

    string Backup(string profileDir, string baseSlot)
    {
        var dir = Path.Combine(_backups, Path.GetFileName(profileDir));
        Directory.CreateDirectory(dir);
        var zip = FreeName(dir, $"{DateTime.Now:yyyyMMdd-HHmmss}");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var slot in new[] { baseSlot, SyncSlot }.Distinct())
            {
                var sd = Path.Combine(profileDir, "save", slot);
                if (!Directory.Exists(sd)) continue;
                foreach (var f in Directory.GetFiles(sd)) z.CreateEntryFromFile(f, $"save/{slot}/{Path.GetFileName(f)}");
            }
            var prof = Path.Combine(profileDir, "profile.sii");
            if (File.Exists(prof)) z.CreateEntryFromFile(prof, "profile.sii");
        }
        foreach (var old in Directory.GetFiles(dir, "2*.zip").OrderByDescending(f => f).Skip(30)) File.Delete(old);
        return zip;
    }

    public static void LaunchGame() =>
        Process.Start(new ProcessStartInfo("steam://rungameid/227300") { UseShellExecute = true });

    string? LastLoadedSlot(string profileDir)
    {
        var log = Path.Combine(_docs, "game.log.txt");
        if (!File.Exists(log)) return null;
        var hex = Path.GetFileName(profileDir);
        string? last = null;
        try
        {
            using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs);
            while (sr.ReadLine() is { } line)
            {
                var m = Regex.Match(line, @"Loading save\. .*slot: ([^,]+), path: .*/profiles/" + hex + "/");
                if (m.Success) last = m.Groups[1].Value;
            }
        }
        catch (IOException) { return null; }
        return last;
    }

    public static string FormatSpan(long minutes)
    {
        if (minutes < 60) return Loc.T($"{minutes} мин", $"{minutes} min");
        long d = minutes / 1440, h = minutes % 1440 / 60, m = minutes % 60;
        return d > 0 ? Loc.T($"{d} дн. {h} ч {m:00} мин", $"{d} d {h} h {m:00} min") : Loc.T($"{h} ч {m:00} мин", $"{h} h {m:00} min");
    }
}
