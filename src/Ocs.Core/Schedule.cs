namespace Ocs.Core;

public enum DriverPhase { Idle = 1, Driving = 2, Resting = 4 }

public sealed record ScheduledEvent(long Time, int Param);

public sealed record JobSchedule(long Start, int UsedAtStart, int DriveMinutes, int FerryMinutes, IReadOnlyList<ScheduledEvent> Events)
{
    // all three match def/economy_data.sii: simulation_avg_speed 62, maximum_driving_time 660, sleeping_time 540
    public const double KmPerMinute = 1.0333;
    public const int ShiftMinutes = 660;
    public const int RestMinutes = 540;
    // gap between a delivery and the next job, seen in real saves
    public const int SearchMinutes = 28;

    public long End => Events[^1].Time;
    public int OnDutyAtStart => UsedAtStart + DriveMinutes;
    public int UsedAtEnd => OnDutyAtStart - ShiftMinutes * Events.Count(e => e.Param == 2);

    public static int DriveMinutesFor(int km) => (int)Math.Round(km / KmPerMinute);

    public static JobSchedule Build(long start, int usedAtStart, int km, int ferryMinutes)
    {
        int drive = DriveMinutesFor(km);
        var ev = new List<ScheduledEvent>();
        long t = start;
        int budget = ShiftMinutes - Math.Clamp(usedAtStart, 0, ShiftMinutes);
        int left = drive;
        if (budget <= 0)
        {
            ev.Add(new(t, 1)); t += RestMinutes; ev.Add(new(t, 2)); budget = ShiftMinutes;
        }
        while (left > budget)
        {
            t += budget; ev.Add(new(t, 1));
            t += RestMinutes; ev.Add(new(t, 2));
            left -= budget; budget = ShiftMinutes;
        }
        t += left + ferryMinutes;
        ev.Add(new(t, 4));
        return new JobSchedule(start, Math.Clamp(usedAtStart, 0, ShiftMinutes), drive, ferryMinutes, ev);
    }

    public (DriverPhase Phase, int OnDuty, IReadOnlyList<ScheduledEvent> Pending) StateAt(long now)
    {
        var past = Events.Where(e => e.Time <= now).ToList();
        int wakes = past.Count(e => e.Param == 2);
        var phase = past.Count == 0 || past[^1].Param == 2 ? DriverPhase.Driving : DriverPhase.Resting;
        return (phase, OnDutyAtStart - ShiftMinutes * wakes, Events.Where(e => e.Time > now).ToList());
    }

    public double Progress(long now) => Math.Clamp((double)(now - Start) / Math.Max(1, End - Start), 0, 1);

    // share of the road behind the truck: rest stops count as standing still (the ferry counts as road)
    public double RouteProgress(double now)
    {
        double driven = 0, total = 0, prev = Start;
        bool driving = true;
        foreach (var e in Events)
        {
            double len = e.Time - prev;
            if (driving) { total += len; driven += Math.Clamp(now - prev, 0, len); }
            driving = e.Param != 1;
            prev = e.Time;
        }
        return total <= 0 ? (now >= End ? 1 : 0) : Math.Clamp(driven / total, 0, 1);
    }
}
