using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using TruckLib.HashFs;

namespace Ocs.Core;

public sealed record CargoDef(string Id, double UnitRewardPerKm, int AdrClass, double Fragility, string? NameKey = null);

public sealed record SkillDefs
{
    public double[] MaxDistancePerRank { get; init; } = [400, 650, 1000, 1600, 2500, 4000];
    public double[] LongDistRevenue { get; init; } = [0.05, 0.10, 0.15, 0.20, 0.25, 0.30];
    public double[] ValuableRevenue { get; init; } = [0.05, 0.10, 0.15, 0.20, 0.25, 0.30];
    public double[] FragileRevenue { get; init; } = [0.05, 0.10, 0.15, 0.20, 0.25, 0.30];
    public double[] UrgentRevenue { get; init; } = [0.05, 0.10, 0.15, 0.20, 0.25, 0.30];
    public double LongDistXp { get; init; } = 0.25;
    public double ValuableXp { get; init; } = 0.18;
    public double FragileXp { get; init; } = 0.22;
    public double UrgentXp { get; init; } = 0.30;
    public double AdrXp { get; init; } = 0.21;
    public int[] AdrRankClasses { get; init; } = [1, 2, 3, 4, 6, 8];
    public int[] LevelXp { get; init; } =
        [200, 500, 700, 900, 1000, 1100, 1300, 1600, 1700, 2100, 2300, 2600, 2700, 2900, 3000,
         3100, 3400, 3700, 4000, 4300, 4600, 4700, 4900, 5200, 5700, 5900, 6000, 6200, 6600, 6800];
    public double DriverXpScale { get; init; } = 2.0;
    public double SkilledJobProb { get; init; } = 0.8;
    public double ExpPerKm { get; init; } = 1.0;
    public int MaxRank { get; init; } = 6;
    public double MaxCargoDamage { get; init; } = 6.0;
    public double CargoDamageCost { get; init; } = 5.0;
    public double CargoDamageCostFactor { get; init; } = 0.04;
    public double NoReturnJobProb { get; init; } = 0.1;
    public double CargoValidityMin { get; init; } = 180;
    public double CargoValidityMax { get; init; } = 1800;
    public double NoCargoProb { get; init; } = 0.1;

    public double MaxDistance(int longDistRank) => MaxDistancePerRank[Math.Clamp(longDistRank, 0, MaxDistancePerRank.Length - 1)];

    public int Level(long xp)
    {
        double need = 0;
        for (int level = 0; ; level++)
        {
            need += LevelXp[Math.Min(level, LevelXp.Length - 1)] * DriverXpScale;
            if (xp < need) return level;
            if (level > 1000) return level;
        }
    }
}

public sealed class GameDefs
{
    public IReadOnlyDictionary<string, CargoDef> Cargo { get; }
    public SkillDefs Skills { get; }
    public string Source { get; }
    public IReadOnlyDictionary<string, string> CargoNames { get; }
    public IReadOnlyDictionary<string, string> CityNames { get; }
    public IReadOnlyList<Currency> Currencies { get; }
    public string Locale { get; }

    GameDefs(Dictionary<string, CargoDef> cargo, SkillDefs skills, string source,
        Dictionary<string, string>? cargoNames = null, Dictionary<string, string>? cityNames = null,
        List<Currency>? currencies = null, string? locale = null)
    {
        Cargo = cargo; Skills = skills; Source = source;
        CargoNames = cargoNames ?? []; CityNames = cityNames ?? [];
        Currencies = currencies ?? [];
        Locale = locale ?? LocaleFolder;
    }

    public Currency CurrencyAt(int index) => index >= 0 && index < Currencies.Count ? Currencies[index] : Currency.Euro;

    public static GameDefs Empty { get; } = new([], new SkillDefs(), "—");

    public static GameDefs FromCargo(IEnumerable<CargoDef> cargo, SkillDefs? skills = null) =>
        new(cargo.ToDictionary(c => c.Id), skills ?? new SkillDefs(), "test");

    public string CityName(string token) => CityNames.TryGetValue(token, out var n) ? n : Pretty(token, true);
    public string CargoName(string token) => CargoNames.TryGetValue(token, out var n) ? n : Pretty(token, false);

    static string Pretty(string token, bool title)
    {
        if (token.Length == 0) return "";
        var s = token.Replace('_', ' ');
        return title ? string.Join(' ', s.Split(' ').Select(w => w.Length > 0 ? char.ToUpperInvariant(w[0]) + w[1..] : w)) : s;
    }

    public bool DriverMayHaul(int adrRank, string cargoToken)
    {
        if (!Cargo.TryGetValue(cargoToken, out var c) || c.AdrClass == 0) return true;
        int idx = Array.IndexOf(Skills.AdrRankClasses, c.AdrClass);
        return idx >= 0 && idx < adrRank;
    }

    public static string? FindGameDir() =>
        SteamLibraries().Select(l => Path.Combine(l, "steamapps", "common", "Euro Truck Simulator 2"))
            .FirstOrDefault(d => File.Exists(Path.Combine(d, "def.scs")));

    public static IReadOnlyList<string> SteamLibraries()
    {
        var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (steam == null) return [];
        var libs = new List<string> { steam.Replace('/', '\\') };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        return libs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    sealed record CacheFile(List<CargoDef> Cargo, SkillDefs Skills, Dictionary<string, string>? CargoNames, Dictionary<string, string>? CityNames,
        List<Currency>? Currencies);

    public static string LocaleFolder =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch { "ru" => "ru_ru", "de" => "de_de", "pl" => "pl_pl", _ => "en_us" };

    public static GameDefs Load(string? gameDir = null, string? cacheDir = null, string? locale = null)
    {
        locale ??= LocaleFolder;
        gameDir ??= FindGameDir();
        if (gameDir == null) return Empty;
        var def = new FileInfo(Path.Combine(gameDir, "def.scs"));
        cacheDir ??= Path.GetDirectoryName(Store.DefaultPath)!;
        var archives = Directory.GetFiles(gameDir, "*.scs").Select(f => new FileInfo(f)).ToList();
        long stamp = archives.Sum(f => f.Length) ^ archives.Max(f => f.LastWriteTimeUtc.Ticks) ^ archives.Count;
        var cache = Path.Combine(cacheDir, $"defs7-{locale}-{stamp:x}.json");
        if (File.Exists(cache))
        {
            var cached = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(cache));
            if (cached is { Cargo.Count: > 0 })
                return new(cached.Cargo.ToDictionary(c => c.Id), cached.Skills, Loc.T($"данные игры (кеш, {locale})", $"game data (cached, {locale})"), cached.CargoNames, cached.CityNames,
                    cached.Currencies, locale);
        }

        var cargo = new Dictionary<string, CargoDef>();
        var cityKeys = new Dictionary<string, string>();
        var localeTexts = new Dictionary<string, string>();
        var skills = new SkillDefs();
        var currencies = new List<Currency>();
        foreach (var scs in Directory.GetFiles(gameDir, "*.scs").OrderBy(f => Path.GetFileName(f) == "def.scs" ? 0 : 1))
        {
            IHashFsReader r;
            try { r = HashFsReader.Open(scs); } catch { continue; }
            using (r)
            {
                if (Path.GetFileName(scs) == "def.scs")
                {
                    skills = ReadSkills(r, skills);
                    if (Text(r, "/def/economy_data.sii") is { } eco) currencies = Currency.Parse(eco);
                }
                ReadLocale(r, localeTexts, locale);
                ReadCities(r, cityKeys);
                if (r.EntryExists("/def/cargo") == EntryType.NotFound) continue;
                foreach (var f in r.GetDirectoryListing("/def/cargo", false, false).Files)
                {
                    if (!f.EndsWith(".sui", StringComparison.Ordinal) && !f.EndsWith(".sii", StringComparison.Ordinal)) continue;
                    string text;
                    try { text = Encoding.UTF8.GetString(r.Extract("/def/cargo/" + f)[0]); } catch { continue; }
                    var c = ParseCargo(text);
                    if (c != null) cargo.TryAdd(c.Id, c);
                }
            }
        }
        string? Resolve(string? key) => key is null or "" ? null
            : key.StartsWith('@') ? localeTexts.GetValueOrDefault(key[1..]) : key;
        var cargoNames = cargo.Values.Where(c => c.NameKey != null)
            .Select(c => (c.Id, n: localeTexts.GetValueOrDefault(c.NameKey!)))
            .Where(x => x.n != null).ToDictionary(x => x.Id, x => x.n!);
        var cityNames = cityKeys.Select(kv => (kv.Key, n: Resolve(kv.Value)))
            .Where(x => x.n != null).ToDictionary(x => x.Key, x => x.n!);
        Directory.CreateDirectory(cacheDir);
        File.WriteAllText(cache, JsonSerializer.Serialize(new CacheFile(cargo.Values.ToList(), skills, cargoNames, cityNames, currencies)));
        return new(cargo, skills, Loc.T($"данные игры: {cargo.Count} грузов, {cityNames.Count} городов ({locale})", $"game data: {cargo.Count} cargo, {cityNames.Count} cities ({locale})"), cargoNames, cityNames, currencies, locale);
    }

    static readonly Regex CityId = new(@"city_data\s*:\s*city\.(\w+)");
    static readonly Regex CityLoc = new(@"city_name_localized\s*:\s*""@@(\w+)@@""");
    static readonly Regex CityPlain = new(@"city_name\s*:\s*""([^""]+)""");
    static readonly Regex LocKey = new(@"^\s*key\[\]\s*:\s*""([^""]+)""");
    static readonly Regex LocVal = new(@"^\s*val\[\]\s*:\s*""((?:[^""\\]|\\.)*)""");

    static void ReadCities(IHashFsReader r, Dictionary<string, string> into)
    {
        if (r.EntryExists("/def/city") == EntryType.NotFound) return;
        foreach (var f in r.GetDirectoryListing("/def/city", false, false).Files.Where(f => f.EndsWith(".sui", StringComparison.Ordinal)))
        {
            var text = Text(r, "/def/city/" + f);
            if (text == null) continue;
            var id = CityId.Match(text);
            if (!id.Success) continue;
            var loc = CityLoc.Match(text);
            var plain = CityPlain.Match(text);
            into.TryAdd(id.Groups[1].Value, loc.Success ? "@" + loc.Groups[1].Value : plain.Success ? plain.Groups[1].Value : "");
        }
    }

    static void ReadLocale(IHashFsReader r, Dictionary<string, string> into, string locale)
    {
        var dir = "/locale/" + locale;
        if (r.EntryExists(dir) == EntryType.NotFound) return;
        foreach (var f in r.GetDirectoryListing(dir, false, false).Files)
        {
            byte[] b;
            try { b = r.Extract(dir + "/" + f)[0]; } catch { continue; }
            if (Ocs.Sii.ScsCrypto.Detect(b) == Ocs.Sii.SiiSignature.Encrypted) b = Ocs.Sii.ScsCrypto.Unwrap(b);
            string? key = null;
            foreach (var line in Encoding.UTF8.GetString(b).Split('\n'))
            {
                var k = LocKey.Match(line);
                if (k.Success) { key = k.Groups[1].Value; continue; }
                var v = LocVal.Match(line);
                if (v.Success && key != null) { into[key] = v.Groups[1].Value; key = null; }
            }
        }
    }

    static string? Text(IHashFsReader r, string path)
    {
        if (r.EntryExists(path) == EntryType.NotFound) return null;
        try { return Encoding.UTF8.GetString(r.Extract(path)[0]); } catch { return null; }
    }

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static double[]? Attr(string text, string unit, string attr)
    {
        var block = Regex.Match(text, Regex.Escape(unit) + @"\s*\{(?<b>[^}]*)\}");
        if (!block.Success) return null;
        var vals = Regex.Matches(block.Groups["b"].Value, @"(?m)^\s*" + Regex.Escape(attr) + @"\[\d*\]\s*:\s*([-\d.]+)")
            .Select(m => double.Parse(m.Groups[1].Value, Inv)).ToArray();
        return vals.Length > 0 ? vals : null;
    }

    static double? Scalar(string text, string attr)
    {
        var m = Regex.Match(text, @"(?m)^\s*" + Regex.Escape(attr) + @"\s*:\s*([-\d.]+)");
        return m.Success ? double.Parse(m.Groups[1].Value, Inv) : null;
    }

    static SkillDefs ReadSkills(IHashFsReader r, SkillDefs d)
    {
        if (Text(r, "/def/skill_data.sii") is { } s)
        {
            double First(string unit, double def) => Attr(s, unit, "percentage_increase_per_rank")?[0] ?? def;
            d = d with
            {
                MaxDistancePerRank = Attr(s, ".skills.long_dist.distances", "max_distance_per_rank") ?? d.MaxDistancePerRank,
                LongDistRevenue = Attr(s, ".skills.long_dist.revenue", "percentage_increase_per_rank") ?? d.LongDistRevenue,
                ValuableRevenue = Attr(s, ".skills.valuable.revenue", "percentage_increase_per_rank") ?? d.ValuableRevenue,
                FragileRevenue = Attr(s, ".skills.fragile.revenue", "percentage_increase_per_rank") ?? d.FragileRevenue,
                UrgentRevenue = Attr(s, ".skills.urgent.revenue", "percentage_increase_per_rank") ?? d.UrgentRevenue,
                LongDistXp = First(".skills.long_dist.xp", d.LongDistXp),
                ValuableXp = First(".skills.valuable.xp", d.ValuableXp),
                FragileXp = First(".skills.fragile.xp", d.FragileXp),
                UrgentXp = First(".skills.urgent.xp", d.UrgentXp),
                AdrXp = First(".skills.adr.xp", d.AdrXp),
                AdrRankClasses = Attr(s, ".skills.adr.classes", "rank_classes")?.Select(x => (int)x).ToArray() ?? d.AdrRankClasses,
            };
        }
        if (Text(r, "/def/economy_data_xp.sii") is { } x)
        {
            var levels = Regex.Matches(x, @"(?m)^\s*level_xp\[\d*\]\s*:\s*(\d+)").Select(m => int.Parse(m.Groups[1].Value, Inv)).ToArray();
            d = d with
            {
                LevelXp = levels.Length > 0 ? levels : d.LevelXp,
                DriverXpScale = Scalar(x, "driver_xp_scale") ?? d.DriverXpScale,
            };
        }
        if (Text(r, "/def/economy_data.sii") is { } e)
            d = d with
            {
                SkilledJobProb = Scalar(e, "driver_skilled_job_prob") ?? d.SkilledJobProb,
                ExpPerKm = Scalar(e, "exp_cargo_delivery") ?? d.ExpPerKm,
                MaxCargoDamage = Scalar(e, "driver_max_cargo_damage") ?? d.MaxCargoDamage,
                CargoDamageCost = Scalar(e, "cargo_damage_cost") ?? d.CargoDamageCost,
                CargoDamageCostFactor = Scalar(e, "cargo_damage_cost_factor") ?? d.CargoDamageCostFactor,
                NoReturnJobProb = Scalar(e, "driver_no_return_job_prob") ?? d.NoReturnJobProb,
                CargoValidityMin = Scalar(e, "cargo_validity_min") ?? d.CargoValidityMin,
                CargoValidityMax = Scalar(e, "cargo_validity_max") ?? d.CargoValidityMax,
                NoCargoProb = Scalar(e, "no_cargo_prob") ?? d.NoCargoProb,
            };
        return d;
    }

    static CargoDef? ParseCargo(string text)
    {
        var id = Regex.Match(text, @"cargo_data\s*:\s*cargo\.(\w+)");
        var reward = Regex.Match(text, @"unit_reward_per_km\s*:\s*([\d.]+)");
        if (!id.Success || !reward.Success) return null;
        var adr = Regex.Match(text, @"adr_class\s*:\s*(\d+)");
        var frag = Regex.Match(text, @"fragility\s*:\s*([\d.]+)");
        var name = Regex.Match(text, @"name\s*:\s*""@@(\w+)@@""");
        return new CargoDef(id.Groups[1].Value, double.Parse(reward.Groups[1].Value, Inv),
            adr.Success ? int.Parse(adr.Groups[1].Value, Inv) : 0,
            frag.Success ? double.Parse(frag.Groups[1].Value, Inv) : 0,
            name.Success ? name.Groups[1].Value : null);
    }
}
