using System.Globalization;
using System.Text;

namespace Ocs.Sii;

public static class SiiTextReader
{
    public sealed record TextUnit(string TypeName, string Id, List<(string Name, int? Index, string Raw)> Lines);

    public static List<TextUnit> Parse(string text)
    {
        var units = new List<TextUnit>();
        TextUnit? cur = null;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line is "SiiNunit" or "{" or "") continue;
            if (line == "}") { cur = null; continue; }
            if (cur == null)
            {
                var p = line.Split(" : ", 2);
                if (p.Length != 2 || !p[1].EndsWith(" {")) throw new FormatException($"bad unit header: {line}");
                cur = new TextUnit(p[0], p[1][..^2], []);
                units.Add(cur);
                continue;
            }
            int colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (!line.StartsWith(' ') || colon < 0) throw new FormatException($"bad attribute line: {line}");
            var key = line[1..colon];
            var val = line[(colon + 2)..];
            int? idx = null;
            int br = key.IndexOf('[');
            if (br >= 0) { idx = int.Parse(key[(br + 1)..^1], CultureInfo.InvariantCulture); key = key[..br]; }
            cur.Lines.Add((key, idx, val));
        }
        return units;
    }

    public static string Unquote(string raw)
    {
        if (raw.Length < 2 || raw[0] != '"') return raw;
        var bytes = new List<byte>();
        for (int i = 1; i < raw.Length - 1; i++)
        {
            char c = raw[i];
            if (c == '\\' && raw[i + 1] == 'x') { bytes.Add(Convert.ToByte(raw.Substring(i + 2, 2), 16)); i += 3; }
            else if (c == '\\') { bytes.Add((byte)raw[i + 1]); i++; }
            else bytes.AddRange(Encoding.UTF8.GetBytes(c.ToString()));
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    static float ParseFloat(string s) => s.StartsWith('&')
        ? BitConverter.Int32BitsToSingle(unchecked((int)uint.Parse(s[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)))
        : float.Parse(s, CultureInfo.InvariantCulture);

    static string Norm(int type, string raw)
    {
        switch (type)
        {
            case BsiiType.Utf8String or BsiiType.ArrUtf8String: return Unquote(raw);
            case BsiiType.Token or BsiiType.ArrToken or BsiiType.Ordinal: return raw == "\"\"" ? "" : raw;
            case BsiiType.Single or BsiiType.ArrSingle: return ParseFloat(raw).ToString("R", CultureInfo.InvariantCulture);
            case BsiiType.V4s or BsiiType.ArrV4s:
                {
                    var inner = raw.Trim('(', ')');
                    int semi = inner.IndexOf(';');
                    if (semi < 0) throw new InvalidDataException($"quaternion without ';': {raw}");
                    var parts = new[] { inner[..semi] }.Concat(inner[(semi + 1)..].Split(',')).Select(s => s.Trim());
                    return "(" + string.Join(", ", parts.Select(x => ParseFloat(x).ToString("R", CultureInfo.InvariantCulture))) + ")";
                }
            case BsiiType.V2s or BsiiType.V3s or BsiiType.ArrV2s or BsiiType.ArrV3s:
                {
                    if (raw.Contains(';')) throw new InvalidDataException($"unexpected ';' in vector: {raw}");
                    return "(" + string.Join(", ", raw.Trim('(', ')').Split(',', StringSplitOptions.TrimEntries)
                        .Select(x => ParseFloat(x).ToString("R", CultureInfo.InvariantCulture))) + ")";
                }
            default: return raw;
        }
    }

    public static void AssertEquivalent(string text, BsiiDocument doc)
    {
        var units = Parse(text);
        if (units.Count != doc.Units.Count) throw new InvalidDataException($"text has {units.Count} units, expected {doc.Units.Count}");
        for (int i = 0; i < units.Count; i++)
        {
            var t = units[i]; var u = doc.Units[i];
            if (t.TypeName != u.TypeName || t.Id != u.Id) throw new InvalidDataException($"unit #{i}: {t.TypeName} {t.Id} vs {u.TypeName} {u.Id}");
            int li = 0;
            foreach (var f in u.Fields)
            {
                var head = t.Lines[li++];
                if (head.Name != f.Name || head.Index != null) throw new InvalidDataException($"{u.Id}: expected field {f.Name}, got {head.Name}");
                if (f.IsArray)
                {
                    if (int.Parse(head.Raw, CultureInfo.InvariantCulture) != f.Values.Length)
                        throw new InvalidDataException($"{u.Id}.{f.Name}: array size mismatch");
                    for (int k = 0; k < f.Values.Length; k++)
                    {
                        var el = t.Lines[li++];
                        if (el.Name != f.Name || el.Index != k) throw new InvalidDataException($"{u.Id}.{f.Name}[{k}] missing");
                        Check(u, f, f.Type, el.Raw, f.Values[k]);
                    }
                }
                else Check(u, f, f.Type, head.Raw, f.Value);
            }
            if (li != t.Lines.Count) throw new InvalidDataException($"{u.Id}: extra lines in text");
        }
    }

    static void Check(SiiUnit u, SiiField f, int type, string raw, string expected)
    {
        if (type is BsiiType.V8s or BsiiType.ArrV8s) return;
        var got = Norm(type, raw);
        if (got != expected) throw new InvalidDataException($"{u.Id}.{f.Name}: text '{raw}' -> '{got}', expected '{expected}'");
    }
}
