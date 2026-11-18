using System.Globalization;
using System.Text.RegularExpressions;

namespace Ocs.Core;

public sealed record Currency(string Code, double Ratio, string Sign1, string Sign2, string Sign3)
{
    public static readonly Currency Euro = new("EUR", 1, "", "€", "");

    static readonly CultureInfo Group = CultureInfo.GetCultureInfo("ru-RU");

    public long Convert(long euros) => (long)Math.Round(euros * Ratio);

    public string Format(long euros, bool signed = false) => FormatUnits(Convert(euros), signed);

    public string FormatUnits(long v, bool signed = false)
    {
        string sign = v < 0 ? "−" : signed && v > 0 ? "+" : "";
        string num = Math.Abs(v).ToString("#,0", Group);
        if (Code == "EUR") return $"{sign}{num} €";
        return $"{sign}{Sign1}{Sign2}{num}{Sign3}";
    }

    public static List<Currency> Parse(string economyData)
    {
        var list = new List<Currency>();
        string? code = null; double ratio = 1; string s1 = "", s2 = "";
        foreach (var raw in economyData.Split('\n'))
        {
            var m = Regex.Match(raw.Trim(), @"^currency_(code|ratio|sign1|sign2|sign3)\[\d*\]\s*:\s*(?:""([^""]*)""|([-\d.]+))");
            if (!m.Success) continue;
            var val = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
            switch (m.Groups[1].Value)
            {
                case "code": code = val.TrimEnd('*'); ratio = 1; s1 = s2 = ""; break;
                case "ratio": ratio = double.Parse(val, CultureInfo.InvariantCulture); break;
                case "sign1": s1 = val; break;
                case "sign2": s2 = val; break;
                case "sign3": if (code != null) list.Add(new Currency(code, ratio, s1, s2, val)); code = null; break;
            }
        }
        return list;
    }
}

public sealed record ProfileSettings(int CurrencyIndex, string? Language)
{
    public static ProfileSettings Read(string profileDir)
    {
        int currency = 0;
        string? lang = null;
        foreach (var name in new[] { "config.cfg", "config_local.cfg" })
        {
            var path = Path.Combine(profileDir, name);
            if (!File.Exists(path)) continue;
            foreach (var line in File.ReadLines(path))
            {
                var m = Regex.Match(line, @"^\s*uset\s+(g_currency|g_lang)\s+""([^""]*)""");
                if (!m.Success) continue;
                if (m.Groups[1].Value == "g_currency" && int.TryParse(m.Groups[2].Value, out var c)) currency = c;
                if (m.Groups[1].Value == "g_lang" && m.Groups[2].Value.Length > 0) lang = m.Groups[2].Value;
            }
        }
        return new ProfileSettings(currency, lang);
    }
}
