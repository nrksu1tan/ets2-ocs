using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Ocs.Sii;

public static class SafeIo
{
    public const string MarkerFile = ".ocs-profile";
    const string LegacyMarkerFile = ".ocs-test-profile";

    public static bool IsConnected(string profileDir) =>
        File.Exists(Path.Combine(profileDir, MarkerFile)) || File.Exists(Path.Combine(profileDir, LegacyMarkerFile));
    public const string SlotMarkerFile = ".ocs-slot";

    public static string GameDocsDir()
    {
        if (Environment.GetEnvironmentVariable("OCS_GAME_DOCS") is { Length: > 0 } custom) return custom;
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Path.Combine(docs, "Euro Truck Simulator 2");
    }

    public static bool GameRunning() => Process.GetProcessesByName("eurotrucks2").Length > 0;

    public static string AssertWritable(string target, string? gameDocsDir = null, bool checkProcess = true)
    {
        if (checkProcess && GameRunning())
            throw new InvalidOperationException("ETS2 (eurotrucks2.exe) is running; refusing to touch profile files");
        var full = Path.GetFullPath(target);
        var localProfiles = Path.GetFullPath(Path.Combine(gameDocsDir ?? GameDocsDir(), "profiles")) + Path.DirectorySeparatorChar;
        if (full.Contains(@"\userdata\", StringComparison.OrdinalIgnoreCase) || full.Contains(@"\steam_profiles\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"refusing to write into a Steam Cloud location: {full}");
        if (!full.StartsWith(localProfiles, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"refusing to write outside local profiles dir: {full}");
        var rel = full[localProfiles.Length..];
        var profileDir = Path.Combine(localProfiles, rel.Split(Path.DirectorySeparatorChar)[0]);
        if (!IsConnected(profileDir))
            throw new InvalidOperationException($"profile {profileDir} is not connected to OCS");
        return profileDir;
    }

    // Copies a whole save slot into a local profile — the original one too, which is why the profile need not be
    // connected: only into the named slot, an existing slot there must have been written by OCS, every file is
    // compared after copying, nothing else in the profile is touched.
    public static string CopySlot(string sourceSlotDir, string destProfileDir, string slotName, string displayName,
        DateTime fileTimeUtc, bool setGameFileTime, string? gameDocsDir = null, bool checkProcess = true)
    {
        if (checkProcess && GameRunning()) throw new InvalidOperationException("ETS2 (eurotrucks2.exe) is running; refusing to touch profile files");
        var slot = Path.GetFullPath(Path.Combine(destProfileDir, "save", slotName));
        var localProfiles = Path.GetFullPath(Path.Combine(gameDocsDir ?? GameDocsDir(), "profiles")) + Path.DirectorySeparatorChar;
        if (slot.Contains(@"\userdata\", StringComparison.OrdinalIgnoreCase) || slot.Contains(@"\steam_profiles\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"refusing to write into a Steam Cloud location: {slot}");
        if (!slot.StartsWith(localProfiles, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"refusing to write outside local profiles dir: {slot}");
        if (!File.Exists(Path.Combine(destProfileDir, "profile.sii")))
            throw new InvalidOperationException($"{destProfileDir} is not an ETS2 profile");
        if (Directory.Exists(slot) && !File.Exists(Path.Combine(slot, SlotMarkerFile)))
            throw new InvalidOperationException($"{slot} exists and was not created by this tool");
        if (!File.Exists(Path.Combine(sourceSlotDir, "game.sii")) || !File.Exists(Path.Combine(sourceSlotDir, "info.sii")))
            throw new InvalidOperationException($"{sourceSlotDir} is not a save");

        var tmp = slot + ".ocs_tmp";
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        foreach (var f in Directory.GetFiles(sourceSlotDir))
        {
            var name = Path.GetFileName(f);
            if (name is SlotMarkerFile or "info.sii") continue;
            var to = Path.Combine(tmp, name);
            File.Copy(f, to);
            if (!File.ReadAllBytes(f).AsSpan().SequenceEqual(File.ReadAllBytes(to))) throw new IOException($"copy of {name} differs");
        }
        BsiiDocument.Load(Path.Combine(tmp, "game.sii"));

        var info = Encoding.UTF8.GetString(ScsCrypto.Unwrap(File.ReadAllBytes(Path.Combine(sourceSlotDir, "info.sii"))));
        info = Regex.Replace(info, @"(?m)^ name: .*$", " name: " + SiiWriters.QuoteString(displayName));
        info = Regex.Replace(info, @"(?m)^ file_time: \d+", " file_time: " + new DateTimeOffset(fileTimeUtc).ToUnixTimeSeconds());
        File.WriteAllText(Path.Combine(tmp, "info.sii"), info, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(tmp, SlotMarkerFile), $"created={DateTime.UtcNow:O}\nsource={Path.GetFullPath(sourceSlotDir)}\n");
        File.SetLastWriteTimeUtc(Path.Combine(tmp, "info.sii"), fileTimeUtc);
        if (setGameFileTime) File.SetLastWriteTimeUtc(Path.Combine(tmp, "game.sii"), fileTimeUtc);

        if (Directory.Exists(slot)) Directory.Delete(slot, true);
        Directory.Move(tmp, slot);
        return slot;
    }

    public static string ProfileFolderName(string profileName) =>
        Convert.ToHexString(Encoding.UTF8.GetBytes(profileName));

    public static string CreateTestProfile(string sourceRemoteDir, string? sourceLocalDir, string newName, string? gameDocsDir = null, bool checkProcess = true)
    {
        if (checkProcess && GameRunning()) throw new InvalidOperationException("close ETS2 first");
        var docs = gameDocsDir ?? GameDocsDir();
        var dest = Path.Combine(docs, "profiles", ProfileFolderName(newName));
        if (Directory.Exists(dest)) throw new InvalidOperationException($"{dest} already exists");
        var srcFull = Path.GetFullPath(sourceRemoteDir);
        if (Path.GetFullPath(dest).StartsWith(srcFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("destination inside source");

        var tmp = dest + ".ocs_tmp";
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        CopyDir(srcFull, tmp);
        if (sourceLocalDir != null && Directory.Exists(sourceLocalDir))
            foreach (var f in Directory.GetFiles(sourceLocalDir))
            {
                var to = Path.Combine(tmp, Path.GetFileName(f));
                if (!File.Exists(to)) File.Copy(f, to);
            }

        var profileSii = Path.Combine(tmp, "profile.sii");
        var text = Encoding.UTF8.GetString(ScsCrypto.Unwrap(File.ReadAllBytes(profileSii)));
        var renamed = Regex.Replace(text, @"(?m)^ profile_name: .*$", " profile_name: " + SiiWriters.QuoteString(newName));
        if (renamed == text) throw new InvalidDataException("profile_name not found in profile.sii");
        File.WriteAllText(profileSii, renamed, new UTF8Encoding(false));
        File.Delete(Path.Combine(tmp, "profile.bak.sii"));
        File.WriteAllText(Path.Combine(tmp, MarkerFile),
            $"created={DateTime.UtcNow:O}\nsource={srcFull}\nname={newName}\n");
        Directory.Move(tmp, dest);
        return dest;
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    public static string WriteSlot(string profileDir, string slotFolder, string displayName,
        BsiiDocument game, SaveFormat format, string sourceInfoSii, string? gameDocsDir = null, bool checkProcess = true)
    {
        var slot = Path.Combine(profileDir, "save", slotFolder);
        AssertWritable(slot, gameDocsDir, checkProcess);
        if (Directory.Exists(slot) && !File.Exists(Path.Combine(slot, SlotMarkerFile)))
            throw new InvalidOperationException($"{slot} exists and was not created by this tool");

        var tmp = slot + ".ocs_tmp";
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);

        var gameBytes = SiiWriters.Encode(game, format);
        File.WriteAllBytes(Path.Combine(tmp, "game.sii"), gameBytes);
        VerifyWritten(Path.Combine(tmp, "game.sii"), game, format);
        // keep the binary copy so a text slot can be used as a base again
        if (format == SaveFormat.Text) File.WriteAllBytes(Path.Combine(tmp, BsiiDocument.PayloadSidecar), game.Payload);

        var info = Encoding.UTF8.GetString(ScsCrypto.Unwrap(File.ReadAllBytes(sourceInfoSii)));
        info = Regex.Replace(info, @"(?m)^ name: .*$", " name: " + SiiWriters.QuoteString(displayName));
        var money = game.ById(game.OfType("economy").Single().Get("bank"))!.Get("money_account");
        info = Regex.Replace(info, @"(?m)^ info_money_account: .*$", " info_money_account: " + money);
        File.WriteAllText(Path.Combine(tmp, "info.sii"), info, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(tmp, SlotMarkerFile), $"created={DateTime.UtcNow:O}\nformat={format}\n");

        if (Directory.Exists(slot)) Directory.Delete(slot, true);
        Directory.Move(tmp, slot);
        return slot;
    }

    public static void VerifyWritten(string path, BsiiDocument expected, SaveFormat format)
    {
        var bytes = ScsCrypto.Unwrap(File.ReadAllBytes(path));
        if (format == SaveFormat.Text)
        {
            SiiTextReader.AssertEquivalent(Encoding.UTF8.GetString(bytes), expected);
            return;
        }
        if (!bytes.AsSpan().SequenceEqual(expected.Payload))
            throw new InvalidDataException("written payload differs from the intended payload");
        var changes = SemanticDiff.Compare(expected, BsiiDocument.Parse(bytes));
        if (changes.Count != 0) throw new InvalidDataException("re-parse differs from intended document");
    }
}
