using System.IO.Compression;
using System.Security.Cryptography;

namespace Ocs.Sii;

public enum SiiSignature : uint
{
    PlainText = 0x4E696953,
    Encrypted = 0x43736353,
    Binary = 0x49495342,
    Unknown = 0,
}

public static class ScsCrypto
{
    // the same key every SII decryptor uses (SII_Decrypt, decrypt_truck)
    static readonly byte[] Key =
    [
        0x2a, 0x5f, 0xcb, 0x17, 0x91, 0xd2, 0x2f, 0xb6, 0x02, 0x45, 0xb3, 0xd8, 0x36, 0x9e, 0xd0, 0xb2,
        0xc2, 0x73, 0x71, 0x56, 0x3f, 0xbf, 0x1f, 0x3c, 0x9e, 0xdf, 0x6b, 0x11, 0x82, 0x5a, 0x5d, 0x0a,
    ];

    public static SiiSignature Detect(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4) return SiiSignature.Unknown;
        uint sig = BitConverter.ToUInt32(data[..4]);
        return Enum.IsDefined(typeof(SiiSignature), sig) ? (SiiSignature)sig : SiiSignature.Unknown;
    }

    public static byte[] Unwrap(byte[] file)
    {
        if (Detect(file) != SiiSignature.Encrypted) return file;
        const int headerLen = 4 + 32 + 16 + 4;
        if (file.Length < headerLen + 16) throw new InvalidDataException("ScsC file too short");
        var iv = file.AsSpan(36, 16).ToArray();
        uint size = BitConverter.ToUInt32(file, 52);
        using var aes = Aes.Create();
        aes.Key = Key;
        var compressed = aes.DecryptCbc(file.AsSpan(headerLen), iv, PaddingMode.PKCS7);
        using var z = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var ms = new MemoryStream((int)size);
        z.CopyTo(ms);
        var payload = ms.ToArray();
        if (payload.Length != size)
            throw new InvalidDataException($"ScsC size mismatch: header {size}, got {payload.Length}");
        return payload;
    }
}
