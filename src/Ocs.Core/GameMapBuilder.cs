namespace Ocs.Core;

// Turns what the map sectors hold into a GameMap. Road pieces between two junctions are joined into one edge and
// thinned out, so the whole of Europe is some tens of thousands of edges instead of a quarter of a million items.
public static class GameMapBuilder
{
    // Points: x,z pairs from node A to node B
    public sealed record Road(ulong Uid, ulong A, ulong B, float[] Points, float Length);
    // a prefab: a crossing, an interchange, a company yard, a ferry terminal. NodePoints: x,z of every node
    public sealed record Junction(ulong Uid, ulong[] Nodes, float[] NodePoints);
    public sealed record City(string Token, float X, float Z, bool Main);
    public sealed record Yard(string Company, string City, ulong Junction, float X, float Z);
    public sealed record Port(string Token, ulong Junction, float X, float Z);
    // Via: x,z pairs the line passes between the two ports
    public sealed record FerryLine(string From, string To, float[] Via);

    public sealed class Parts
    {
        public List<Road> Roads { get; } = [];
        public List<Junction> Junctions { get; } = [];
        public List<City> Cities { get; } = [];
        public List<Yard> Yards { get; } = [];
        public List<Port> Ports { get; } = [];
        public List<FerryLine> Ferries { get; } = [];
        public (float X, float Z) BackdropCentre { get; set; }
        public (float W, float H) BackdropSize { get; set; }

        public void Add(Parts other)
        {
            Roads.AddRange(other.Roads); Junctions.AddRange(other.Junctions); Cities.AddRange(other.Cities);
            Yards.AddRange(other.Yards); Ports.AddRange(other.Ports); Ferries.AddRange(other.Ferries);
        }
    }

    // how far from a yard, a port or a city centre its road may be
    const float YardReach = 600, CityReach = 6000;

    public static GameMap Build(Parts parts, float tolerance = 2.5f)
    {
        // ---- every road piece and junction as a raw graph
        var ids = new Dictionary<ulong, int>();
        var xs = new List<float>();
        var zs = new List<float>();
        int Node(ulong uid, float x, float z)
        {
            if (ids.TryGetValue(uid, out int i)) return i;
            ids[uid] = xs.Count;
            xs.Add(x); zs.Add(z);
            return xs.Count - 1;
        }
        var ea = new List<int>();
        var eb = new List<int>();
        var elen = new List<float>();
        var epts = new List<float[]>();
        void Edge(int a, int b, float[] pts, float len) { ea.Add(a); eb.Add(b); epts.Add(pts); elen.Add(len); }

        var seen = new HashSet<ulong>();
        foreach (var r in parts.Roads)
        {
            if (r.Points.Length < 4 || !seen.Add(r.Uid)) continue;
            int a = Node(r.A, r.Points[0], r.Points[1]), b = Node(r.B, r.Points[^2], r.Points[^1]);
            Edge(a, b, r.Points, r.Length > 0 ? r.Length : Length(r.Points));
        }
        var junctionNode = new Dictionary<ulong, int>();
        foreach (var j in parts.Junctions)
        {
            if (j.Nodes.Length == 0 || !seen.Add(j.Uid)) continue;
            var n = new int[j.Nodes.Length];
            for (int i = 0; i < n.Length; i++) n[i] = Node(j.Nodes[i], j.NodePoints[2 * i], j.NodePoints[2 * i + 1]);
            junctionNode[j.Uid] = n[0];
            if (n.Length == 2)
            {
                float[] p = [xs[n[0]], zs[n[0]], xs[n[1]], zs[n[1]]];
                Edge(n[0], n[1], p, Length(p));
            }
            else if (n.Length > 2)
            {
                // every node of the junction is joined to its middle
                float cx = 0, cz = 0;
                foreach (int k in n) { cx += xs[k]; cz += zs[k]; }
                cx /= n.Length; cz /= n.Length;
                int c = xs.Count;
                xs.Add(cx); zs.Add(cz);
                foreach (int k in n)
                {
                    float[] p = [xs[k], zs[k], cx, cz];
                    Edge(k, c, p, Length(p));
                }
            }
        }

        int rawNodes = xs.Count, rawEdges = ea.Count;
        var keep = new bool[rawNodes];
        foreach (var y in parts.Yards) if (junctionNode.TryGetValue(y.Junction, out int n)) keep[n] = true;
        foreach (var p in parts.Ports) if (junctionNode.TryGetValue(p.Junction, out int n)) keep[n] = true;

        var first = new int[rawNodes + 1];
        for (int e = 0; e < rawEdges; e++) { first[ea[e] + 1]++; first[eb[e] + 1]++; }
        for (int i = 0; i < rawNodes; i++) first[i + 1] += first[i];
        var fill = (int[])first.Clone();
        var adj = new int[rawEdges * 2];
        for (int e = 0; e < rawEdges; e++) { adj[fill[ea[e]]++] = e; adj[fill[eb[e]]++] = e; }
        for (int i = 0; i < rawNodes; i++) if (first[i + 1] - first[i] != 2) keep[i] = true;

        // ---- join the pieces between two kept nodes
        var newId = new int[rawNodes];
        Array.Fill(newId, -1);
        var nx = new List<float>();
        var nz = new List<float>();
        int Kept(int raw)
        {
            if (newId[raw] >= 0) return newId[raw];
            nx.Add(xs[raw]); nz.Add(zs[raw]);
            return newId[raw] = nx.Count - 1;
        }
        var ca = new List<int>();
        var cb = new List<int>();
        var clen = new List<float>();
        var ckind = new List<MapEdgeKind>();
        var cfirst = new List<int> { 0 };
        var cpts = new List<float>();
        void Emit(int a, int b, List<float> pts, float len, MapEdgeKind kind)
        {
            ca.Add(a); cb.Add(b); clen.Add(len); ckind.Add(kind);
            cpts.AddRange(pts);
            cfirst.Add(cpts.Count / 2);
        }

        var visited = new bool[rawEdges];
        var chain = new List<float>();
        void Walk(int start, int e)
        {
            chain.Clear();
            float len = 0;
            int cur = start;
            while (true)
            {
                visited[e] = true;
                bool forward = ea[e] == cur;
                var p = epts[e];
                int count = p.Length / 2;
                for (int k = chain.Count > 0 ? 1 : 0; k < count; k++)
                {
                    int i = forward ? k : count - 1 - k;
                    chain.Add(p[2 * i]); chain.Add(p[2 * i + 1]);
                }
                len += elen[e];
                cur = forward ? eb[e] : ea[e];
                if (keep[cur]) break;
                int e1 = adj[first[cur]], e2 = adj[first[cur] + 1];
                int next = e1 == e ? e2 : e1;
                if (visited[next]) break;
                e = next;
            }
            Emit(Kept(start), Kept(cur), Simplify(chain, tolerance), len, MapEdgeKind.Road);
        }
        for (int n = 0; n < rawNodes; n++)
        {
            if (!keep[n]) continue;
            for (int i = first[n]; i < first[n + 1]; i++)
                if (!visited[adj[i]]) Walk(n, adj[i]);
        }
        // rings with no junction on them
        for (int e = 0; e < rawEdges; e++)
            if (!visited[e]) { keep[ea[e]] = true; Walk(ea[e], e); }

        // ---- the main land: everything a truck can reach from the biggest piece of the network, ferries included
        var ports = new Dictionary<string, int>();
        var loosePorts = new List<Port>();
        foreach (var p in parts.Ports)
        {
            if (junctionNode.TryGetValue(p.Junction, out int n) && newId[n] >= 0) ports.TryAdd(p.Token, newId[n]);
            else loosePorts.Add(p);
        }
        if (loosePorts.Count > 0)
        {
            var all = new Grid(nx, nz, null);
            foreach (var p in loosePorts)
                if (!ports.ContainsKey(p.Token) && all.Nearest(p.X, p.Z, YardReach) is { } n) ports[p.Token] = n;
        }
        var lines = new HashSet<(int, int)>();
        foreach (var f in parts.Ferries)
        {
            if (!ports.TryGetValue(f.From, out int a) || !ports.TryGetValue(f.To, out int b) || a == b) continue;
            if (!lines.Add((Math.Min(a, b), Math.Max(a, b)))) continue;
            var p = new List<float> { nx[a], nz[a] };
            p.AddRange(f.Via);
            p.Add(nx[b]); p.Add(nz[b]);
            Emit(a, b, p, Length(p), MapEdgeKind.Ferry);
        }

        int nodes = nx.Count, edges = ca.Count;
        var parent = new int[nodes];
        for (int i = 0; i < nodes; i++) parent[i] = i;
        int Root(int i)
        {
            while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; }
            return i;
        }
        for (int e = 0; e < edges; e++) parent[Root(ca[e])] = Root(cb[e]);
        var size = new int[nodes];
        for (int i = 0; i < nodes; i++) size[Root(i)]++;
        int main = nodes == 0 ? -1 : Array.IndexOf(size, size.Max());
        var onMain = new bool[nodes];
        for (int i = 0; i < nodes; i++) onMain[i] = Root(i) == main;

        // ---- where routes start and end
        var grid = new Grid(nx, nz, onMain);
        var anchors = new Dictionary<string, int>();
        foreach (var y in parts.Yards)
        {
            int n = junctionNode.TryGetValue(y.Junction, out int raw) && newId[raw] >= 0 && onMain[newId[raw]] ? newId[raw]
                : grid.Nearest(y.X, y.Z, YardReach) ?? -1;
            if (n >= 0) anchors.TryAdd(GameMap.CompanyKey(y.Company, y.City), n);
        }
        var cities = new Dictionary<string, (float X, float Z)>();
        foreach (var g in parts.Cities.GroupBy(c => c.Token))
        {
            var main_ = g.FirstOrDefault(c => c.Main);
            cities[g.Key] = main_ != null ? (main_.X, main_.Z) : (g.Average(c => c.X), g.Average(c => c.Z));
        }
        foreach (var (token, at) in cities)
            if (grid.Nearest(at.X, at.Z, CityReach) is { } n) anchors.TryAdd(token, n);

        return new GameMap(nx.ToArray(), nz.ToArray(), ca.ToArray(), cb.ToArray(), clen.ToArray(), ckind.ToArray(),
            cfirst.ToArray(), cpts.ToArray(), cities, anchors, parts.BackdropCentre, parts.BackdropSize);
    }

    static float Length(IReadOnlyList<float> p)
    {
        float sum = 0;
        for (int i = 2; i < p.Count; i += 2)
            sum += MathF.Sqrt((p[i] - p[i - 2]) * (p[i] - p[i - 2]) + (p[i + 1] - p[i - 1]) * (p[i + 1] - p[i - 1]));
        return sum;
    }

    // Douglas-Peucker: drops the points that are closer than the tolerance to the line through their neighbours
    public static List<float> Simplify(List<float> p, float tolerance)
    {
        int n = p.Count / 2;
        if (n <= 2 || tolerance <= 0) return [.. p];
        var keep = new bool[n];
        keep[0] = keep[n - 1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, n - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            float ax = p[2 * a], az = p[2 * a + 1], dx = p[2 * b] - ax, dz = p[2 * b + 1] - az;
            float len2 = dx * dx + dz * dz, worst = -1;
            int at = -1;
            for (int i = a + 1; i < b; i++)
            {
                float px = p[2 * i] - ax, pz = p[2 * i + 1] - az;
                float t = len2 <= 0 ? 0 : Math.Clamp((px * dx + pz * dz) / len2, 0, 1);
                float ex = px - t * dx, ez = pz - t * dz, d = ex * ex + ez * ez;
                if (d > worst) { worst = d; at = i; }
            }
            if (at < 0 || worst <= tolerance * tolerance) continue;
            keep[at] = true;
            stack.Push((a, at));
            stack.Push((at, b));
        }
        var res = new List<float>();
        for (int i = 0; i < n; i++)
            if (keep[i]) { res.Add(p[2 * i]); res.Add(p[2 * i + 1]); }
        return res;
    }

    // nodes by square cell, to find the one nearest to a point
    sealed class Grid
    {
        const float Cell = 500;
        readonly Dictionary<(int, int), List<int>> _cells = [];
        readonly List<float> _x, _z;

        public Grid(List<float> x, List<float> z, bool[]? only)
        {
            _x = x; _z = z;
            for (int i = 0; i < x.Count; i++)
            {
                if (only != null && !only[i]) continue;
                var key = ((int)MathF.Floor(x[i] / Cell), (int)MathF.Floor(z[i] / Cell));
                if (!_cells.TryGetValue(key, out var l)) _cells[key] = l = [];
                l.Add(i);
            }
        }

        public int? Nearest(float x, float z, float reach)
        {
            int cx = (int)MathF.Floor(x / Cell), cz = (int)MathF.Floor(z / Cell), rings = (int)MathF.Ceiling(reach / Cell);
            int best = -1;
            float bestD = reach * reach;
            for (int r = 0; r <= rings; r++)
            {
                // a node in ring r is at least (r - 1) cells away
                if (best >= 0 && (r - 1) * Cell * ((r - 1) * Cell) > bestD) break;
                for (int i = cx - r; i <= cx + r; i++)
                    for (int j = cz - r; j <= cz + r; j++)
                    {
                        if (Math.Max(Math.Abs(i - cx), Math.Abs(j - cz)) != r || !_cells.TryGetValue((i, j), out var l)) continue;
                        foreach (int n in l)
                        {
                            float d = (_x[n] - x) * (_x[n] - x) + (_z[n] - z) * (_z[n] - z);
                            if (d <= bestD) { bestD = d; best = n; }
                        }
                    }
            }
            return best >= 0 ? best : null;
        }
    }
}
