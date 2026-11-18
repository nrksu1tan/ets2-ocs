using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Ocs.Sii;

namespace Ocs.Core;

public sealed record SlotSummary(string Slot, string Dir, DateTime WrittenUtc, string Name, long GameTime, long Money);

// "OCS <name>" is a local copy of a profile that the launcher works with; the original stays the player's own.
// Progress moves between the two as whole save slots: the other profile's saves are never edited.
public static class ProfileSync
{
    public const string BackSlot = "9901";   // written into the original
    public const string TakenSlot = "9902";  // written into the OCS copy
    public const string Prefix = "OCS ";

    // Steam Cloud profiles keep their saves in Steam's userdata, not in Documents
    public static string? SteamCloudSaves(string profileFolder)
    {
        var roots = new List<string>();
        if (Environment.GetEnvironmentVariable("OCS_STEAM_USERDATA") is { Length: > 0 } custom)
        {
            if (Directory.Exists(custom)) roots.AddRange(Directory.GetDirectories(custom));
        }
        else if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steam)
        {
            var userdata = Path.Combine(steam.Replace('/', '\\'), "userdata");
            if (Directory.Exists(userdata)) roots.AddRange(Directory.GetDirectories(userdata));
        }
        return roots.Select(u => Path.Combine(u, "227300", "remote", "profiles", profileFolder))
            .Where(d => File.Exists(Path.Combine(d, "profile.sii")))
            .OrderByDescending(Directory.GetLastWriteTimeUtc).FirstOrDefault();
    }

    public static string? SourceOf(string copyDir)
    {
        foreach (var marker in new[] { SafeIo.MarkerFile, ".ocs-test-profile" })
        {
            var f = Path.Combine(copyDir, marker);
            if (!File.Exists(f)) continue;
            var m = Regex.Match(File.ReadAllText(f), @"(?m)^source=(.+)$");
            if (m.Success) return m.Groups[1].Value.Trim();
        }
        return null;
    }

    static bool IsExperiment(string slot) => slot.Length == 4 && slot.StartsWith("90", StringComparison.Ordinal);

    public static SlotSummary? Newest(string profileRoot)
    {
        var save = Path.Combine(profileRoot, "save");
        if (!Directory.Exists(save)) return null;
        var best = Directory.GetDirectories(save)
            .Where(d => !IsExperiment(Path.GetFileName(d)) && !d.EndsWith(".ocs_tmp", StringComparison.Ordinal))
            .Where(d => File.Exists(Path.Combine(d, "game.sii")) && File.Exists(Path.Combine(d, "info.sii")))
            .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, "game.sii")))
            .FirstOrDefault();
        return best == null ? null : Describe(best);
    }

    public static SlotSummary Describe(string slotDir)
    {
        string name = "", text = "";
        long time = 0, money = 0;
        try { text = Encoding.UTF8.GetString(ScsCrypto.Unwrap(File.ReadAllBytes(Path.Combine(slotDir, "info.sii")))); }
        catch (Exception e) when (e is IOException or InvalidDataException) { }
        if (Regex.Match(text, @"(?m)^ name: ("".*"")") is { Success: true } n) name = SiiTextReader.Unquote(n.Groups[1].Value);
        if (Regex.Match(text, @"(?m)^ time: (\d+)") is { Success: true } t) time = long.Parse(t.Groups[1].Value, CultureInfo.InvariantCulture);
        if (Regex.Match(text, @"(?m)^ info_money_account: (-?\d+)") is { Success: true } m) money = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        return new SlotSummary(Path.GetFileName(slotDir), slotDir, File.GetLastWriteTimeUtc(Path.Combine(slotDir, "game.sii")), name, time, money);
    }
}
