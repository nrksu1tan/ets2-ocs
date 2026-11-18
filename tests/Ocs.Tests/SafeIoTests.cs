using System.Text;
using Ocs.Sii;

namespace Ocs.Tests;

public sealed class SafeIoTests : IDisposable
{
    readonly string _docs = Path.Combine(Path.GetTempPath(), "ocs-tests-" + Guid.NewGuid().ToString("N"));

    public SafeIoTests() => Directory.CreateDirectory(Path.Combine(_docs, "profiles"));
    public void Dispose() => Directory.Delete(_docs, true);

    string MarkedProfile()
    {
        var p = Path.Combine(_docs, "profiles", "4F4353");
        Directory.CreateDirectory(Path.Combine(p, "save"));
        File.WriteAllText(Path.Combine(p, SafeIo.MarkerFile), "test");
        return p;
    }

    [Fact]
    public void Rejects_unmarked_profile()
    {
        var p = Path.Combine(_docs, "profiles", "547275636B6572");
        Directory.CreateDirectory(p);
        Assert.Throws<InvalidOperationException>(() => SafeIo.AssertWritable(Path.Combine(p, "save", "x"), _docs, checkProcess: false));
    }

    [Fact]
    public void Rejects_steam_cloud_and_outside_paths()
    {
        MarkedProfile();
        Assert.Throws<InvalidOperationException>(() => SafeIo.AssertWritable(Path.Combine(_docs, "steam_profiles", "4F4353", "save"), _docs, false));
        Assert.Throws<InvalidOperationException>(() => SafeIo.AssertWritable(@"E:\Steam\userdata\1\227300\remote\profiles\4F4353\save", _docs, false));
        Assert.Throws<InvalidOperationException>(() => SafeIo.AssertWritable(Path.Combine(_docs, "config.cfg"), _docs, false));
        Assert.Throws<InvalidOperationException>(() => SafeIo.AssertWritable(Path.Combine(_docs, "profiles", "..", "x"), _docs, false));
    }

    [Fact]
    public void Accepts_marked_local_profile()
    {
        var p = MarkedProfile();
        Assert.Equal(Path.GetFullPath(p), Path.GetFullPath(SafeIo.AssertWritable(Path.Combine(p, "save", "9000"), _docs, false)));
    }

    [SamplesFact]
    public void WriteSlot_writes_verified_files_and_never_overwrites_foreign_slots()
    {
        var p = MarkedProfile();
        var doc = BsiiDocument.Load(Samples.Game("autosave"));
        foreach (var fmt in new[] { SaveFormat.Bsii, SaveFormat.ScsC, SaveFormat.Text })
        {
            var slot = SafeIo.WriteSlot(p, "900" + (int)fmt, "OCS test " + fmt, doc, fmt, Samples.Info("autosave"), _docs, checkProcess: false);
            Assert.True(File.Exists(Path.Combine(slot, "game.sii")));
            var info = File.ReadAllText(Path.Combine(slot, "info.sii"), Encoding.UTF8);
            Assert.Contains($" name: \"OCS test {fmt}\"", info);
            Assert.StartsWith("SiiNunit", info);
        }
        SafeIo.WriteSlot(p, "9000", "again", doc, SaveFormat.Bsii, Samples.Info("autosave"), _docs, false);
        Directory.CreateDirectory(Path.Combine(p, "save", "1"));
        Assert.Throws<InvalidOperationException>(() =>
            SafeIo.WriteSlot(p, "1", "x", doc, SaveFormat.Bsii, Samples.Info("autosave"), _docs, false));
        Assert.False(Directory.EnumerateDirectories(Path.Combine(p, "save"), "*.ocs_tmp").Any());
    }

    [SamplesFact]
    public void CreateTestProfile_reads_source_only_and_renames()
    {
        var src = Path.Combine(_docs, "cloud", "547275636B6572");
        Directory.CreateDirectory(Path.Combine(src, "save", "autosave"));
        File.Copy(Path.Combine(Samples.Root, "profile.sii"), Path.Combine(src, "profile.sii"));
        File.Copy(Samples.Game("autosave"), Path.Combine(src, "save", "autosave", "game.sii"));
        File.Copy(Samples.Info("autosave"), Path.Combine(src, "save", "autosave", "info.sii"));
        var before = Directory.GetFiles(src, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);

        var dest = SafeIo.CreateTestProfile(src, null, "OCS Test", _docs, checkProcess: false);

        Assert.Equal("4F43532054657374", Path.GetFileName(dest));
        Assert.Contains(" profile_name: \"OCS Test\"", File.ReadAllText(Path.Combine(dest, "profile.sii")));
        Assert.True(File.Exists(Path.Combine(dest, SafeIo.MarkerFile)));
        foreach (var (f, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(f));
        Assert.Throws<InvalidOperationException>(() => SafeIo.CreateTestProfile(src, null, "OCS Test", _docs, checkProcess: false));
    }
}
