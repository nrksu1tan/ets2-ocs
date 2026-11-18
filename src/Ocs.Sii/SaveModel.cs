using System.Globalization;

namespace Ocs.Sii;

public sealed record DriverEvent(string EventId, long Time, string Param);

public sealed record JobInfo(
    string Id, string Cargo, string SourceCompany, string TargetCompany,
    long StartTime, long PlannedDistanceKm, string FerryTime, string Raw);

public sealed record DriverSnapshot(
    int Index, string Id, string Garage, string State, long OnDutyTimer, string CurrentCity, string Hometown,
    string Flags, string ReadinessTimer, string UndrivableTimer, string AssignedTruck,
    JobInfo? Job, IReadOnlyList<DriverEvent> Events, IReadOnlyDictionary<string, string> AllFields);

public sealed class SaveSnapshot
{
    public required string Path { get; init; }
    public required BsiiDocument Doc { get; init; }
    public long GameTime { get; init; }
    public long Money { get; init; }
    public required IReadOnlyList<DriverSnapshot> Drivers { get; init; }

    public static SaveSnapshot Load(string gameSii)
    {
        var doc = BsiiDocument.Load(gameSii);
        var economy = doc.OfType("economy").Single();
        var bank = doc.ById(economy.Get("bank")) ?? throw new InvalidDataException("bank unit missing");
        var player = doc.ById(economy.Get("player")) ?? throw new InvalidDataException("player unit missing");
        var queue = doc.ById(economy.Get("event_queue"));

        var eventsByUnit = new Dictionary<string, List<DriverEvent>>();
        foreach (var evId in queue?.GetArray("data") ?? [])
        {
            var ev = doc.ById(evId);
            if (ev == null) continue;
            var link = ev.Get("unit_link");
            if (!eventsByUnit.TryGetValue(link, out var list)) eventsByUnit[link] = list = [];
            list.Add(new DriverEvent(evId, ev.GetLong("time"), ev.Get("param")));
        }

        var garageOf = new Dictionary<string, string>();
        foreach (var g in doc.OfType("garage"))
            foreach (var d in g.GetArray("drivers"))
                if (d != "null") garageOf[d] = g.Id;

        var ids = player.GetArray("drivers");
        string At(string name, int i) { var a = player.GetArray(name); return i < a.Length ? a[i] : ""; }

        var drivers = new List<DriverSnapshot>();
        for (int i = 0; i < ids.Length; i++)
        {
            var u = doc.ById(ids[i]);
            if (u == null || u.TypeName != "driver_ai") continue;
            JobInfo? job = null;
            var jobId = u.Get("driver_job");
            if (jobId != "null" && doc.ById(jobId) is { } j)
                job = new JobInfo(j.Id, j.Get("cargo"), j.Get("source_company"), j.Get("target_company"),
                    j.GetLong("start_time"), j.GetLong("planned_distance_km"), j.Get("ferry_time"),
                    SiiText.Unit(j));
            drivers.Add(new DriverSnapshot(
                i, u.Id, garageOf.GetValueOrDefault(u.Id, "?"), u.Get("state"), u.GetLong("on_duty_timer"),
                u.Get("current_city"), u.Get("hometown"),
                At("driver_flags", i), At("driver_readiness_timer", i), At("driver_undrivable_truck_timers", i),
                u.Get("assigned_truck"), job, eventsByUnit.GetValueOrDefault(u.Id) ?? [],
                u.Fields.Where(f => !f.IsArray).ToDictionary(f => f.Name, f => f.Value)));
        }

        return new SaveSnapshot
        {
            Path = gameSii,
            Doc = doc,
            GameTime = economy.GetLong("game_time"),
            Money = bank.GetLong("money_account"),
            Drivers = drivers,
        };
    }

    public static string FormatGameTime(long minutes)
    {
        long day = minutes / 1440, h = minutes % 1440 / 60, m = minutes % 60;
        return string.Create(CultureInfo.InvariantCulture, $"d{day} {h:00}:{m:00}");
    }
}
