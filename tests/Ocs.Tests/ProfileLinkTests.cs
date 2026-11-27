using Ocs.Core;
using Ocs.Sii;

namespace Ocs.Tests;

// "OCS <name>" copies and moving progress between a copy and its original.
public sealed class ProfileLinkTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "ocs-link-" + Guid.NewGuid().ToString("N"));
    string Docs => Path.Combine(_root, "docs");
    Store? _store;

    public void Dispose()
    {
        _store?.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Environment.SetEnvironmentVariable("OCS_STEAM_USERDATA", null);
        Directory.Delete(_root, true);
    }

    static readonly string Trucker = SafeIo.ProfileFolderName("Trucker");

    static void MakeProfile(string dir, DateTime savedUtc)
    {
        Directory.CreateDirectory(Path.Combine(dir, "save", "autosave"));
        File.Copy(Path.Combine(Samples.Root, "profile.sii"), Path.Combine(dir, "profile.sii"));
        File.Copy(Samples.Game("autosave"), Path.Combine(dir, "save", "autosave", "game.sii"));
        File.Copy(Samples.Info("autosave"), Path.Combine(dir, "save", "autosave", "info.sii"));
        File.SetLastWriteTimeUtc(Path.Combine(dir, "save", "autosave", "game.sii"), savedUtc);
    }

    LauncherService Service()
    {
        _store = new Store(Path.Combine(_root, "ocs.db"));
        return new LauncherService(_store, new LauncherSettings(), Docs, () => false, Path.Combine(_root, "backups"),
            GameDefs.FromCargo([new("nonalco_beer", 0.604, 0, 0.6)]));
    }

    static Dictionary<string, byte[]> Snapshot(string dir) =>
        Directory.GetFiles(dir, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);

    [SamplesFact]
    public void Copy_leaves_the_original_alone_and_progress_goes_both_ways()
    {
        var orig = Path.Combine(Docs, "profiles", Trucker);
        MakeProfile(orig, new DateTime(2026, 11, 18, 0, 0, 0, DateTimeKind.Utc));
        var svc = Service();
        var original = svc.Profiles().Single();
        var before = Snapshot(orig);

        var copy = svc.CreateCopy(original);
        Assert.Equal("OCS Trucker", copy.Name);
        Assert.True(copy.Connected);
        Assert.Equal(original.Dir, svc.OriginalOf(copy)!.Dir);
        Assert.Equal(copy.Dir, svc.CopyOf(original)!.Dir);
        Assert.Equal(copy.Dir, svc.CreateCopy(original).Dir);
        foreach (var (f, b) in before) Assert.Equal(b, File.ReadAllBytes(f));

        // back to the original: one extra slot, a full backup first, nothing else changed
        var backup = svc.HandBack(copy);
        Assert.Contains("before-handback", backup);
        Assert.True(File.Exists(backup));
        var back = Path.Combine(orig, "save", ProfileSync.BackSlot);
        Assert.Equal(File.ReadAllBytes(Path.Combine(copy.Dir, "save", "autosave", "game.sii")), File.ReadAllBytes(Path.Combine(back, "game.sii")));
        Assert.Contains("From OCS", File.ReadAllText(Path.Combine(back, "info.sii")));
        foreach (var (f, b) in before) Assert.Equal(b, File.ReadAllBytes(f));
        Assert.Equal(ProfileSync.BackSlot, ProfileSync.Newest(orig)!.Slot);
        svc.HandBack(copy);

        // the player went on in the original; the copy takes that save, keeping its time
        // newer than the hand-back above, which is dated now
        var played = new DateTime(DateTime.UtcNow.AddHours(1).Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        Directory.CreateDirectory(Path.Combine(orig, "save", "autosave_job"));
        foreach (var f in new[] { "game.sii", "info.sii" })
            File.Copy(Path.Combine(orig, "save", "autosave", f), Path.Combine(orig, "save", "autosave_job", f));
        File.SetLastWriteTimeUtc(Path.Combine(orig, "save", "autosave_job", "game.sii"), played);
        svc.TakeFromOriginal(copy);
        var taken = svc.NewestSave(copy.Dir)!;
        Assert.Equal(ProfileSync.TakenSlot, taken.Slot);
        Assert.Equal(played, taken.WrittenUtc);
    }

    [SamplesFact]
    public void A_slot_the_game_made_is_never_overwritten()
    {
        var orig = Path.Combine(Docs, "profiles", Trucker);
        MakeProfile(orig, DateTime.UtcNow.AddHours(-1));
        var svc = Service();
        var copy = svc.CreateCopy(svc.Profiles().Single());
        Directory.CreateDirectory(Path.Combine(orig, "save", ProfileSync.BackSlot));
        File.WriteAllText(Path.Combine(orig, "save", ProfileSync.BackSlot, "game.sii"), "the player's own");
        Assert.Throws<InvalidOperationException>(() => svc.HandBack(copy));
        Assert.Equal("the player's own", File.ReadAllText(Path.Combine(orig, "save", ProfileSync.BackSlot, "game.sii")));
    }

    [SamplesFact]
    public void A_steam_cloud_original_is_read_but_never_written()
    {
        var userdata = Path.Combine(_root, "userdata");
        var remote = Path.Combine(userdata, "1", "227300", "remote", "profiles", Trucker);
        MakeProfile(remote, DateTime.UtcNow.AddHours(-1));
        Directory.CreateDirectory(Path.Combine(Docs, "steam_profiles", Trucker));
        Environment.SetEnvironmentVariable("OCS_STEAM_USERDATA", userdata);
        var svc = Service();
        var original = svc.Profiles().Single(p => p.Cloud);
        var before = Snapshot(remote);

        var copy = svc.CreateCopy(original);
        Assert.True(File.Exists(Path.Combine(copy.Dir, "save", "autosave", "game.sii")));
        Assert.Equal(original.Dir, svc.OriginalOf(copy)!.Dir);
        var ex = Assert.Throws<InvalidOperationException>(() => svc.HandBack(copy));
        Assert.Contains("Steam Cloud", ex.Message);
        svc.TakeFromOriginal(copy);
        foreach (var (f, b) in before) Assert.Equal(b, File.ReadAllBytes(f));
        Assert.Equal(before.Count, Directory.GetFiles(remote, "*", SearchOption.AllDirectories).Length);
    }
}
