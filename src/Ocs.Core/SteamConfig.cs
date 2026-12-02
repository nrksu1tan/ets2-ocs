using System.Text;
using Microsoft.Win32;

namespace Ocs.Core;

public enum LaunchOptionState
{
    // the launch options of ETS2 start this OCS
    Set,
    // they start OCS from another place: the exe was moved or a copy elsewhere is used
    OtherPath,
    // Steam's settings were found and OCS is not in them
    Missing,
    // Steam's settings could not be found or read
    Unknown,
}

// Reads what Steam has as ETS2's launch options (userdata\<id>\config\localconfig.vdf). Steam writes that file
// itself, sometimes only when it closes, so a line pasted a minute ago may not be in it yet. Read only.
public static class SteamConfig
{
    public const string Ets2AppId = "227300";

    public static string? SteamDir() =>
        (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string)?.Replace('/', '\\');

    // every Steam user's localconfig.vdf, newest first
    public static IReadOnlyList<FileInfo> LocalConfigs(string? steamDir = null)
    {
        steamDir ??= SteamDir();
        var users = steamDir == null ? null : Path.Combine(steamDir, "userdata");
        if (users == null || !Directory.Exists(users)) return [];
        try
        {
            return Directory.GetDirectories(users).Select(d => new FileInfo(Path.Combine(d, "config", "localconfig.vdf")))
                .Where(f => f.Exists).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    // exe: the OCS.exe the options should start. changedUtc: when Steam last wrote the settings it was judged by.
    public static (LaunchOptionState State, DateTime? ChangedUtc) Check(string exe, string? steamDir = null)
    {
        var state = LaunchOptionState.Unknown;
        DateTime? changed = null;
        foreach (var f in LocalConfigs(steamDir))
        {
            string text;
            try { text = File.ReadAllText(f.FullName, Encoding.UTF8); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            var s = Judge(LaunchOptions(text), exe);
            // any Steam user who has it set is enough; otherwise the newest settings tell
            if (s == LaunchOptionState.Set) return (s, f.LastWriteTimeUtc);
            if (state == LaunchOptionState.Unknown || (state == LaunchOptionState.Missing && s == LaunchOptionState.OtherPath))
            {
                state = s;
                changed = f.LastWriteTimeUtc;
            }
        }
        return (state, changed);
    }

    public static LaunchOptionState Judge(string? options, string exe)
    {
        if (options == null || !options.Contains("--sync", StringComparison.OrdinalIgnoreCase)) return LaunchOptionState.Missing;
        static string Norm(string p) => p.Replace('/', '\\').Trim('"', ' ').ToLowerInvariant();
        return Norm(options).Contains(Norm(exe)) ? LaunchOptionState.Set : LaunchOptionState.OtherPath;
    }

    // ETS2's "LaunchOptions" in a localconfig.vdf; "" when it has none
    public static string? LaunchOptions(string vdf, string appId = Ets2AppId)
    {
        var path = new List<string>();
        string? key = null;
        foreach (var (token, quoted) in Tokens(vdf))
        {
            if (!quoted && token == "{")
            {
                path.Add(key ?? "");
                key = null;
            }
            else if (!quoted && token == "}")
            {
                if (path.Count > 0) path.RemoveAt(path.Count - 1);
                key = null;
            }
            else if (key == null) key = token;
            else
            {
                if (key.Equals("LaunchOptions", StringComparison.OrdinalIgnoreCase) && path.Count >= 2
                    && path[^1] == appId && path[^2].Equals("apps", StringComparison.OrdinalIgnoreCase))
                    return token;
                key = null;
            }
        }
        return "";
    }

    // quoted strings (with \" \\ \n escapes) and braces; // comments are skipped
    static IEnumerable<(string Token, bool Quoted)> Tokens(string s)
    {
        int i = 0;
        var sb = new StringBuilder();
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (c is '{' or '}') { yield return (c.ToString(), false); i++; continue; }
            sb.Clear();
            if (c == '"')
            {
                i++;
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        char n = s[i + 1];
                        sb.Append(n switch { 'n' => '\n', 't' => '\t', _ => n });
                        i += 2;
                    }
                    else sb.Append(s[i++]);
                }
                i++;
                yield return (sb.ToString(), true);
            }
            else
            {
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('{' or '}' or '"')) sb.Append(s[i++]);
                yield return (sb.ToString(), true);
            }
        }
    }
}
