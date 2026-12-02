using System.Runtime.InteropServices;

namespace Ocs.Core;

public enum MapEdgeKind : byte { Road = 0, Ferry = 1 }

// A way over the map: x,z pairs in game units and the length run up to each point.
public sealed class MapRoute
{
    readonly float[] _cum;

    public float[] Points { get; }
    public float Length => _cum[^1];
    public int Count => _cum.Length;
    // where the route goes by ferry or train: index of the first point of each such stretch and of the point after it
    public IReadOnlyList<(int From, int To)> Ferries { get; }

    public MapRoute(float[] points, IReadOnlyList<(int From, int To)>? ferries = null)
    {
        if (points.Length < 2 || points.Length % 2 != 0) throw new ArgumentException("a route needs at least one point", nameof(points));
        Points = points;
        Ferries = ferries ?? [];
        _cum = new float[points.Length / 2];
        for (int i = 1; i < _cum.Length; i++)
            _cum[i] = _cum[i - 1] + MathF.Sqrt(Sq(points[2 * i] - points[2 * i - 2]) + Sq(points[2 * i + 1] - points[2 * i - 1]));
    }

    static float Sq(float v) => v * v;

    // the point at a share of the length, and the index of the last route point behind it
    public (float X, float Z, int Index) At(double share)
    {
        float want = (float)(Math.Clamp(share, 0, 1) * Length);
        int lo = 0, hi = _cum.Length - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (_cum[mid] <= want) lo = mid; else hi = mid;
        }
        if (hi == lo) return (Points[2 * lo], Points[2 * lo + 1], lo);
        float seg = _cum[hi] - _cum[lo], t = seg <= 0 ? 0 : (want - _cum[lo]) / seg;
        return (Points[2 * lo] + (Points[2 * hi] - Points[2 * lo]) * t, Points[2 * lo + 1] + (Points[2 * hi + 1] - Points[2 * lo + 1]) * t, lo);
    }
}

// The game's own map, read from the map sectors in the game's archives (see GameMapReader): the road network as a graph
// of junctions, the cities, the company yards and the ferry lines. Coordinates are the game's: x grows east, z south.
public sealed class GameMap
{
    public const int FormatVersion = 4;
    static readonly byte[] Magic = "OCSMAP"u8.ToArray();

    public float[] NodeX { get; }
    public float[] NodeZ { get; }
    public int[] EdgeA { get; }
    public int[] EdgeB { get; }
    public float[] EdgeLength { get; }
    public MapEdgeKind[] EdgeKind { get; }
    // points of edge i, both ends included: Points[2 * EdgeFirst[i]] .. Points[2 * EdgeFirst[i + 1]]
    public int[] EdgeFirst { get; }
    public float[] Points { get; }
    public IReadOnlyDictionary<string, (float X, float Z)> Cities { get; }
    // "company.city" and city token -> node the routes start and end at
    public IReadOnlyDictionary<string, int> Anchors { get; }
    // the map picture of the game's UI: its centre and size in game units
    public (float X, float Z) BackdropCentre { get; }
    public (float W, float H) BackdropSize { get; }

    public int NodeCount => NodeX.Length;
    public int EdgeCount => EdgeA.Length;

    int[]? _adjFirst, _adjEdge;
    float[]? _box;
    readonly Dictionary<(int, int, bool), MapRoute?> _routes = [];

    public GameMap(float[] nodeX, float[] nodeZ, int[] edgeA, int[] edgeB, float[] edgeLength, MapEdgeKind[] edgeKind,
        int[] edgeFirst, float[] points, IReadOnlyDictionary<string, (float X, float Z)> cities, IReadOnlyDictionary<string, int> anchors,
        (float X, float Z) backdropCentre, (float W, float H) backdropSize)
    {
        NodeX = nodeX; NodeZ = nodeZ; EdgeA = edgeA; EdgeB = edgeB; EdgeLength = edgeLength; EdgeKind = edgeKind;
        EdgeFirst = edgeFirst; Points = points; Cities = cities; Anchors = anchors;
        BackdropCentre = backdropCentre; BackdropSize = backdropSize;
    }

    public static string CompanyKey(string company, string city) => company + "." + city;

    // min x, min z, max x, max z of every edge
    public float[] EdgeBoxes
    {
        get
        {
            if (_box != null) return _box;
            var box = new float[EdgeCount * 4];
            for (int e = 0; e < EdgeCount; e++)
            {
                float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
                for (int i = EdgeFirst[e]; i < EdgeFirst[e + 1]; i++)
                {
                    float x = Points[2 * i], z = Points[2 * i + 1];
                    if (x < x0) x0 = x; if (x > x1) x1 = x;
                    if (z < z0) z0 = z; if (z > z1) z1 = z;
                }
                box[4 * e] = x0; box[4 * e + 1] = z0; box[4 * e + 2] = x1; box[4 * e + 3] = z1;
            }
            return _box = box;
        }
    }

    void BuildAdjacency()
    {
        if (_adjFirst != null) return;
        var first = new int[NodeCount + 1];
        for (int e = 0; e < EdgeCount; e++) { first[EdgeA[e] + 1]++; first[EdgeB[e] + 1]++; }
        for (int i = 0; i < NodeCount; i++) first[i + 1] += first[i];
        var fill = (int[])first.Clone();
        var adj = new int[EdgeCount * 2];
        for (int e = 0; e < EdgeCount; e++) { adj[fill[EdgeA[e]]++] = e; adj[fill[EdgeB[e]]++] = e; }
        _adjEdge = adj;
        _adjFirst = first;
    }

    // The way by road from one place to another; a place is a "company.city" key or a city token, whichever the map
    // knows. Ferries are taken only when asked for, or when there is no way without them. Null: no way.
    public MapRoute? Route(string? fromCompany, string fromCity, string? toCompany, string toCity, bool ferries)
    {
        int a = Anchor(fromCompany, fromCity), b = Anchor(toCompany, toCity);
        if (a < 0 || b < 0) return null;
        lock (_routes)
        {
            if (_routes.TryGetValue((a, b, ferries), out var hit)) return hit;
            var route = Find(a, b, ferries) ?? (ferries ? null : Find(a, b, true));
            return _routes[(a, b, ferries)] = route;
        }
    }

    int Anchor(string? company, string city) =>
        company != null && Anchors.TryGetValue(company, out var n) ? n : Anchors.TryGetValue(city, out n) ? n : -1;

    // A* over the junction graph; the straight distance never overestimates the road
    MapRoute? Find(int from, int to, bool ferries)
    {
        BuildAdjacency();
        if (from == to) return new MapRoute([NodeX[from], NodeZ[from], NodeX[from], NodeZ[from]]);
        var dist = new float[NodeCount];
        Array.Fill(dist, float.PositiveInfinity);
        var via = new int[NodeCount];
        Array.Fill(via, -1);
        var done = new bool[NodeCount];
        var queue = new PriorityQueue<int, float>();
        float tx = NodeX[to], tz = NodeZ[to];
        float Ahead(int n) => MathF.Sqrt((NodeX[n] - tx) * (NodeX[n] - tx) + (NodeZ[n] - tz) * (NodeZ[n] - tz));
        dist[from] = 0;
        queue.Enqueue(from, Ahead(from));
        while (queue.TryDequeue(out int n, out _))
        {
            if (done[n]) continue;
            done[n] = true;
            if (n == to) break;
            for (int i = _adjFirst![n]; i < _adjFirst[n + 1]; i++)
            {
                int e = _adjEdge![i];
                if (!ferries && EdgeKind[e] == MapEdgeKind.Ferry) continue;
                int m = EdgeA[e] == n ? EdgeB[e] : EdgeA[e];
                float d = dist[n] + EdgeLength[e];
                if (d >= dist[m]) continue;
                dist[m] = d;
                via[m] = e;
                queue.Enqueue(m, d + Ahead(m));
            }
        }
        if (via[to] < 0) return null;

        var edges = new List<int>();
        for (int n = to; n != from;)
        {
            int e = via[n];
            edges.Add(e);
            n = EdgeA[e] == n ? EdgeB[e] : EdgeA[e];
        }
        edges.Reverse();
        var pts = new List<float>();
        var boats = new List<(int, int)>();
        int at = from;
        foreach (int e in edges)
        {
            int f = EdgeFirst[e], l = EdgeFirst[e + 1] - 1;
            bool forward = EdgeA[e] == at;
            int start = pts.Count == 0 ? 0 : pts.Count / 2 - 1;
            for (int k = 0; k <= l - f; k++)
            {
                int i = forward ? f + k : l - k;
                if (k == 0 && pts.Count > 0) continue;
                pts.Add(Points[2 * i]); pts.Add(Points[2 * i + 1]);
            }
            if (EdgeKind[e] == MapEdgeKind.Ferry) boats.Add((start, pts.Count / 2 - 1));
            at = forward ? EdgeB[e] : EdgeA[e];
        }
        return new MapRoute(pts.ToArray(), boats);
    }

    public void Save(string path)
    {
        var tmp = path + ".tmp";
        using (var w = new BinaryWriter(File.Create(tmp)))
        {
            w.Write(Magic);
            w.Write(FormatVersion);
            Put(w, NodeX); Put(w, NodeZ); Put(w, EdgeA); Put(w, EdgeB); Put(w, EdgeLength);
            w.Write(EdgeKind.Length); w.Write(MemoryMarshal.AsBytes(EdgeKind.AsSpan()));
            Put(w, EdgeFirst); Put(w, Points);
            w.Write(Cities.Count);
            foreach (var (k, v) in Cities) { w.Write(k); w.Write(v.X); w.Write(v.Z); }
            w.Write(Anchors.Count);
            foreach (var (k, v) in Anchors) { w.Write(k); w.Write(v); }
            w.Write(BackdropCentre.X); w.Write(BackdropCentre.Z); w.Write(BackdropSize.W); w.Write(BackdropSize.H);
        }
        File.Move(tmp, path, true);
    }

    // null: not a map file of this version, or a damaged one
    public static GameMap? TryLoad(string path)
    {
        try
        {
            using var r = new BinaryReader(File.OpenRead(path));
            if (!r.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic) || r.ReadInt32() != FormatVersion) return null;
            var nodeX = Get<float>(r); var nodeZ = Get<float>(r);
            var edgeA = Get<int>(r); var edgeB = Get<int>(r); var len = Get<float>(r);
            var kind = MemoryMarshal.Cast<byte, MapEdgeKind>(r.ReadBytes(r.ReadInt32())).ToArray();
            var first = Get<int>(r); var points = Get<float>(r);
            var cities = new Dictionary<string, (float, float)>();
            for (int n = r.ReadInt32(); n > 0; n--) cities[r.ReadString()] = (r.ReadSingle(), r.ReadSingle());
            var anchors = new Dictionary<string, int>();
            for (int n = r.ReadInt32(); n > 0; n--) anchors[r.ReadString()] = r.ReadInt32();
            var centre = (r.ReadSingle(), r.ReadSingle());
            var size = (r.ReadSingle(), r.ReadSingle());
            if (nodeX.Length != nodeZ.Length || edgeA.Length != edgeB.Length || edgeA.Length != len.Length || edgeA.Length != kind.Length
                || first.Length != edgeA.Length + 1 || first[0] != 0 || first[^1] * 2 != points.Length
                || Enumerable.Range(0, edgeA.Length).Any(e => first[e + 1] - first[e] < 2)
                || edgeA.Any(n => (uint)n >= (uint)nodeX.Length) || edgeB.Any(n => (uint)n >= (uint)nodeX.Length)
                || anchors.Values.Any(n => (uint)n >= (uint)nodeX.Length)) return null;
            return new GameMap(nodeX, nodeZ, edgeA, edgeB, len, kind, first, points, cities, anchors, centre, size);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException) { return null; }
    }

    static void Put<T>(BinaryWriter w, T[] a) where T : unmanaged
    {
        w.Write(a.Length);
        w.Write(MemoryMarshal.AsBytes(a.AsSpan()));
    }

    static T[] Get<T>(BinaryReader r) where T : unmanaged
    {
        int n = r.ReadInt32();
        if (n < 0 || n > 50_000_000) throw new InvalidDataException();
        var a = new T[n];
        r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(a.AsSpan()));
        return a;
    }
}
