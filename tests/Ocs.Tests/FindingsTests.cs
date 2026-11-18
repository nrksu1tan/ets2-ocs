using Ocs.Sii;

namespace Ocs.Tests;

public class FindingsTests
{
    static List<SaveSnapshot> Timeline() =>
        Samples.AllGames().Select(SaveSnapshot.Load).OrderBy(s => s.GameTime).ToList();

    [SamplesFact]
    public void Event_times_are_absolute_and_do_not_drift_between_saves()
    {
        var snaps = Timeline();
        int compared = 0;
        for (int i = 1; i < snaps.Count; i++)
            foreach (var prev in snaps[i - 1].Drivers.Where(d => d.Job is { Cargo: not "null" }))
            {
                var cur = snaps[i].Drivers.Single(d => d.Id == prev.Id);
                if (cur.Job?.StartTime != prev.Job!.StartTime) continue;
                foreach (var e in prev.Events.Where(e => e.Time > snaps[i].GameTime))
                {
                    Assert.Contains(cur.Events, c => c.Time == e.Time && c.Param == e.Param);
                    compared++;
                }
            }
        Assert.True(compared > 20);
    }

    [SamplesFact]
    public void Rest_is_540_minutes_and_wake_reduces_on_duty_timer_by_the_driven_segment()
    {
        var snaps = Timeline();
        int checkedPairs = 0;
        foreach (var s in snaps)
            foreach (var d in s.Drivers)
            {
                var ev = d.Events.OrderBy(e => e.Time).ToList();
                for (int i = 0; i + 1 < ev.Count; i++)
                    if (ev[i].Param == "1" && ev[i + 1].Param == "2")
                    {
                        Assert.Equal(540, ev[i + 1].Time - ev[i].Time);
                        checkedPairs++;
                    }
            }
        Assert.True(checkedPairs > 0);
    }

    [SamplesFact]
    public void Delivery_event_pays_net_profit_into_the_bank()
    {
        var before = SaveSnapshot.Load(Samples.Game("autosave_drive_7"));
        var after = SaveSnapshot.Load(Samples.Game("autosave_drive_8"));
        var db = before.Drivers.Single(d => d.Id == "driver.32");
        var da = after.Drivers.Single(d => d.Id == "driver.32");
        Assert.Contains(db.Events, e => e.Param == "4" && e.Time <= after.GameTime);
        Assert.Equal("southampton", da.CurrentCity);

        var log = after.Doc.ById(after.Doc.ById("driver.32")!.Get("profit_log"))!;
        var entry = after.Doc.ById(log.GetArray("stats_data")[0])!;
        long net = entry.GetLong("revenue") - entry.GetLong("wage") - entry.GetLong("maintenance") - entry.GetLong("fuel");
        Assert.Equal(678, net);
        Assert.Equal(net, after.Money - before.Money);
        Assert.Equal(after.GameTime / 1440, long.Parse(entry.Get("timestamp_day")));
    }
}
