using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Ocs.Sii;

public enum SaveFormat { Bsii, ScsC, Text }

public static class SiiWriters
{
    static readonly byte[] Key =
    [
        0x2a, 0x5f, 0xcb, 0x17, 0x91, 0xd2, 0x2f, 0xb6, 0x02, 0x45, 0xb3, 0xd8, 0x36, 0x9e, 0xd0, 0xb2,
        0xc2, 0x73, 0x71, 0x56, 0x3f, 0xbf, 0x1f, 0x3c, 0x9e, 0xdf, 0x6b, 0x11, 0x82, 0x5a, 0x5d, 0x0a,
    ];

    public static byte[] WrapScsC(byte[] payload)
    {
        var zms = new MemoryStream();
        using (var z = new ZLibStream(zms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(payload);
        var iv = RandomNumberGenerator.GetBytes(16);
        using var aes = Aes.Create();
        aes.Key = Key;
        var enc = aes.EncryptCbc(zms.ToArray(), iv, PaddingMode.PKCS7);
        var o = new MemoryStream();
        o.Write(BitConverter.GetBytes((uint)SiiSignature.Encrypted));
        o.Write(new byte[32]);
        o.Write(iv);
        o.Write(BitConverter.GetBytes((uint)payload.Length));
        o.Write(enc);
        return o.ToArray();
    }

    public static byte[] Encode(BsiiDocument doc, SaveFormat format) => format switch
    {
        SaveFormat.Bsii => doc.Payload,
        SaveFormat.ScsC => WrapScsC(doc.Payload),
        SaveFormat.Text => Encoding.UTF8.GetBytes(ToText(doc)),
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    public static string ToText(BsiiDocument doc)
    {
        var sb = new StringBuilder(doc.Payload.Length * 2);
        sb.Append("SiiNunit\n{\n");
        foreach (var u in doc.Units)
        {
            sb.Append(u.TypeName).Append(" : ").Append(u.Id).Append(" {\n");
            foreach (var f in u.Fields)
            {
                if (f.IsArray)
                {
                    sb.Append(' ').Append(f.Name).Append(": ").Append(f.Values.Length).Append('\n');
                    for (int i = 0; i < f.Values.Length; i++)
                        sb.Append(' ').Append(f.Name).Append('[').Append(i).Append("]: ")
                          .Append(FormatValue(ElementType(f.Type), f.Values[i], doc.Version)).Append('\n');
                }
                else sb.Append(' ').Append(f.Name).Append(": ").Append(FormatValue(f.Type, f.Value, doc.Version)).Append('\n');
            }
            sb.Append("}\n\n");
        }
        sb.Append("}\n");
        return sb.ToString();
    }

    static int ElementType(int arrayType) => arrayType switch
    {
        BsiiType.ArrUtf8String => BsiiType.Utf8String,
        BsiiType.ArrToken => BsiiType.Token,
        BsiiType.ArrSingle => BsiiType.Single,
        BsiiType.ArrV2s => BsiiType.V2s,
        BsiiType.ArrV3s => BsiiType.V3s,
        BsiiType.ArrV4s => BsiiType.V4s,
        BsiiType.ArrV8s => BsiiType.V8s,
        BsiiType.ArrIdA or BsiiType.ArrIdC or BsiiType.ArrIdE => BsiiType.Id,
        _ => BsiiType.Int32,
    };

    static string FormatValue(int type, string v, uint version)
    {
        switch (type)
        {
            case BsiiType.Utf8String: return QuoteString(v);
            case BsiiType.Token or BsiiType.Ordinal: return v.Length == 0 ? "\"\"" : v;
            case BsiiType.Single: return F(float.Parse(v, CultureInfo.InvariantCulture));
            case BsiiType.V2s or BsiiType.V3s:
                return "(" + string.Join(", ", Floats(v).Select(F)) + ")";
            case BsiiType.V4s:
                {
                    var q = Floats(v);
                    return $"({F(q[0])}; {F(q[1])}, {F(q[2])}, {F(q[3])})";
                }
            case BsiiType.V8s:
                {
                    var x = Floats(v);
                    if (version == 1 || x.Length != 8)
                        return "(" + string.Join(", ", x.Select(F)) + ")";
                    long bias = (long)x[3];
                    float a = x[0] + (((bias & 0xFFF) - 2048) << 9);
                    float c = x[2] + ((((bias >> 12) & 0xFFF) - 2048) << 9);
                    return $"({F(a)}, {F(x[1])}, {F(c)}) ({F(x[4])}; {F(x[5])}, {F(x[6])}, {F(x[7])})";
                }
            default: return v;
        }
    }

    static float[] Floats(string v) =>
        v.Trim('(', ')').Split(',', StringSplitOptions.TrimEntries)
         .Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();

    public static string F(float f)
    {
        if (f == MathF.Truncate(f) && MathF.Abs(f) < 1e7f && !(f == 0 && float.IsNegative(f)))
            return ((int)f).ToString(CultureInfo.InvariantCulture);
        return "&" + BinaryPrimitives.ReadUInt32LittleEndian(BitConverter.GetBytes(f)).ToString("x8");
    }

    public static string QuoteString(string s)
    {
        if (s.Length > 0 && s.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_'))
            return s;
        var sb = new StringBuilder("\"");
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            if (b == '"') sb.Append("\\\"");
            else if (b == '\\') sb.Append("\\\\");
            else if (b < 0x20 || b >= 0x80) sb.Append("\\x").Append(b.ToString("x2"));
            else sb.Append((char)b);
        }
        return sb.Append('"').ToString();
    }
}
