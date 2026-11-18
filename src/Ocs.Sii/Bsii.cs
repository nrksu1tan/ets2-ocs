using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Ocs.Sii;

public static class BsiiType
{
    public const int Utf8String = 0x01, ArrUtf8String = 0x02, Token = 0x03, ArrToken = 0x04;
    public const int Single = 0x05, ArrSingle = 0x06, V2s = 0x07, ArrV2s = 0x08, V3s = 0x09, ArrV3s = 0x0A;
    public const int V3i = 0x11, ArrV3i = 0x12, V4s = 0x17, ArrV4s = 0x18, V8s = 0x19, ArrV8s = 0x1A;
    public const int Int32 = 0x25, ArrInt32 = 0x26, UInt32 = 0x27, ArrUInt32 = 0x28;
    public const int Int16 = 0x29, ArrInt16 = 0x2A, UInt16 = 0x2B, ArrUInt16 = 0x2C, UInt32b = 0x2F;
    public const int Int64 = 0x31, ArrInt64 = 0x32, UInt64 = 0x33, ArrUInt64 = 0x34;
    public const int Bool = 0x35, ArrBool = 0x36, Ordinal = 0x37;
    public const int Id = 0x39, ArrIdA = 0x3A, IdB = 0x3B, ArrIdC = 0x3C, IdC = 0x3D, ArrIdE = 0x3E, V2i = 0x41;
}

public sealed class SiiField
{
    public required string Name { get; init; }
    public required int Type { get; init; }
    public required string[] Values { get; init; }
    public bool IsArray { get; init; }
    public int Offset { get; init; }
    public int Length { get; init; }
    public string Value => Values.Length > 0 ? Values[0] : "";
}

public sealed class SiiUnit
{
    public required string TypeName { get; init; }
    public required string Id { get; init; }
    public int Offset { get; init; }
    public int End { get; internal set; }
    public uint StructureId { get; init; }
    public List<SiiField> Fields { get; } = [];
    public SiiField? this[string name] => Fields.FirstOrDefault(f => f.Name == name);
    public string Get(string name) => this[name]?.Value ?? "";
    public string[] GetArray(string name) => this[name]?.Values ?? [];
    public long GetLong(string name) => long.Parse(Get(name), CultureInfo.InvariantCulture);
}

public sealed class BsiiDocument
{
    sealed record Segment(int Type, string Name, Dictionary<uint, string>? Ordinals);
    sealed record Structure(uint Id, string Name, List<Segment> Segments);

    public uint Version { get; private set; }
    public byte[] Payload { get; }
    public List<SiiUnit> Units { get; } = [];
    readonly Dictionary<string, SiiUnit> _byId = new(StringComparer.Ordinal);

    static readonly char[] TokenChars = "0123456789abcdefghijklmnopqrstuvwxyz_".ToCharArray();

    BsiiDocument(byte[] payload) => Payload = payload;

    public SiiUnit? ById(string id) => _byId.GetValueOrDefault(id);
    public IEnumerable<SiiUnit> OfType(string typeName) => Units.Where(u => u.TypeName == typeName);

    public const string PayloadSidecar = ".ocs-payload.bsii";

    public static BsiiDocument Load(string path)
    {
        var payload = ScsCrypto.Unwrap(File.ReadAllBytes(path));
        if (ScsCrypto.Detect(payload) != SiiSignature.PlainText) return Parse(payload);
        var sidecar = Path.Combine(Path.GetDirectoryName(path)!, PayloadSidecar);
        if (!File.Exists(sidecar))
            throw new InvalidDataException($"{path} is a text save without a binary copy; let the game re-save it first");
        var doc = Parse(File.ReadAllBytes(sidecar));
        SiiTextReader.AssertEquivalent(System.Text.Encoding.UTF8.GetString(payload), doc);
        return doc;
    }

    public static BsiiDocument Parse(byte[] payload)
    {
        if (ScsCrypto.Detect(payload) != SiiSignature.Binary)
            throw new InvalidDataException($"Not a BSII payload (signature {ScsCrypto.Detect(payload)})");
        var doc = new BsiiDocument(payload);
        new Reader(doc).Run();
        return doc;
    }

    sealed class Reader(BsiiDocument doc)
    {
        readonly byte[] b = doc.Payload;
        int pos;
        readonly Dictionary<uint, Structure> structs = [];

        uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos)); pos += 4; return v; }
        int I32() { var v = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(pos)); pos += 4; return v; }
        ulong U64() { var v = BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(pos)); pos += 8; return v; }
        long I64() { var v = BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(pos)); pos += 8; return v; }
        float F32() { var v = BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(pos)); pos += 4; return v; }
        string Str() { int n = (int)U32(); var s = Encoding.UTF8.GetString(b, pos, n); pos += n; return s; }

        public void Run()
        {
            U32();
            doc.Version = U32();
            if (doc.Version is < 1 or > 3)
                throw new NotSupportedException($"BSII version {doc.Version} is not supported");

            while (pos < b.Length)
            {
                uint blockType = U32();
                if (blockType == 0)
                {
                    bool valid = b[pos++] != 0;
                    if (!valid) continue;
                    uint sid = U32();
                    string name = Str();
                    var segs = new List<Segment>();
                    while (true)
                    {
                        int t = (int)U32();
                        if (t == 0) break;
                        string sname = Str();
                        Dictionary<uint, string>? ord = null;
                        if (t == BsiiType.Ordinal)
                        {
                            uint n = U32();
                            ord = [];
                            for (int i = 0; i < n; i++) { uint k = U32(); ord[k] = Str(); }
                        }
                        segs.Add(new Segment(t, sname, ord));
                    }
                    structs[sid] = new Structure(sid, name, segs);
                }
                else
                {
                    if (!structs.TryGetValue(blockType, out var st))
                        throw new InvalidDataException($"Data block references unknown structure {blockType} at {pos - 4}");
                    int unitOffset = pos - 4;
                    string id = ReadId();
                    var unit = new SiiUnit { TypeName = st.Name, Id = id, Offset = unitOffset, StructureId = blockType };
                    foreach (var seg in st.Segments) unit.Fields.Add(ReadField(seg));
                    unit.End = pos;
                    doc.Units.Add(unit);
                    doc._byId.TryAdd(id, unit);
                }
            }
        }

        string Token()
        {
            ulong v = U64();
            var sb = new StringBuilder();
            while (v != 0)
            {
                int idx = (int)(v % 38) - 1;
                v /= 38;
                if (idx >= 0) sb.Append(TokenChars[idx]);
            }
            return sb.ToString();
        }

        string ReadId()
        {
            byte parts = b[pos++];
            if (parts == 0xFF) return FormatNameless(U64());
            if (parts == 0) return "null";
            var p = new string[parts];
            for (int i = 0; i < parts; i++) p[i] = Token();
            return string.Join('.', p);
        }

        static string F(float f) => f.ToString("R", CultureInfo.InvariantCulture);

        SiiField ReadField(Segment seg)
        {
            int start = pos;
            string[] vals;
            bool arr = false;
            switch (seg.Type)
            {
                case BsiiType.Utf8String: vals = [Str()]; break;
                case BsiiType.Token: vals = [Token()]; break;
                case BsiiType.Single: vals = [F(F32())]; break;
                case BsiiType.V2s: vals = [Vec(2)]; break;
                case BsiiType.V3s: vals = [Vec(3)]; break;
                case BsiiType.V4s: vals = [Vec(4)]; break;
                case BsiiType.V8s: vals = [Vec(doc.Version == 1 ? 7 : 8)]; break;
                case BsiiType.V3i: vals = [$"({I32()}, {I32()}, {I32()})"]; break;
                case BsiiType.V2i: vals = [$"({I32()}, {I32()})"]; break;
                case BsiiType.Int32: vals = [I32().ToString(CultureInfo.InvariantCulture)]; break;
                case BsiiType.UInt32 or BsiiType.UInt32b: vals = [U32().ToString(CultureInfo.InvariantCulture)]; break;
                case BsiiType.Int16: vals = [BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(pos)).ToString(CultureInfo.InvariantCulture)]; pos += 2; break;
                case BsiiType.UInt16: vals = [BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(pos)).ToString(CultureInfo.InvariantCulture)]; pos += 2; break;
                case BsiiType.Int64: vals = [I64().ToString(CultureInfo.InvariantCulture)]; break;
                case BsiiType.UInt64: vals = [U64().ToString(CultureInfo.InvariantCulture)]; break;
                case BsiiType.Bool: vals = [b[pos++] != 0 ? "true" : "false"]; break;
                case BsiiType.Ordinal:
                    {
                        uint k = U32();
                        vals = [seg.Ordinals != null && seg.Ordinals.TryGetValue(k, out var s) ? s : ""];
                        break;
                    }
                case BsiiType.Id or BsiiType.IdB or BsiiType.IdC: vals = [ReadId()]; break;
                default:
                    arr = true;
                    vals = ReadArray(seg.Type);
                    break;
            }
            return new SiiField { Name = seg.Name, Type = seg.Type, Values = vals, IsArray = arr, Offset = start, Length = pos - start };
        }

        string[] ReadArray(int type)
        {
            int n = (int)U32();
            var r = new string[n];
            for (int i = 0; i < n; i++)
            {
                r[i] = type switch
                {
                    BsiiType.ArrUtf8String => Str(),
                    BsiiType.ArrToken => Token(),
                    BsiiType.ArrSingle => F(F32()),
                    BsiiType.ArrV2s => Vec(2),
                    BsiiType.ArrV3s => Vec(3),
                    BsiiType.ArrV4s => Vec(4),
                    BsiiType.ArrV8s => Vec(doc.Version == 1 ? 7 : 8),
                    BsiiType.ArrV3i => $"({I32()}, {I32()}, {I32()})",
                    BsiiType.ArrInt32 => I32().ToString(CultureInfo.InvariantCulture),
                    BsiiType.ArrUInt32 => U32().ToString(CultureInfo.InvariantCulture),
                    BsiiType.ArrInt16 => Read16(true),
                    BsiiType.ArrUInt16 => Read16(false),
                    BsiiType.ArrInt64 => I64().ToString(CultureInfo.InvariantCulture),
                    BsiiType.ArrUInt64 => U64().ToString(CultureInfo.InvariantCulture),
                    BsiiType.ArrBool => b[pos++] != 0 ? "true" : "false",
                    BsiiType.ArrIdA or BsiiType.ArrIdC or BsiiType.ArrIdE => ReadId(),
                    _ => throw new NotSupportedException($"Unknown BSII value type 0x{type:X2} at {pos}"),
                };
            }
            return r;
        }

        string Read16(bool signed)
        {
            var s = signed
                ? BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(pos)).ToString(CultureInfo.InvariantCulture)
                : BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(pos)).ToString(CultureInfo.InvariantCulture);
            pos += 2;
            return s;
        }

        string Vec(int n)
        {
            var f = new float[n];
            for (int i = 0; i < n; i++) f[i] = F32();
            return "(" + string.Join(", ", f.Select(F)) + ")";
        }
    }

    public static string FormatNameless(ulong address)
    {
        var groups = new List<string>();
        bool started = false;
        for (int i = 3; i >= 0; i--)
        {
            ushort g = (ushort)(address >> (16 * i));
            if (!started && g == 0 && i > 0) continue;
            groups.Add(started ? g.ToString("x4") : g.ToString("x"));
            started = true;
        }
        return "_nameless." + string.Join('.', groups);
    }

    public static ulong EncodeToken(string s)
    {
        if (s.Length > 12) throw new ArgumentException($"Token too long: {s}");
        ulong v = 0;
        for (int i = s.Length - 1; i >= 0; i--)
        {
            int idx = Array.IndexOf(TokenChars, s[i]);
            if (idx < 0) throw new ArgumentException($"Invalid token char '{s[i]}' in {s}");
            v = v * 38 + (ulong)(idx + 1);
        }
        return v;
    }
}
