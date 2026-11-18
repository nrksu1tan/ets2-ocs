namespace Ocs.Sii;

public enum OverdueMode
{
    Clamp,
    Past,
}

public sealed record ShiftedEvent(string EventId, string Param, long OldTime, long NewTime, bool Overdue);

public sealed record ShiftPlan(
    string DriverId, long Minutes, long GameTime, OverdueMode Mode,
    long OldJobStart, long NewJobStart, IReadOnlyList<ShiftedEvent> Events,
    long LeftoverMinutes);

public static class DriverTransfer
{
    public static ShiftPlan Plan(SaveSnapshot snap, string driverId, long minutes, OverdueMode mode)
    {
        if (minutes <= 0) throw new ArgumentOutOfRangeException(nameof(minutes), "shift must be positive");
        var d = snap.Drivers.FirstOrDefault(x => x.Id == driverId)
            ?? throw new ArgumentException($"{driverId} is not a hired driver of this company");
        if (d.Job is null || d.Job.Cargo == "null")
            throw new InvalidOperationException($"{driverId} has no job in progress (state {d.State})");
        if (d.Events.Count == 0)
            throw new InvalidOperationException($"{driverId} has a job but no scheduled events; refusing to guess");

        long now = snap.GameTime;
        var ordered = d.Events.OrderBy(e => e.Time).ToList();
        long lastEvent = ordered[^1].Time;
        long leftover = Math.Max(0, minutes - (lastEvent - now));

        var result = new List<ShiftedEvent>();
        int k = 0;
        foreach (var e in ordered)
        {
            long t = e.Time - minutes;
            bool overdue = t <= now;
            // overdue events go right after "now", the game then fires them itself on load
            if (overdue && mode == OverdueMode.Clamp) t = now + 1 + k++;
            if (t < 0) throw new InvalidOperationException("shift would produce a negative event time");
            result.Add(new ShiftedEvent(e.EventId, e.Param, e.Time, t, overdue));
        }

        long newStart = Math.Max(0, d.Job.StartTime - minutes);
        return new ShiftPlan(driverId, minutes, now, mode, d.Job.StartTime, newStart, result, leftover);
    }

    public static void Apply(PayloadEditor ed, SaveSnapshot snap, ShiftPlan plan)
    {
        var q = new EventQueueEditor(ed);
        Apply(ed, q, plan);
        q.Commit();
    }

    public static void Apply(PayloadEditor ed, EventQueueEditor q, ShiftPlan plan)
    {
        var doc = ed.Source;
        var driver = doc.ById(plan.DriverId)!;
        var job = doc.ById(driver.Get("driver_job"))!;
        foreach (var e in plan.Events) q.SetTime(e.EventId, e.NewTime);
        if (plan.NewJobStart != plan.OldJobStart)
            ed.SetInteger(job, "start_time", plan.NewJobStart);
    }
}
