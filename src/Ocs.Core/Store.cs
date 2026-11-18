using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Ocs.Core;

public enum PeriodStatus { Open, Applied, Abandoned }

public sealed record Period(long Id, string ProfileDir, string BaseSlot, string BaseHash, long BaseGameTime,
    DateTime StartedUtc, PeriodStatus Status, DateTime? SyncedUtc, string? ResultSlot, string? Summary);

public sealed class Store : IDisposable
{
    readonly SqliteConnection _db;
    readonly object _gate = new();

    // OCS_DATA_DIR: developer override, e.g. to try the app on a copy without touching the real database
    public static string DefaultPath =>
        Path.Combine(Environment.GetEnvironmentVariable("OCS_DATA_DIR") is { Length: > 0 } dir ? dir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OCS"), "ocs.db");

    public Store(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _db = new SqliteConnection($"Data Source={path}");
        _db.Open();
        Exec("""
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS periods(
              id INTEGER PRIMARY KEY, profile TEXT NOT NULL, base_slot TEXT NOT NULL, base_hash TEXT NOT NULL UNIQUE,
              base_game_time INTEGER NOT NULL, started_utc TEXT NOT NULL, status TEXT NOT NULL,
              synced_utc TEXT, result_slot TEXT, summary TEXT);
            CREATE TABLE IF NOT EXISTS log(id INTEGER PRIMARY KEY, ts_utc TEXT NOT NULL, profile TEXT, text TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS deliveries(
              id INTEGER PRIMARY KEY, profile TEXT NOT NULL, period_id INTEGER NOT NULL, driver TEXT NOT NULL,
              source TEXT NOT NULL, target TEXT NOT NULL, cargo TEXT NOT NULL, km INTEGER NOT NULL,
              revenue INTEGER NOT NULL, wage INTEGER NOT NULL, maintenance INTEGER NOT NULL, fuel INTEGER NOT NULL,
              net INTEGER NOT NULL, xp INTEGER NOT NULL, done_utc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS driver_custom(
              profile TEXT NOT NULL, driver TEXT NOT NULL, name TEXT, avatar INTEGER, PRIMARY KEY(profile, driver));
            CREATE TABLE IF NOT EXISTS checks(
              id INTEGER PRIMARY KEY, profile TEXT NOT NULL, period_id INTEGER NOT NULL, driver TEXT NOT NULL,
              cargo TEXT NOT NULL, target TEXT NOT NULL, estimate INTEGER NOT NULL, log_count INTEGER NOT NULL,
              actual INTEGER, resolved_utc TEXT, km INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS written_entries(profile TEXT NOT NULL, key TEXT NOT NULL, PRIMARY KEY(profile, key));
            """);
        using (var info = Cmd("SELECT COUNT(*) FROM pragma_table_info('checks') WHERE name='km'", []))
            if (Convert.ToInt32(info.ExecuteScalar()) == 0) Exec("ALTER TABLE checks ADD COLUMN km INTEGER NOT NULL DEFAULT 0");
    }

    public void Dispose() => _db.Dispose();

    void Exec(string sql, params (string, object?)[] args)
    {
        lock (_gate)
        {
            using var c = Cmd(sql, args);
            c.ExecuteNonQuery();
        }
    }

    T Locked<T>(Func<T> f) { lock (_gate) return f(); }

    SqliteCommand Cmd(string sql, (string, object?)[] args)
    {
        var c = _db.CreateCommand();
        c.CommandText = sql;
        foreach (var (k, v) in args) c.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return c;
    }

    static string Iso(DateTime t) => t.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    static DateTime FromIso(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();

    public Period? PeriodByHash(string hash) => Locked(() => Query("SELECT * FROM periods WHERE base_hash=$h", ("$h", hash)).FirstOrDefault());
    public Period? OpenPeriod(string profile) => Locked(() =>
        Query("SELECT * FROM periods WHERE profile=$p AND status='Open' ORDER BY id DESC LIMIT 1", ("$p", profile)).FirstOrDefault());
    public Period? LastApplied(string profile) => Locked(() =>
        Query("SELECT * FROM periods WHERE profile=$p AND status='Applied' ORDER BY id DESC LIMIT 1", ("$p", profile)).FirstOrDefault());

    public Period StartPeriod(string profile, string slot, string hash, long gameTime, DateTime startedUtc)
    {
        lock (_gate) return StartPeriodLocked(profile, slot, hash, gameTime, startedUtc);
    }

    Period StartPeriodLocked(string profile, string slot, string hash, long gameTime, DateTime startedUtc)
    {
        using var tx = _db.BeginTransaction();
        Exec("UPDATE periods SET status='Abandoned' WHERE profile=$p AND status='Open'", ("$p", profile));
        Exec("INSERT INTO periods(profile, base_slot, base_hash, base_game_time, started_utc, status) VALUES($p,$s,$h,$g,$t,'Open')",
            ("$p", profile), ("$s", slot), ("$h", hash), ("$g", gameTime), ("$t", Iso(startedUtc)));
        tx.Commit();
        return Query("SELECT * FROM periods WHERE base_hash=$h", ("$h", hash)).First();
    }

    public void MarkApplied(long id, DateTime syncedUtc, string resultSlot, string summary)
    {
        lock (_gate) MarkAppliedLocked(id, syncedUtc, resultSlot, summary);
    }

    void MarkAppliedLocked(long id, DateTime syncedUtc, string resultSlot, string summary)
    {
        using var c = Cmd("UPDATE periods SET status='Applied', synced_utc=$t, result_slot=$r, summary=$s WHERE id=$id AND status='Open'",
            [("$t", Iso(syncedUtc)), ("$r", resultSlot), ("$s", summary), ("$id", id)]);
        if (c.ExecuteNonQuery() != 1) throw new InvalidOperationException($"period {id} is not open; refusing to apply it twice");
    }

    IEnumerable<Period> Query(string sql, params (string, object?)[] args)
    {
        using var c = Cmd(sql, args);
        using var r = c.ExecuteReader();
        var list = new List<Period>();
        while (r.Read())
            list.Add(new Period(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4), FromIso(r.GetString(5)),
                Enum.Parse<PeriodStatus>(r.GetString(6)), r.IsDBNull(7) ? null : FromIso(r.GetString(7)),
                r.IsDBNull(8) ? null : r.GetString(8), r.IsDBNull(9) ? null : r.GetString(9)));
        return list;
    }

    public void Log(string? profile, string text, DateTime? at = null) =>
        Exec("INSERT INTO log(ts_utc, profile, text) VALUES($t,$p,$x)", ("$t", Iso(at ?? DateTime.UtcNow)), ("$p", profile), ("$x", text));

    public IReadOnlyList<(DateTime At, string Text)> RecentLog(string? profile, int limit = 200) => Locked(() => RecentLogLocked(profile, limit));

    IReadOnlyList<(DateTime At, string Text)> RecentLogLocked(string? profile, int limit)
    {
        using var c = Cmd("SELECT ts_utc, text FROM log WHERE profile IS $p OR $p IS NULL ORDER BY id DESC LIMIT $n", [("$p", profile), ("$n", limit)]);
        using var r = c.ExecuteReader();
        var list = new List<(DateTime, string)>();
        while (r.Read()) list.Add((FromIso(r.GetString(0)), r.GetString(1)));
        return list;
    }

    public sealed record Delivery(string Driver, string Source, string Target, string Cargo, int Km,
        long Revenue, long Wage, long Maintenance, long Fuel, long Net, long Xp, DateTime DoneUtc);

    public sealed record Check(long Id, string Driver, string Cargo, string Target, long Estimate, int LogCount, long? Actual, int Km = 0);

    public void AddWrittenEntries(string profile, IEnumerable<string> keys)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            foreach (var k in keys) Exec("INSERT OR IGNORE INTO written_entries(profile, key) VALUES($p,$k)", ("$p", profile), ("$k", k));
            tx.Commit();
        }
    }

    public HashSet<string> WrittenEntries(string profile) => Locked(() =>
    {
        using var c = Cmd("SELECT key FROM written_entries WHERE profile=$p", [("$p", profile)]);
        using var r = c.ExecuteReader();
        var set = new HashSet<string>(StringComparer.Ordinal);
        while (r.Read()) set.Add(r.GetString(0));
        return set;
    });

    public void AddDeliveries(string profile, long periodId, IEnumerable<Delivery> items)
    {
        lock (_gate) AddDeliveriesLocked(profile, periodId, items);
    }

    void AddDeliveriesLocked(string profile, long periodId, IEnumerable<Delivery> items)
    {
        using var tx = _db.BeginTransaction();
        foreach (var d in items)
            Exec("""
                INSERT INTO deliveries(profile, period_id, driver, source, target, cargo, km, revenue, wage, maintenance, fuel, net, xp, done_utc)
                VALUES($p,$pid,$d,$s,$t,$c,$km,$r,$w,$m,$f,$n,$x,$at)
                """, ("$p", profile), ("$pid", periodId), ("$d", d.Driver), ("$s", d.Source), ("$t", d.Target), ("$c", d.Cargo),
                ("$km", d.Km), ("$r", d.Revenue), ("$w", d.Wage), ("$m", d.Maintenance), ("$f", d.Fuel), ("$n", d.Net), ("$x", d.Xp),
                ("$at", Iso(d.DoneUtc)));
        tx.Commit();
    }

    public IReadOnlyList<Delivery> Deliveries(string profile) => Locked(() => DeliveriesLocked(profile));

    IReadOnlyList<Delivery> DeliveriesLocked(string profile)
    {
        using var c = Cmd("SELECT driver, source, target, cargo, km, revenue, wage, maintenance, fuel, net, xp, done_utc FROM deliveries WHERE profile=$p ORDER BY done_utc", [("$p", profile)]);
        using var r = c.ExecuteReader();
        var list = new List<Delivery>();
        while (r.Read())
            list.Add(new Delivery(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetInt64(5), r.GetInt64(6),
                r.GetInt64(7), r.GetInt64(8), r.GetInt64(9), r.GetInt64(10), FromIso(r.GetString(11))));
        return list;
    }

    public void AddCheck(string profile, long periodId, string driver, string cargo, string target, long estimate, int logCount, int km = 0) =>
        Exec("INSERT INTO checks(profile, period_id, driver, cargo, target, estimate, log_count, km) VALUES($p,$pid,$d,$c,$t,$e,$l,$k)",
            ("$p", profile), ("$pid", periodId), ("$d", driver), ("$c", cargo), ("$t", target), ("$e", estimate), ("$l", logCount), ("$k", km));

    public IReadOnlyList<Check> Checks(string profile, bool pendingOnly) => Locked(() => ChecksLocked(profile, pendingOnly));

    IReadOnlyList<Check> ChecksLocked(string profile, bool pendingOnly)
    {
        using var c = Cmd("SELECT id, driver, cargo, target, estimate, log_count, actual, km FROM checks WHERE profile=$p" +
            (pendingOnly ? " AND actual IS NULL" : "") + " ORDER BY id", [("$p", profile)]);
        using var r = c.ExecuteReader();
        var list = new List<Check>();
        while (r.Read())
            list.Add(new Check(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4), r.GetInt32(5), r.IsDBNull(6) ? null : r.GetInt64(6), r.GetInt32(7)));
        return list;
    }

    public void ResolveCheck(long id, long actual, DateTime at) =>
        Exec("UPDATE checks SET actual=$a, resolved_utc=$t WHERE id=$id", ("$a", actual), ("$t", Iso(at)), ("$id", id));

    public string? Meta(string key) => Locked(() =>
    {
        using var c = Cmd("SELECT value FROM meta WHERE key=$k", [("$k", key)]);
        return c.ExecuteScalar() as string;
    });

    public sealed record DriverCustom(string? Name, int? Avatar);

    public IReadOnlyDictionary<string, DriverCustom> DriverCustoms(string profile) => Locked(() =>
    {
        using var c = Cmd("SELECT driver, name, avatar FROM driver_custom WHERE profile=$p", [("$p", profile)]);
        using var r = c.ExecuteReader();
        var d = new Dictionary<string, DriverCustom>();
        while (r.Read()) d[r.GetString(0)] = new DriverCustom(r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetInt32(2));
        return (IReadOnlyDictionary<string, DriverCustom>)d;
    });

    public void SetDriverCustom(string profile, string driver, string? name, int? avatar) =>
        Exec("""
            INSERT INTO driver_custom(profile, driver, name, avatar) VALUES($p,$d,$n,$a)
            ON CONFLICT(profile, driver) DO UPDATE SET name=excluded.name, avatar=excluded.avatar
            """, ("$p", profile), ("$d", driver), ("$n", string.IsNullOrWhiteSpace(name) ? null : name.Trim()), ("$a", avatar));

    public void SetMeta(string key, string value) =>
        Exec("INSERT INTO meta(key, value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$k", key), ("$v", value));
}
