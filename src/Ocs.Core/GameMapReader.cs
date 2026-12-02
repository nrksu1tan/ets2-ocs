using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TruckLib;
using TruckLib.HashFs;
using TruckLib.ScsMap;

namespace Ocs.Core;

// Reads the game's map out of its archives: base_map.scs and every map DLC that is installed. The first read takes
// a while (a thousand sectors), so the result is kept next to the other caches until the game's files change.
public static class GameMapReader
{
    const string MapFile = "/map/europe.mbd", SectorDir = "/map/europe";
    // the map is 1:19 outside the cities; the game's own files give the map picture's size in real kilometres
    const float MetresPerUnit = 19f;

    // changes when the game's archives do
    public static string Stamp(string gameDir)
    {
        var archives = Directory.GetFiles(gameDir, "*.scs").Select(f => new FileInfo(f)).ToList();
        long stamp = archives.Sum(f => f.Length) ^ archives.Max(f => f.LastWriteTimeUtc.Ticks) ^ archives.Count;
        return stamp.ToString("x");
    }

    public static string CachePath(string gameDir, string cacheDir) =>
        Path.Combine(cacheDir, $"map{GameMap.FormatVersion}-{Stamp(gameDir)}.bin");

    // null: the game is not installed here. progress: sectors read, sectors in all.
    public static GameMap? LoadOrRead(string? gameDir = null, string? cacheDir = null, Action<int, int>? progress = null,
        CancellationToken cancel = default)
    {
        gameDir ??= GameDefs.FindGameDir();
        if (gameDir == null) return null;
        cacheDir ??= Path.GetDirectoryName(Store.DefaultPath)!;
        var cache = CachePath(gameDir, cacheDir);
        if (File.Exists(cache) && GameMap.TryLoad(cache) is { } cached) return cached;

        var map = GameMapBuilder.Build(Read(gameDir, progress, cancel));
        if (map.EdgeCount == 0) return null;
        try
        {
            Directory.CreateDirectory(cacheDir);
            foreach (var old in Directory.GetFiles(cacheDir, "map*-*.bin")) File.Delete(old);
            map.Save(cache);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return map;
    }

    public static IReadOnlyList<string> MapArchives(string gameDir)
    {
        var list = new List<string>();
        foreach (var scs in Directory.GetFiles(gameDir, "*.scs").OrderBy(f => Path.GetFileName(f) == "base_map.scs" ? 0 : 1).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using var r = HashFsReader.Open(scs);
                if (r.EntryExists(SectorDir) != EntryType.NotFound) list.Add(scs);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException) { }
        }
        return list;
    }

    public static GameMapBuilder.Parts Read(string gameDir, Action<int, int>? progress = null, CancellationToken cancel = default)
    {
        var archives = MapArchives(gameDir);
        var all = new GameMapBuilder.Parts();
        if (archives.Count == 0) return all;

        List<SectorCoordinate> sectors;
        using (var fs = new Layers(archives))
            sectors = fs.GetFiles(SectorDir).Where(f => f.EndsWith(".base", StringComparison.OrdinalIgnoreCase))
                .Select(Sector.SectorCoordsFromSectorFilePath).Distinct().ToList();

        // a few sectors per read keeps the memory low: the whole map at once is several gigabytes
        const int perRead = 4;
        var batches = sectors.Chunk(perRead).ToList();
        int done = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 3), CancellationToken = cancel };
        Parallel.ForEach(batches, options,
            () => (Fs: new Layers(archives), Parts: new GameMapBuilder.Parts()),
            (batch, _, local) =>
            {
                try { ReadSectors(local.Fs, batch, local.Parts); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // one sector the reader does not understand must not cost the whole map
                    foreach (var one in batch)
                        try { ReadSectors(local.Fs, [one], local.Parts); } catch (Exception x) when (x is not OperationCanceledException) { }
                }
                progress?.Invoke(Math.Min(sectors.Count, Interlocked.Add(ref done, batch.Length)), sectors.Count);
                return local;
            },
            local =>
            {
                local.Fs.Dispose();
                lock (all) all.Add(local.Parts);
            });

        ReadDefs(gameDir, archives, all);
        return all;
    }

    static void ReadSectors(IFileSystem fs, IList<SectorCoordinate> sectors, GameMapBuilder.Parts into)
    {
        var map = Map.Open(MapFile, fs, sectors);
        foreach (var item in map.MapItems.Values)
            switch (item)
            {
                case Road r when r.ShowInUiMap && !r.Secret && r.Node is Node a && r.ForwardNode is Node b:
                    into.Roads.Add(new(r.Uid, a.Uid, b.Uid, Curve(a, b, r.Length), r.Length));
                    break;
                case Prefab p when p.ShowInUiMap && !p.Secret && p.Nodes.All(n => n is Node):
                    var pts = new float[p.Nodes.Count * 2];
                    for (int i = 0; i < p.Nodes.Count; i++) { pts[2 * i] = p.Nodes[i].Position.X; pts[2 * i + 1] = p.Nodes[i].Position.Z; }
                    into.Junctions.Add(new(p.Uid, p.Nodes.Select(n => ((Node)n).Uid).ToArray(), pts));
                    break;
                case CityArea c:
                    into.Cities.Add(new(c.Name.ToString(), c.Node.Position.X, c.Node.Position.Z, c.ShowInUi));
                    break;
                case Company c:
                    into.Yards.Add(new(c.CompanyName.ToString(), c.CityName.ToString(), (c.Prefab as IMapObject)?.Uid ?? 0, c.Node.Position.X, c.Node.Position.Z));
                    break;
                case Ferry f:
                    into.Ports.Add(new(f.Port.ToString(), (f.Prefab as IMapObject)?.Uid ?? 0, f.Node.Position.X, f.Node.Position.Z));
                    break;
            }
    }

    // a road item is a spline between its two nodes
    static float[] Curve(Node a, Node b, float length)
    {
        int steps = Math.Clamp((int)MathF.Ceiling(length / 30f), 1, 16);
        var pts = new float[(steps + 1) * 2];
        pts[0] = a.Position.X; pts[1] = a.Position.Z;
        for (int i = 1; i < steps; i++)
        {
            var p = HermiteSpline.InterpolatePolyline(a, b, i / (float)steps, length);
            pts[2 * i] = p.X; pts[2 * i + 1] = p.Z;
        }
        pts[^2] = b.Position.X; pts[^1] = b.Position.Z;
        return pts;
    }

    static readonly Regex Connection = new(@"ferry_connection\s*:\s*conn\.(\w+)\.(\w+)");
    static readonly Regex ConnectionPoint = new(@"connection_positions\[\d*\]\s*:\s*\(\s*([-\d.]+)\s*,\s*[-\d.]+\s*,\s*([-\d.]+)\s*\)");
    static readonly Regex Pair = new(@"\(\s*([-\d.eE+]+)\s*,\s*([-\d.eE+]+)\s*\)");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static void ReadDefs(string gameDir, IReadOnlyList<string> archives, GameMapBuilder.Parts into)
    {
        var def = Path.Combine(gameDir, "def.scs");
        foreach (var scs in archives.Prepend(def).Where(File.Exists))
        {
            try
            {
                using var r = HashFsReader.Open(scs);
                if (Path.GetFileName(scs) == "def.scs" && Text(r, "/def/map_data.sii") is { } data) ReadBackdrop(data, into);
                const string dir = "/def/ferry/connection";
                if (r.EntryExists(dir) == EntryType.NotFound) continue;
                foreach (var f in r.GetDirectoryListing(dir, false, false).Files)
                    if (Text(r, dir + "/" + f) is { } text && ParseFerry(text) is { } line) into.Ferries.Add(line);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException) { }
        }
    }

    public static GameMapBuilder.FerryLine? ParseFerry(string text)
    {
        var m = Connection.Match(text);
        if (!m.Success) return null;
        // the line's waypoints are fixed-point: 1/256 of a game unit
        var via = new List<float>();
        foreach (Match p in ConnectionPoint.Matches(text))
        {
            via.Add(float.Parse(p.Groups[1].Value, Inv) / 256f);
            via.Add(float.Parse(p.Groups[2].Value, Inv) / 256f);
        }
        return new(m.Groups[1].Value, m.Groups[2].Value, via.ToArray());
    }

    public static void ReadBackdrop(string mapData, GameMapBuilder.Parts into)
    {
        (float, float)? Value(string attr)
        {
            var line = Regex.Match(mapData, @"(?m)^\s*" + attr + @"\s*:\s*(.+)$");
            var m = line.Success ? Pair.Match(line.Groups[1].Value) : Match.Empty;
            return m.Success ? (float.Parse(m.Groups[1].Value, Inv), float.Parse(m.Groups[2].Value, Inv)) : null;
        }
        if (Value("ui_map_center") is not { } centre || Value("ui_map_size") is not { } km) return;
        into.BackdropCentre = centre;
        into.BackdropSize = (km.Item1 * 1000f / MetresPerUnit, km.Item2 * 1000f / MetresPerUnit);
    }

    static string? Text(IHashFsReader r, string path)
    {
        if (r.EntryExists(path) == EntryType.NotFound) return null;
        try { return Encoding.UTF8.GetString(r.Extract(path)[0]); } catch (Exception e) when (e is IOException or InvalidDataException) { return null; }
    }

    // Several archives as one file system, later ones on top. A reader is not safe to share between threads,
    // so every worker opens its own.
    sealed class Layers : IFileSystem, IDisposable
    {
        readonly List<IHashFsReader> _readers = [];
        readonly Dictionary<string, IList<string>> _lists = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, IHashFsReader?> _owner = new(StringComparer.OrdinalIgnoreCase);

        public Layers(IEnumerable<string> archives)
        {
            foreach (var a in archives) _readers.Add(HashFsReader.Open(a));
        }

        public char DirectorySeparator => '/';

        IHashFsReader? Owner(string path)
        {
            if (_owner.TryGetValue(path, out var hit)) return hit;
            IHashFsReader? found = null;
            for (int i = _readers.Count - 1; i >= 0 && found == null; i--)
                if (_readers[i].EntryExists(path) == EntryType.File) found = _readers[i];
            return _owner[path] = found;
        }

        IHashFsReader Need(string path) => Owner(path) ?? throw new FileNotFoundException(path);

        public bool FileExists(string path) => Owner(path) != null;
        public bool DirectoryExists(string path) => _readers.Any(r => r.EntryExists(path) == EntryType.Directory);

        public IList<string> GetFiles(string path)
        {
            if (_lists.TryGetValue(path, out var hit)) return hit;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in _readers)
            {
                if (r.EntryExists(path) != EntryType.Directory) continue;
                foreach (var f in r.GetFiles(path))
                {
                    names.Add(f);
                    _owner[f] = r;
                }
            }
            return _lists[path] = names.ToList();
        }

        public string GetParent(string path) => _readers[0].GetParent(path);
        public Stream Open(string path) => Need(path).Open(path);
        public byte[] ReadAllBytes(string path) => Need(path).ReadAllBytes(path);
        public string ReadAllText(string path) => Need(path).ReadAllText(path);
        public string ReadAllText(string path, Encoding encoding) => Need(path).ReadAllText(path, encoding);

        public void Dispose()
        {
            foreach (var r in _readers) r.Dispose();
        }
    }
}
