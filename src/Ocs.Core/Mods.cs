using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Ocs.Sii;

namespace Ocs.Core;

public enum ModFit { Fits, Outdated, Unknown, Missing }

// Order is the place in the game's mod manager list, top first (-1: not active)
public sealed record ModInfo(int Order, string Package, string Name, bool Workshop, string? Path, IReadOnlyList<string> Compatible)
{
    public bool Active => Order >= 0;

    public ModFit FitFor(string? gameVersion) =>
        Path == null ? ModFit.Missing
        : Compatible.Count == 0 || gameVersion == null ? ModFit.Unknown
        : Compatible.Any(v => Mods.Matches(v, gameVersion)) ? ModFit.Fits
        : ModFit.Outdated;
}

// Reads which mods a profile has active (profile.sii) and which versions of the game each one is made for.
// Read only: nothing here writes to the game's or Steam's files.
public static class Mods
{
    const string WorkshopPrefix = "mod_workshop_package.";

    public static IReadOnlyList<ModInfo> Read(string profileDir, string gameDocsDir, IEnumerable<string>? steamLibraries = null)
    {
        var workshop = (steamLibraries ?? GameDefs.SteamLibraries())
            .Select(l => System.IO.Path.Combine(l, "steamapps", "workshop", "content", "227300")).Where(Directory.Exists).ToList();
        var modDir = System.IO.Path.Combine(gameDocsDir, "mod");
        var list = new List<ModInfo>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int order = 0;
        foreach (var (package, name) in ActiveMods(profileDir))
        {
            if (package.StartsWith(WorkshopPrefix, StringComparison.Ordinal))
            {
                var hex = package[WorkshopPrefix.Length..];
                string? dir = null;
                if (ulong.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var id))
                    dir = workshop.Select(w => System.IO.Path.Combine(w, id.ToString())).FirstOrDefault(Directory.Exists);
                list.Add(new ModInfo(order++, package, name, true, dir, dir == null ? [] : WorkshopVersions(dir)));
            }
            else
            {
                var file = LocalFile(modDir, package);
                if (file != null) used.Add(file);
                list.Add(new ModInfo(order++, package, name, false, file, file == null ? [] : LocalVersions(file)));
            }
        }

        if (Directory.Exists(modDir))
            foreach (var f in Directory.GetFiles(modDir).Where(f => f.EndsWith(".scs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
                if (!used.Contains(f))
                    list.Add(new ModInfo(-1, System.IO.Path.GetFileNameWithoutExtension(f), System.IO.Path.GetFileNameWithoutExtension(f), false, f, LocalVersions(f)));
        return list;
    }

    public static IReadOnlyList<(string Package, string Name)> ActiveMods(string profileDir)
    {
        var file = System.IO.Path.Combine(profileDir, "profile.sii");
        if (!File.Exists(file)) return [];
        string text;
        try { text = Encoding.UTF8.GetString(ScsCrypto.Unwrap(File.ReadAllBytes(file))); }
        catch (Exception e) when (e is IOException or InvalidDataException) { return []; }
        return ParseActive(text);
    }

    public static IReadOnlyList<(string Package, string Name)> ParseActive(string profileSii) =>
        Regex.Matches(profileSii, @"(?m)^\s*active_mods\[\d*\]:\s*("".*"")\s*$")
            .Select(m => SiiTextReader.Unquote(m.Groups[1].Value))
            .Select(v => v.IndexOf('|') is var bar and >= 0 ? (v[..bar], v[(bar + 1)..]) : (v, v))
            .ToList();

    // "1.62.*" or "1.62" covers 1.62.3.3
    public static bool Matches(string pattern, string gameVersion)
    {
        var p = pattern.Trim().TrimEnd('*').TrimEnd('.');
        return p.Length > 0 && (gameVersion == p || gameVersion.StartsWith(p + ".", StringComparison.Ordinal));
    }

    public static IReadOnlyList<string> CompatibleVersions(string sii) =>
        Regex.Matches(sii, @"compatible_versions\[\d*\]\s*:\s*""([^""]*)""").Select(m => m.Groups[1].Value).Distinct().ToList();

    // versions.sii lists one package per game version range; the game takes any package that fits,
    // and a package without compatible_versions fits every version (so the mod is not checked at all)
    public static IReadOnlyList<string> WorkshopPackageVersions(string versionsSii)
    {
        var packages = Regex.Matches(versionsSii, @"package_version_info\s*:\s*[^{]*\{(?<body>[^}]*)\}")
            .Select(m => m.Groups["body"].Value)
            .Where(b => !Regex.IsMatch(b, @"informational\s*:\s*true"))
            .ToList();
        if (packages.Count == 0 || packages.Any(b => CompatibleVersions(b).Count == 0)) return [];
        return packages.SelectMany(CompatibleVersions).Distinct().ToList();
    }

    // The package the game mounts from a mod: for a Workshop item, the one versions.sii names for this game version
    // (or one without versions); a local mod is its file or folder.
    public static string? PackagePath(ModInfo m, string? gameVersion)
    {
        if (m.Path == null || !m.Workshop || File.Exists(m.Path)) return m.Path;
        var versions = System.IO.Path.Combine(m.Path, "versions.sii");
        var names = new List<string>();
        if (File.Exists(versions))
        {
            var packages = Regex.Matches(SafeRead(versions), @"package_version_info\s*:\s*[^{]*\{(?<body>[^}]*)\}")
                .Select(x => x.Groups["body"].Value)
                .Where(b => !Regex.IsMatch(b, @"informational\s*:\s*true"))
                .Select(b => (Name: Regex.Match(b, @"package_name\s*:\s*""([^""]*)""").Groups[1].Value, Versions: CompatibleVersions(b)))
                .Where(p => p.Name.Length > 0)
                .ToList();
            names.AddRange(packages.Where(p => gameVersion != null && p.Versions.Any(v => Matches(v, gameVersion))).Select(p => p.Name));
            names.AddRange(packages.Where(p => p.Versions.Count == 0).Select(p => p.Name));
            names.AddRange(packages.Select(p => p.Name).Reverse());
        }
        foreach (var n in names.Distinct())
            foreach (var candidate in new[] { n, n + ".scs", n + ".zip" })
            {
                var full = System.IO.Path.Combine(m.Path, candidate);
                if (File.Exists(full) || Directory.Exists(full)) return full;
            }
        if (File.Exists(System.IO.Path.Combine(m.Path, "manifest.sii"))) return m.Path;
        return Directory.EnumerateFiles(m.Path).FirstOrDefault(f => f.EndsWith(".scs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
    }

    // def/economy_data.sii as the game sees it with these mods: the highest-priority active mod that has one wins
    // (the last entry of active_mods is the top of the in-game list). Null when no mod replaces it.
    public static string? EconomyData(IReadOnlyList<ModInfo> mods, string? gameVersion)
    {
        foreach (var m in mods.Where(m => m.Active).OrderByDescending(m => m.Order))
        {
            var path = PackagePath(m, gameVersion);
            if (path == null) continue;
            try
            {
                using var a = ModArchive.Open(path);
                if (a.Text("def/economy_data.sii") is { } text) return text;
            }
            catch (Exception) { /* a broken or locked mod must not break the app; the game would skip it too */ }
        }
        return null;
    }

    static IReadOnlyList<string> WorkshopVersions(string dir)
    {
        var versions = System.IO.Path.Combine(dir, "versions.sii");
        if (File.Exists(versions)) return WorkshopPackageVersions(SafeRead(versions));
        var manifest = Directory.EnumerateFiles(dir, "manifest.sii", SearchOption.AllDirectories).FirstOrDefault();
        return manifest == null ? [] : CompatibleVersions(SafeRead(manifest));
    }

    // a zip-packed mod keeps compatible_versions in its manifest; a HashFS-packed one cannot be read here
    static IReadOnlyList<string> LocalVersions(string file)
    {
        try
        {
            if (Directory.Exists(file))
                return File.Exists(System.IO.Path.Combine(file, "manifest.sii")) ? CompatibleVersions(SafeRead(System.IO.Path.Combine(file, "manifest.sii"))) : [];
            using var zip = ZipFile.OpenRead(file);
            var entry = zip.Entries.FirstOrDefault(e => e.FullName.Equals("manifest.sii", StringComparison.OrdinalIgnoreCase));
            if (entry == null) return [];
            using var r = new StreamReader(entry.Open());
            return CompatibleVersions(r.ReadToEnd());
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return []; }
    }

    static string? LocalFile(string modDir, string package)
    {
        foreach (var ext in new[] { ".scs", ".zip", "" })
        {
            var f = System.IO.Path.Combine(modDir, package + ext);
            if (ext.Length > 0 ? File.Exists(f) : Directory.Exists(f)) return f;
        }
        return null;
    }

    static string SafeRead(string file)
    {
        try { return File.ReadAllText(file); }
        catch (IOException) { return ""; }
    }
}
