using Ocs.Core;
using Ocs.Sii;

namespace Ocs.Tests;

public class ScheduleTests
{
    [Theory]
    [InlineData(57860, 380, 384, 0, new long[] { 58140, 58680, 58771 }, new[] { 1, 2, 4 })]
    [InlineData(57442, 453, 692, 0, new long[] { 57648, 58188, 58651 }, new[] { 1, 2, 4 })]
    [InlineData(56771, 22, 1854, 35, new long[] { 57409, 57949, 58609, 59149, 59680 }, new[] { 1, 2, 1, 2, 4 })]
    public void Model_reproduces_the_games_schedules_within_two_minutes(long start, int used, int km, int ferry, long[] times, int[] parms)
    {
        var s = JobSchedule.Build(start, used, km, ferry);
        Assert.Equal(parms, s.Events.Select(e => e.Param));
        for (int i = 0; i < times.Length; i++)
            Assert.InRange(s.Events[i].Time, times[i] - 2, times[i] + 2);
    }

    [Fact]
    public void State_follows_rest_and_wake_like_the_game()
    {
        var s = JobSchedule.Build(0, 0, 1500, 0);
        Assert.Equal((DriverPhase.Driving, 1452), (s.StateAt(10).Phase, s.StateAt(10).OnDuty));
        Assert.Equal((DriverPhase.Resting, 1452), (s.StateAt(700).Phase, s.StateAt(700).OnDuty));
        Assert.Equal((DriverPhase.Driving, 792), (s.StateAt(1300).Phase, s.StateAt(1300).OnDuty));
        Assert.Equal(132, s.UsedAtEnd);
    }

    [Fact]
    public void Constants_match_the_games_economy_data()
    {
        Assert.Equal(62.0 / 60, JobSchedule.KmPerMinute, 3);
        Assert.Equal(660, JobSchedule.ShiftMinutes);
        Assert.Equal(540, JobSchedule.RestMinutes);
    }
}

public class OfflineSimTests
{
    static readonly GameDefs Defs = GameDefs.FromCargo([
        new("nonalco_beer", 0.604, 0, 0.6), new("transmis", 0.735, 0, 0.9), new("post_packag", 0.733, 0, 0.2),
        new("beverages", 0.604, 0, 0.9), new("prosciutto", 0.638, 0, 0.4), new("acetylene", 0.266, 2, 0),
    ]);

    static (SaveSnapshot, Market, Economics) Load()
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        return (snap, Market.Load(snap.Doc), Economics.Load(snap.Doc, Defs));
    }

    [SamplesFact]
    public void Short_absence_only_shifts_native_jobs()
    {
        var (snap, market, econ) = Load();
        var sim = OfflineSim.Run(snap, market, econ, 30, "t", NextJobPolicy.Offline);
        Assert.All(sim.Drivers.Where(d => d.Driver.Job is { Cargo: not "null" }), d => Assert.Equal(DriverOutcome.NativeInProgress, d.Outcome));
        Assert.Equal(0, sim.EstimatedNet);
        var outp = SyncBuilder.Build(snap, sim);
        Assert.Empty(outp.Editor.AddedUnits);
        // the daily loan payment was due 24 minutes after this save
        Assert.Equal(1, sim.Loans!.Payments);
        Assert.Equal(snap.Money - sim.Loans.Total, outp.MoneyAfter);
    }

    [SamplesFact]
    public void Delivery_offline_hands_out_a_new_job_written_natively()
    {
        var (snap, market, econ) = Load();
        var sim = OfflineSim.Run(snap, market, econ, 4320, "t", NextJobPolicy.Offline);
        var p = sim.Drivers.Single(d => d.Driver.Id == "driver.108");
        Assert.Equal(DriverOutcome.NewJobInProgress, p.Outcome);
        Assert.True(p.Completed[0].Native);
        Assert.Equal(496, p.Completed[1].Schedule.UsedAtStart);
        Assert.Equal(p.Completed[0].Offer.TargetCity, p.Completed[1].Offer.SourceCity);
        for (int i = 1; i < p.Completed.Count; i++)
            Assert.Equal(p.Completed[i - 1].Schedule.End + JobSchedule.SearchMinutes, p.Completed[i].Schedule.Start);

        var outp = SyncBuilder.Build(snap, sim);
        Assert.Equal(snap.Money + sim.MoneyChange, outp.MoneyAfter);
        var after = SaveSnapshot.Load(Samples.Game("autosave"));
        Assert.Equal(snap.Money, after.Money);

        var doc = outp.Document;
        var drv = doc.ById("driver.108")!;
        var job = doc.ById(drv.Get("driver_job"))!;
        var cur = p.Current!;
        Assert.Equal(cur.Offer.Cargo, job.Get("cargo"));
        Assert.Equal(cur.Offer.SourceCompany, job.Get("source_company"));
        Assert.Equal(cur.Offer.TargetCompany, job.Get("target_company"));
        Assert.Equal(cur.Offer.SourceCity, drv.Get("current_city"));
        var st = cur.Schedule.StateAt(sim.VirtualNow);
        Assert.Equal(((int)st.Phase).ToString(), drv.Get("state"));
        Assert.Equal(st.OnDuty.ToString(), drv.Get("on_duty_timer"));

        var resnap = new SaveSnapshotReader(doc).Driver("driver.108");
        Assert.Equal(st.Pending.Select(e => (e.Time - sim.Elapsed, e.Param.ToString())), resnap.Select(e => (e.Time, e.Param)));
        Assert.All(resnap, e => Assert.True(e.Time > snap.GameTime));

        var log = doc.ById(drv.Get("profit_log"))!.GetArray("stats_data");
        Assert.Equal(snap.Doc.ById(snap.Doc.ById("driver.108")!.Get("profit_log"))!.GetArray("stats_data").Length + p.Completed.Count, log.Length);
        Assert.Equal(3 * sim.Drivers.Sum(d => d.Completed.Count), outp.Editor.AddedUnits.Count(id => doc.ById(id)!.TypeName == "profit_log_entry"));
    }

    [SamplesFact]
    public void Same_inputs_give_the_same_offline_company()
    {
        var (snap, market, econ) = Load();
        string Fingerprint(SimResult r) => string.Join(";", r.Drivers.SelectMany(d => d.Completed.Append(d.Current).OfType<OfflineJob>()
            .Select(j => $"{d.Driver.Id}:{j.Offer.Cargo}:{j.Offer.TargetCompany}:{j.Schedule.Start}")));
        var a = OfflineSim.Run(snap, market, econ, 4320, "seed", NextJobPolicy.Offline);
        var b = OfflineSim.Run(snap, market, econ, 4320, "seed", NextJobPolicy.Offline);
        Assert.Equal(Fingerprint(a), Fingerprint(b));
        var c = OfflineSim.Run(snap, market, econ, 6000, "seed", NextJobPolicy.Offline);
        foreach (var d in a.Drivers)
        {
            var later = c.Drivers.Single(x => x.Driver.Id == d.Driver.Id);
            for (int i = 0; i < d.Completed.Count; i++)
                Assert.Equal(d.Completed[i].Schedule.Start, later.Completed[i].Schedule.Start);
        }
    }

    [SamplesFact]
    public void GameOnly_policy_reproduces_the_E4_slot_that_passed_in_game()
    {
        var (snap, market, econ) = Load();
        var sim = OfflineSim.Run(snap, market, econ, 1435, "t", NextJobPolicy.GameOnly);
        var p = sim.Drivers.Single(d => d.Driver.Id == "driver.108");
        Assert.Equal(DriverOutcome.NativeDeliveredByGame, p.Outcome);
        Assert.Equal(new long[] { 58306, 58307, 58308 }, p.NativeShift!.Events.Select(e => e.NewTime));
        Assert.Equal(0, sim.EstimatedNet);
    }

    [SamplesFact]
    public void Adr_cargo_is_refused_to_drivers_without_the_skill()
    {
        var (_, _, econ) = Load();
        Assert.False(econ.MayHaul("driver.108", "acetylene"));
        Assert.True(econ.MayHaul("driver.108", "nonalco_beer"));
    }
}

sealed class SaveSnapshotReader(BsiiDocument doc)
{
    public List<(long Time, string Param)> Driver(string id)
    {
        var q = doc.ById(doc.OfType("economy").Single().Get("event_queue"))!;
        return q.GetArray("data").Select(doc.ById).OfType<SiiUnit>()
            .Where(e => e.Get("unit_link") == id).Select(e => (e.GetLong("time"), e.Get("param"))).ToList();
    }
}

public sealed class LauncherFlowTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "ocs-flow-" + Guid.NewGuid().ToString("N"));
    Store? _store;
    public void Dispose() { _store?.Dispose(); SqliteClear(); Directory.Delete(_root, true); }
    static void SqliteClear() => Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

    (LauncherService svc, ProfileInfo profile, Store store) Setup()
    {
        var docs = Path.Combine(_root, "docs");
        var prof = Path.Combine(docs, "profiles", "4F4353");
        Directory.CreateDirectory(Path.Combine(prof, "save", "autosave"));
        File.Copy(Samples.Game("autosave"), Path.Combine(prof, "save", "autosave", "game.sii"));
        File.Copy(Samples.Info("autosave"), Path.Combine(prof, "save", "autosave", "info.sii"));
        File.WriteAllText(Path.Combine(prof, SafeIo.MarkerFile), "test");
        File.WriteAllText(Path.Combine(docs, "game.log.txt"), "00:00:00.097 : [ufs] Loaded pack set version 1.62.3.3 created at 1794574191");
        File.SetLastWriteTimeUtc(Path.Combine(prof, "save", "autosave", "game.sii"), new DateTime(2026, 11, 18, 0, 0, 0, DateTimeKind.Utc));
        var store = _store = new Store(Path.Combine(_root, "ocs.db"));
        var svc = new LauncherService(store, new LauncherSettings(), docs, () => false, Path.Combine(_root, "backups"),
            GameDefs.FromCargo([new("nonalco_beer", 0.604, 0, 0.6)]));
        return (svc, svc.Profiles().Single(), store);
    }

    [SamplesFact]
    public void Sync_writes_once_then_the_next_period_starts_from_the_synced_save()
    {
        var (svc, profile, store) = Setup();
        var t0 = new DateTime(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc);
        var st = svc.Refresh(profile, t0);
        Assert.Null(st.Blocker);
        Assert.Equal(4320, st.ElapsedMinutes);
        Assert.True(st.CanSync);

        var rep = svc.Sync(st, t0);
        Assert.True(File.Exists(Path.Combine(profile.Dir, "save", LauncherService.SyncSlot, "game.sii")));
        Assert.True(File.Exists(rep.Backup));
        Assert.Equal(rep.MoneyBefore + st.Sim!.MoneyChange, rep.MoneyAfter);
        Assert.Throws<InvalidOperationException>(() => store.MarkApplied(st.Period!.Id, t0, "x", "again"));

        File.SetLastWriteTimeUtc(Path.Combine(profile.Dir, "save", LauncherService.SyncSlot, "game.sii"), t0);
        var st2 = svc.Refresh(profile, t0.AddMinutes(1));
        Assert.Null(st2.Blocker);
        Assert.Equal(LauncherService.SyncSlot, st2.Base!.Slot);
        Assert.NotEqual(st.Period!.Id, st2.Period!.Id);
        Assert.Equal(1, st2.ElapsedMinutes);
        Assert.Contains(st2.Sim!.Drivers, d => d.Outcome == DriverOutcome.NativeInProgress && d.Driver.Id == "driver.108");
    }

    [SamplesFact]
    public void Untested_game_version_needs_a_confirmation()
    {
        var (svc, profile, store) = Setup();
        File.WriteAllText(Path.Combine(_root, "docs", "game.log.txt"), "00:00:00.097 : [ufs] Loaded pack set version 1.70.1.0 created at 1");
        var t0 = new DateTime(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc);
        var st = svc.Refresh(profile, t0);
        Assert.True(st.CanSync);
        Assert.False(st.Compat!.Tested);
        Assert.Contains(st.Warnings, w => w.Contains("1.70.1.0"));
        Assert.Throws<InvalidOperationException>(() => svc.Sync(st, t0));
        store.SetMeta(LauncherService.CompatKey(st.Compat), "yes");
        svc.Sync(st, t0);
    }

    [SamplesFact]
    public void Restore_puts_files_back_and_keeps_the_current_state()
    {
        var (svc, profile, store) = Setup();
        var game = Path.Combine(profile.Dir, "save", "autosave", "game.sii");
        var original = File.ReadAllBytes(game);
        svc.Connect(profile);
        var full = svc.Backups(profile).Single();
        Assert.True(full.Full);
        Assert.Contains("autosave", full.Slots);

        File.WriteAllText(game, "broken");
        var before = svc.Restore(profile, full.Path);
        Assert.Equal(original, File.ReadAllBytes(game));
        Assert.True(File.Exists(before));
        Assert.Equal(2, svc.Backups(profile).Count);

        var foreign = Path.Combine(_root, "foreign.zip");
        File.Copy(full.Path, foreign);
        Assert.Throws<InvalidOperationException>(() => svc.Restore(profile, foreign));
    }

    [SamplesFact]
    public void Clock_going_back_blocks_sync()
    {
        var (svc, profile, store) = Setup();
        svc.Refresh(profile, new DateTime(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc));
        var st = svc.Refresh(profile, new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc));
        Assert.NotNull(st.Blocker);
        Assert.False(st.CanSync);
    }

    [SamplesFact]
    public void Offline_time_is_capped()
    {
        var (svc, profile, store) = Setup();
        var st = svc.Refresh(profile, new DateTime(2027, 1, 30, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(14 * 1440, st.ElapsedMinutes);
        Assert.Contains(st.Warnings, w => w.Contains("14"));
    }
}
