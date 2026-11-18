using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Ocs.Sii;

// BSII is a plain stream without offset tables, so a value can change size without breaking anything after it
public sealed class PayloadEditor(BsiiDocument doc)
{
    sealed record Edit(int Offset, int Length, byte[] Data, string Why, int Seq);

    readonly List<Edit> _edits = [];
    readonly HashSet<int> _replaced = [];
    ulong _nextId;

    public BsiiDocument Source => doc;
    public IReadOnlyList<string> Log => _edits.Select(e => e.Why).ToList();

    public HashSet<(string UnitId, string Field)> ChangedFields { get; } = [];
    public HashSet<string> AddedUnits { get; } = [];
    public HashSet<string> RemovedUnits { get; } = [];

    void Replace(SiiUnit unit, SiiField f, byte[] data, string why)
    {
        if (!_replaced.Add(f.Offset))
            throw new InvalidOperationException($"{unit.Id}.{f.Name} edited twice ({why})");
        _edits.Add(new Edit(f.Offset, f.Length, data, why, _edits.Count));
        ChangedFields.Add((unit.Id, f.Name));
    }

    static SiiField Field(SiiUnit unit, string field) =>
        unit[field] ?? throw new KeyNotFoundException($"{unit.Id}.{field}");

    public void SetInteger(SiiUnit unit, string field, long value)
    {
        var f = Field(unit, field);
        var d = EncodeScalar(f.Type, value.ToString(CultureInfo.InvariantCulture));
        if (d.Length != f.Length) throw new InvalidOperationException("integer size mismatch");
        Replace(unit, f, d, $"{unit.Id}.{field}: {f.Value} -> {value}");
    }

    public void SetValue(SiiUnit unit, string field, string value)
    {
        var f = Field(unit, field);
        if (f.IsArray) throw new InvalidOperationException($"{unit.Id}.{field} is an array");
        if (f.Value == value) return;
        Replace(unit, f, EncodeScalar(f.Type, value), $"{unit.Id}.{field}: {f.Value} -> {value}");
    }

    public void SetString(SiiUnit unit, string field, string value)
    {
        var f = Field(unit, field);
        if (f.Type != BsiiType.Utf8String) throw new InvalidOperationException($"{unit.Id}.{field} is not a string");
        Replace(unit, f, EncodeScalar(f.Type, value), $"{unit.Id}.{field}: \"{f.Value}\" -> \"{value}\"");
    }

    public void SetIdArray(SiiUnit unit, string field, IReadOnlyList<string> ids)
    {
        var f = Field(unit, field);
        if (f.Type is not (BsiiType.ArrIdA or BsiiType.ArrIdC or BsiiType.ArrIdE))
            throw new InvalidOperationException($"{unit.Id}.{field} is not an id array");
        var ms = new MemoryStream();
        ms.Write(Le((uint)ids.Count));
        foreach (var id in ids) ms.Write(EncodeId(id));
        Replace(unit, f, ms.ToArray(), $"{unit.Id}.{field}: {f.Values.Length} -> {ids.Count} ids");
    }

    public string NewNamelessId()
    {
        if (_nextId == 0)
        {
            ulong max = 0;
            foreach (var u in doc.Units)
                if (u.Id.StartsWith("_nameless.", StringComparison.Ordinal))
                    max = Math.Max(max, ParseNameless(u.Id));
            _nextId = (max | 0xF) + 1;
        }
        string id;
        do { id = BsiiDocument.FormatNameless(_nextId); _nextId += 0x10; } while (doc.ById(id) != null);
        return id;
    }

    public string InsertClone(SiiUnit template, IReadOnlyDictionary<string, string> values, SiiUnit? after = null, string? newId = null)
    {
        newId ??= NewNamelessId();
        foreach (var k in values.Keys)
            if (template[k] == null) throw new KeyNotFoundException($"{template.TypeName} has no field {k}");
        var ms = new MemoryStream();
        ms.Write(Le(template.StructureId));
        ms.Write(EncodeId(newId));
        foreach (var f in template.Fields)
        {
            if (values.TryGetValue(f.Name, out var v))
            {
                if (f.IsArray) throw new NotSupportedException($"array override {f.Name}");
                ms.Write(EncodeScalar(f.Type, v));
            }
            else ms.Write(doc.Payload, f.Offset, f.Length);
        }
        var anchor = after ?? template;
        _edits.Add(new Edit(anchor.End, 0, ms.ToArray(), $"insert {template.TypeName} {newId} after {anchor.Id}", _edits.Count));
        AddedUnits.Add(newId);
        return newId;
    }

    public void RemoveUnit(SiiUnit unit)
    {
        if (!RemovedUnits.Add(unit.Id)) return;
        _edits.Add(new Edit(unit.Offset, unit.End - unit.Offset, [], $"remove {unit.TypeName} {unit.Id}", _edits.Count));
    }

    public byte[] Apply()
    {
        var src = doc.Payload;
        var ms = new MemoryStream(src.Length + 4096);
        int pos = 0;
        foreach (var e in _edits.OrderBy(e => e.Offset).ThenBy(e => e.Length == 0 ? 0 : 1).ThenBy(e => e.Seq))
        {
            if (e.Offset < pos) throw new InvalidOperationException($"overlapping edits at {e.Offset}: {e.Why}");
            ms.Write(src, pos, e.Offset - pos);
            ms.Write(e.Data);
            pos = e.Offset + e.Length;
        }
        ms.Write(src, pos, src.Length - pos);
        return ms.ToArray();
    }

    static byte[] Le(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, v); return b; }
    static byte[] Le(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); return b; }
    static byte[] Le(long v) { var b = new byte[8]; BinaryPrimitives.WriteInt64LittleEndian(b, v); return b; }
    static byte[] Le(ulong v) { var b = new byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(b, v); return b; }
    static byte[] Le16(short v) { var b = new byte[2]; BinaryPrimitives.WriteInt16LittleEndian(b, v); return b; }

    public static byte[] EncodeScalar(int type, string v)
    {
        var inv = CultureInfo.InvariantCulture;
        return type switch
        {
            BsiiType.Int32 => Le(checked(int.Parse(v, inv))),
            BsiiType.UInt32 or BsiiType.UInt32b => Le(checked(uint.Parse(v, inv))),
            BsiiType.Int64 => Le(long.Parse(v, inv)),
            BsiiType.UInt64 => Le(ulong.Parse(v, inv)),
            BsiiType.Int16 => Le16(short.Parse(v, inv)),
            BsiiType.UInt16 => Le16(unchecked((short)ushort.Parse(v, inv))),
            BsiiType.Bool => [v == "true" ? (byte)1 : v == "false" ? (byte)0 : throw new FormatException($"bool '{v}'")],
            BsiiType.Single => BitConverter.GetBytes(float.Parse(v, inv)),
            BsiiType.Token => Le(v.Length == 0 ? 0UL : BsiiDocument.EncodeToken(v)),
            BsiiType.Id or BsiiType.IdB or BsiiType.IdC => EncodeId(v),
            BsiiType.Utf8String => [.. Le((uint)Encoding.UTF8.GetByteCount(v)), .. Encoding.UTF8.GetBytes(v)],
            _ => throw new NotSupportedException($"encoding of type 0x{type:X2}"),
        };
    }

    public static byte[] EncodeId(string id)
    {
        if (id == "null") return [0];
        if (id.StartsWith("_nameless.", StringComparison.Ordinal))
            return [0xFF, .. Le(ParseNameless(id))];
        var parts = id.Split('.');
        var ms = new MemoryStream();
        ms.WriteByte(checked((byte)parts.Length));
        foreach (var p in parts) ms.Write(Le(BsiiDocument.EncodeToken(p)));
        return ms.ToArray();
    }

    public static ulong ParseNameless(string id)
    {
        var groups = id["_nameless.".Length..].Split('.');
        if (groups.Length is < 1 or > 4) throw new FormatException(id);
        ulong v = 0;
        foreach (var g in groups) v = (v << 16) | ushort.Parse(g, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return v;
    }
}

public static class SemanticDiff
{
    public sealed record Change(string UnitId, string Field, string Before, string After);

    public static List<Change> Compare(BsiiDocument a, BsiiDocument b)
    {
        if (a.Units.Count != b.Units.Count)
            throw new InvalidDataException($"unit count changed: {a.Units.Count} -> {b.Units.Count}");
        var changes = new List<Change>();
        for (int i = 0; i < a.Units.Count; i++)
        {
            var ua = a.Units[i]; var ub = b.Units[i];
            if (ua.Id != ub.Id || ua.TypeName != ub.TypeName || ua.Fields.Count != ub.Fields.Count)
                throw new InvalidDataException($"unit #{i} differs structurally: {ua.TypeName} {ua.Id} vs {ub.TypeName} {ub.Id}");
            changes.AddRange(FieldChanges(ua, ub));
        }
        return changes;
    }

    static IEnumerable<Change> FieldChanges(SiiUnit ua, SiiUnit ub)
    {
        for (int j = 0; j < ua.Fields.Count; j++)
        {
            var fa = ua.Fields[j]; var fb = ub.Fields[j];
            if (fa.Name != fb.Name || fa.Type != fb.Type)
                throw new InvalidDataException($"{ua.Id}: field #{j} differs structurally");
            if (!fa.Values.SequenceEqual(fb.Values))
                yield return new Change(ua.Id, fa.Name, string.Join(",", fa.Values), string.Join(",", fb.Values));
        }
    }

    public static List<Change> VerifyIntent(BsiiDocument before, BsiiDocument after, PayloadEditor ed)
    {
        var changes = new List<Change>();
        foreach (var ua in before.Units)
        {
            var ub = after.ById(ua.Id);
            if (ed.RemovedUnits.Contains(ua.Id))
            {
                if (ub != null) throw new InvalidDataException($"{ua.Id} should have been removed");
                continue;
            }
            if (ub == null || ub.TypeName != ua.TypeName) throw new InvalidDataException($"{ua.Id} is missing after edit");
            foreach (var c in FieldChanges(ua, ub))
            {
                if (!ed.ChangedFields.Contains((c.UnitId, c.Field)))
                    throw new InvalidDataException($"undeclared change {c.UnitId}.{c.Field}: {c.Before} -> {c.After}");
                changes.Add(c);
            }
        }
        var added = after.Units.Select(u => u.Id).Except(before.Units.Select(u => u.Id)).ToHashSet();
        if (!added.SetEquals(ed.AddedUnits))
            throw new InvalidDataException($"unexpected unit set change: added {string.Join(",", added)} vs declared {string.Join(",", ed.AddedUnits)}");
        if (after.Units.Count != before.Units.Count - ed.RemovedUnits.Count + ed.AddedUnits.Count)
            throw new InvalidDataException("unit count mismatch");
        return changes;
    }
}
