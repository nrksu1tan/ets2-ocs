using System.IO.Compression;
using System.Text;
using TruckLib.HashFs;

namespace Ocs.Core;

// Read-only view of a mod: a zip-packed or HashFS-packed .scs, or an unpacked folder. Paths have no leading slash.
public sealed class ModArchive : IDisposable
{
    readonly string _path;
    readonly ZipArchive? _zip;
    readonly IHashFsReader? _hashfs;

    public string Kind { get; }

    ModArchive(string path, string kind, ZipArchive? zip, IHashFsReader? hashfs)
    {
        _path = path; Kind = kind; _zip = zip; _hashfs = hashfs;
    }

    public static ModArchive Open(string path)
    {
        if (Directory.Exists(path)) return new ModArchive(path, "folder", null, null);
        var head = new byte[2];
        using (var fs = File.OpenRead(path)) fs.ReadExactly(head);
        return head is [(byte)'P', (byte)'K']
            ? new ModArchive(path, "zip", ZipFile.OpenRead(path), null)
            : new ModArchive(path, "hashfs", null, HashFsReader.Open(path));
    }

    public IReadOnlyList<string> Files()
    {
        if (_zip != null) return _zip.Entries.Where(e => !e.FullName.EndsWith('/')).Select(e => e.FullName).ToList();
        if (_hashfs == null)
            return Directory.EnumerateFiles(_path, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(_path, f).Replace('\\', '/')).ToList();
        var list = new List<string>();
        if (_hashfs.EntryExists("/") == EntryType.NotFound) return list;   // packed without directory listings
        void Walk(string dir, int depth)
        {
            if (depth > 30) return;
            DirectoryListing l;
            try { l = _hashfs.GetDirectoryListing(dir, false, false); } catch (Exception) { return; }
            var prefix = dir == "/" ? "" : dir.TrimStart('/') + "/";
            list.AddRange(l.Files.Select(f => prefix + f));
            foreach (var d in l.Subdirectories) Walk("/" + prefix + d.TrimStart('/'), depth + 1);
        }
        Walk("/", 0);
        return list;
    }

    // a text file of the mod; .sii files packed as ScsC are decrypted
    public string? Text(string file)
    {
        var bytes = Bytes(file);
        if (bytes == null) return null;
        try { return Encoding.UTF8.GetString(Ocs.Sii.ScsCrypto.Unwrap(bytes)); }
        catch (Exception e) when (e is InvalidDataException or System.Security.Cryptography.CryptographicException) { return null; }
    }

    public byte[]? Bytes(string file)
    {
        try
        {
            if (_zip != null)
            {
                var e = _zip.Entries.FirstOrDefault(x => x.FullName.Equals(file, StringComparison.OrdinalIgnoreCase));
                if (e == null) return null;
                using var s = e.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
            if (_hashfs == null)
            {
                var f = Path.Combine(_path, file);
                return File.Exists(f) ? File.ReadAllBytes(f) : null;
            }
            var p = "/" + file.TrimStart('/');
            return _hashfs.EntryExists(p) == EntryType.File ? _hashfs.Extract(p)[0] : null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { return null; }
    }

    public void Dispose()
    {
        _zip?.Dispose();
        (_hashfs as IDisposable)?.Dispose();
    }
}
