using Ocs.Sii;

namespace Ocs.Tests;

public class TransferTests
{
    static (SaveSnapshot snap, DriverSnapshot d) InJobDriver()
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        var d = snap.Drivers.Where(x => x.Job is { Cargo: not "null" } && x.Events.Count >= 3)
            .OrderByDescending(x => x.Events.Max(e => e.Time)).First();
        return (snap, d);
    }

    static (BsiiDocument after, List<SemanticDiff.Change> changes) ApplyShift(SaveSnapshot snap, ShiftPlan plan)
    {
        var ed = new PayloadEditor(snap.Doc);
        DriverTransfer.Apply(ed, snap, plan);
        var after = BsiiDocument.Parse(ed.Apply());
        return (after, SemanticDiff.Compare(snap.Doc, after));
    }

    static void AssertQueueSorted(BsiiDocument doc)
    {
        var q = doc.ById(doc.OfType("economy").Single().Get("event_queue"))!;
        var times = q.GetArray("data").Select(id => doc.ById(id)!.GetLong("time")).ToList();
        Assert.Equal(times.OrderBy(t => t), times);
    }

    [SamplesFact]
    public void Shift_without_crossing_moves_every_event_by_exactly_n_minutes()
    {
        var (snap, d) = InJobDriver();
        long first = d.Events.Min(e => e.Time) - snap.GameTime;
        long n = first / 2;
        var plan = DriverTransfer.Plan(snap, d.Id, n, OverdueMode.Clamp);
        Assert.All(plan.Events, e => { Assert.False(e.Overdue); Assert.Equal(e.OldTime - n, e.NewTime); });
        Assert.Equal(0, plan.LeftoverMinutes);

        var (after, changes) = ApplyShift(snap, plan);
        AssertQueueSorted(after);
        var s2 = SaveSnapshot.Load(Samples.Game("autosave"));
        Assert.All(changes, c => Assert.True(
            (c.Field == "time" && plan.Events.Any(e => e.EventId == c.UnitId)) ||
            c.Field == "start_time" || c.Field == "data", $"unexpected change {c.UnitId}.{c.Field}"));
        Assert.Contains(changes, c => c.Field == "start_time" && c.After == (d.Job!.StartTime - n).ToString());
        var driverAfter = after.ById(d.Id)!;
        Assert.Equal(d.State, driverAfter.Get("state"));
        Assert.Equal(d.OnDutyTimer.ToString(), driverAfter.Get("on_duty_timer"));
    }

    [SamplesFact]
    public void Overdue_events_are_clamped_in_original_order_and_queue_stays_sorted()
    {
        var (snap, d) = InJobDriver();
        var ev = d.Events.OrderBy(e => e.Time).ToList();
        long n = (ev[1].Time - snap.GameTime + ev[^1].Time - snap.GameTime) / 2;
        var plan = DriverTransfer.Plan(snap, d.Id, n, OverdueMode.Clamp);
        var overdue = plan.Events.Where(e => e.Overdue).ToList();
        Assert.Equal(2, overdue.Count);
        Assert.Equal([snap.GameTime + 1, snap.GameTime + 2], overdue.Select(e => e.NewTime));
        Assert.Equal(["1", "2"], overdue.Select(e => e.Param));
        var (after, _) = ApplyShift(snap, plan);
        AssertQueueSorted(after);
    }

    [SamplesFact]
    public void Shift_past_delivery_reports_leftover_time()
    {
        var (snap, d) = InJobDriver();
        long toEnd = d.Events.Max(e => e.Time) - snap.GameTime;
        var plan = DriverTransfer.Plan(snap, d.Id, toEnd + 90, OverdueMode.Past);
        Assert.Equal(90, plan.LeftoverMinutes);
        Assert.All(plan.Events, e => Assert.True(e.Overdue && e.NewTime <= snap.GameTime));
        var (after, _) = ApplyShift(snap, plan);
        AssertQueueSorted(after);
    }

    [SamplesFact]
    public void Idle_driver_cannot_be_shifted()
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        var idle = snap.Drivers.First(x => x.State == "1");
        Assert.Throws<InvalidOperationException>(() => DriverTransfer.Plan(snap, idle.Id, 60, OverdueMode.Clamp));
    }

    [SamplesFact]
    public void Money_edit_changes_exactly_one_value()
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        var bank = snap.Doc.ById(snap.Doc.OfType("economy").Single().Get("bank"))!;
        var ed = new PayloadEditor(snap.Doc);
        ed.SetInteger(bank, "money_account", snap.Money + 100_000);
        var changes = SemanticDiff.Compare(snap.Doc, BsiiDocument.Parse(ed.Apply()));
        var c = Assert.Single(changes);
        Assert.Equal(("money_account", (snap.Money + 100_000).ToString()), (c.Field, c.After));
    }
}
