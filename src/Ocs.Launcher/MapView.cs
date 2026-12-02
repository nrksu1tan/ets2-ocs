using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Ocs.Core;
using static Ocs.Core.Loc;

namespace Ocs.Launcher;

// Color / Dashed: the driver's own colour and line. FromYard / ToYard: "company.city", the yards the job runs between;
// Ferry: the job's way includes a ferry or a train
sealed record MapTruck(string Id, string Title, Color Color, string State, string City, string Garage,
    string? From, string? To, JobSchedule? Schedule, string? Cargo, DateTime? Eta,
    string? FromYard = null, string? ToYard = null, bool Ferry = false, bool Dashed = false);

// Map of the company. With the game's map at hand (World) it is the game's own: its map picture, its roads, and every
// job drawn along the roads the truck takes. Without it, a schematic one: cities at their real positions and straight
// lines. Trucks move along their job's schedule every second; rest stops keep the truck in place.
sealed class MapView : Control
{
    // the schematic map is laid out in the same units as the game's: a degree of latitude at the game's 1:19
    const float UnitsPerDegree = 5850f;
    const float MaxScale = 1.5f, MinSpan = 24000f;
    static readonly float Kx = MathF.Cos(50 * MathF.PI / 180);

    sealed record View(int W, int H, float Scale, float Cx, float Cy);

    IReadOnlyList<MapTruck> _trucks = [];
    IReadOnlyList<string> _cities = [];
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    readonly ToolTip _tip = new() { InitialDelay = 0, ReshowDelay = 0, AutoPopDelay = 30000 };
    readonly List<(string Id, PointF At)> _drawn = [];
    // the drivers in the legend, to point at and click
    readonly List<(Rectangle At, string Id)> _chips = [];
    int _legendBottom = 34;
    readonly Dictionary<(string, string, string?, string?, bool), MapRoute?> _routes = [];
    string? _hoverKey;

    GameMap? _world;
    Image? _backdrop;
    // pixels per unit, and the point of the map in the middle of the control
    float _scale;
    PointF _centre;
    bool _auto = true;
    Point? _pressed;
    PointF _pressedCentre;
    bool _dragged;

    // the picture and the roads are drawn off the UI thread into a bitmap; the trucks go on top of it every second
    Bitmap? _base;
    View? _baseView, _wanted, _failed;
    bool _rendering;
    int _generation;

    public IReadOnlyList<MapTruck> Trucks { get => _trucks; set { _trucks = value; Invalidate(); } }
    public IReadOnlyList<string> Cities { get => _cities; set { _cities = value; Invalidate(); } }
    public Func<string, string> CityName { get; set; } = s => s;
    // the game minute the map shows; null while the game is running
    public Func<double?> VirtualNow { get; set; } = () => null;
    public string? Message { get; set; }
    // what is going on with the game's map while it is not there: being read, or could not be read
    public string? Status { get; set; }
    public string? SelectedId { get; set; }
    public event Action<string>? TruckClicked;

    public MapView()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.Selectable, true);
        BackColor = Theme.MapBack;
        _timer.Tick += (_, _) => { if (Visible && _trucks.Count > 0 && VirtualNow() != null) Invalidate(); };
        _timer.Start();
    }

    // the game's map and its map picture; the picture is used from now on by this control only
    public void SetWorld(GameMap? world, Image? backdrop)
    {
        _world = world;
        _backdrop = backdrop;
        _generation++;
        _routes.Clear();
        _base?.Dispose();
        _base = null;
        _baseView = _wanted = _failed = null;
        _auto = true;
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _tip.Dispose(); _base?.Dispose(); }
        base.Dispose(disposing);
    }

    // ---- where things are ----

    PointF? Place(string? city)
    {
        if (city == null) return null;
        if (_world != null) return _world.Cities.TryGetValue(city, out var c) ? new PointF(c.X, c.Z) : null;
        return CityCoords.TryGet(city, out var g) ? Schematic(g.Lat, g.Lon) : null;
    }

    static PointF Schematic(double lat, double lon) => new((float)(lon * Kx * UnitsPerDegree), (float)(-lat * UnitsPerDegree));

    IEnumerable<string> Known() => _world != null ? _world.Cities.Keys : _cities.Where(c => CityCoords.TryGet(c, out _));

    PointF Project(PointF p) => new((p.X - _centre.X) * _scale + Width / 2f, (p.Y - _centre.Y) * _scale + Height / 2f);
    PointF Unproject(Point p) => new(_centre.X + (p.X - Width / 2f) / _scale, _centre.Y + (p.Y - Height / 2f) / _scale);

    MapRoute? Straight(MapTruck t) => Place(t.From) is { } a && Place(t.To) is { } b ? new MapRoute([a.X, a.Y, b.X, b.Y]) : null;

    // The way of the truck's job. Finding a way over the whole map takes a moment, so a paint only finds a few:
    // the others are straight lines until the next one.
    MapRoute? RouteOf(MapTruck t, Stopwatch? budget, ref bool pending)
    {
        if (t.From == null || t.To == null) return null;
        var key = (t.From, t.To, t.FromYard, t.ToYard, t.Ferry);
        if (_routes.TryGetValue(key, out var route)) return route;
        if (_world != null)
        {
            if (budget == null || budget.ElapsedMilliseconds > 40) { pending = true; return Straight(t); }
            route = _world.Route(t.FromYard, t.From, t.ToYard, t.To, t.Ferry);
        }
        return _routes[key] = route ?? Straight(t);
    }

    PointF? Where(MapTruck t, double? now, MapRoute? route)
    {
        if (now is { } v && t.Schedule is { } s && route != null)
        {
            var p = route.At(s.RouteProgress(v));
            return Project(new PointF(p.X, p.Z));
        }
        return Place(t.City) is { } c ? Project(c) : null;
    }

    // the whole of the map: what the view may not leave and may not shrink below
    RectangleF Extent()
    {
        if (_world is { BackdropSize.W: > 0 } w)
            return new RectangleF(w.BackdropCentre.X - w.BackdropSize.W / 2, w.BackdropCentre.Z - w.BackdropSize.H / 2, w.BackdropSize.W, w.BackdropSize.H);
        var pts = Known().Select(c => Place(c)!.Value).ToList();
        if (pts.Count == 0) return RectangleF.Empty;
        var r = RectangleF.FromLTRB(pts.Min(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.X), pts.Max(p => p.Y));
        r.Inflate(Math.Max(r.Width, MinSpan) * 0.25f, Math.Max(r.Height, MinSpan) * 0.25f);
        return r;
    }

    float MinScale()
    {
        var e = Extent();
        return e.IsEmpty ? 0.0005f : Math.Min(MaxScale, 0.9f * Math.Min(Width / e.Width, Height / e.Height));
    }

    // the company in full view: its trucks, garages and the ways of the jobs; with no trucks, every city
    void Fit(IReadOnlyList<MapRoute?> routes)
    {
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        void Add(float x, float y) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
        for (int i = 0; i < _trucks.Count; i++)
        {
            var t = _trucks[i];
            foreach (var c in new[] { t.City, t.Garage, t.From, t.To })
                if (Place(c) is { } p) Add(p.X, p.Y);
            if (routes[i] is { } r)
                for (int k = 0; k < r.Count; k++) Add(r.Points[2 * k], r.Points[2 * k + 1]);
        }
        if (x0 > x1)
            foreach (var c in Known()) { var p = Place(c)!.Value; Add(p.X, p.Y); }
        if (x0 > x1) { _scale = 0; return; }
        const int side = 60, bottom = 56;
        int top = _legendBottom + 30;
        float w = Math.Max(x1 - x0, MinSpan), h = Math.Max(y1 - y0, MinSpan);
        float aw = Width - 2 * side, ah = Height - top - bottom;
        if (aw < 50 || ah < 50) { _scale = 0; return; }
        _scale = Math.Clamp(Math.Min(aw / w, ah / h), MinScale(), MaxScale);
        _centre = new PointF((x0 + x1) / 2, (y0 + y1) / 2 - (top - bottom) / 2f / _scale);
    }

    // ---- the game's map: picture and roads, drawn in the background ----

    void Want(View view)
    {
        _wanted = view;
        if (!_rendering) StartRender();
    }

    void StartRender()
    {
        if (_wanted is not { } view || view == _failed || _world is not { } world || !IsHandleCreated) return;
        _rendering = true;
        int generation = _generation;
        var backdrop = _backdrop;
        Task.Run(() =>
        {
            Bitmap? bmp = null;
            try { bmp = RenderBase(world, backdrop, view); } catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException) { }
            try { BeginInvoke(() => Rendered(bmp, view, generation)); }
            catch (InvalidOperationException) { bmp?.Dispose(); }
        });
    }

    void Rendered(Bitmap? bmp, View view, int generation)
    {
        _rendering = false;
        if (bmp == null) _failed = view;
        else if (generation != _generation) bmp.Dispose();
        else
        {
            _base?.Dispose();
            _base = bmp;
            _baseView = view;
            Invalidate();
        }
        if (_wanted != _baseView) StartRender();
    }

    static Bitmap RenderBase(GameMap map, Image? backdrop, View v)
    {
        var bmp = new Bitmap(v.W, v.H, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Theme.MapBack);
        float left = v.Cx - v.W / 2f / v.Scale, top = v.Cy - v.H / 2f / v.Scale;
        float right = left + v.W / v.Scale, bottom = top + v.H / v.Scale;

        if (backdrop != null && map.BackdropSize.W > 0 && map.BackdropSize.H > 0)
        {
            // only the part of the picture that is in view
            float bx = map.BackdropCentre.X - map.BackdropSize.W / 2, bz = map.BackdropCentre.Z - map.BackdropSize.H / 2;
            float kx = backdrop.Width / map.BackdropSize.W, kz = backdrop.Height / map.BackdropSize.H;
            float sx0 = Math.Clamp(MathF.Floor((left - bx) * kx) - 1, 0, backdrop.Width), sx1 = Math.Clamp(MathF.Ceiling((right - bx) * kx) + 1, 0, backdrop.Width);
            float sy0 = Math.Clamp(MathF.Floor((top - bz) * kz) - 1, 0, backdrop.Height), sy1 = Math.Clamp(MathF.Ceiling((bottom - bz) * kz) + 1, 0, backdrop.Height);
            if (sx1 > sx0 && sy1 > sy0)
            {
                float dx0 = (bx + sx0 / kx - left) * v.Scale, dy0 = (bz + sy0 / kz - top) * v.Scale;
                float dx1 = (bx + sx1 / kx - left) * v.Scale, dy1 = (bz + sy1 / kz - top) * v.Scale;
                using var attrs = new ImageAttributes();
                attrs.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(backdrop, [new PointF(dx0, dy0), new PointF(dx1, dy0), new PointF(dx0, dy1)],
                    new RectangleF(sx0, sy0, sx1 - sx0, sy1 - sy0), GraphicsUnit.Pixel, attrs);
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var roads = new GraphicsPath();
        using var ferries = new GraphicsPath();
        var box = map.EdgeBoxes;
        var line = new List<PointF>();
        // a road shorter than a pixel is left out; the others lose the points that fall on the same pixel
        float tiny = 0.75f / v.Scale;
        for (int e = 0; e < map.EdgeCount; e++)
        {
            if (box[4 * e + 2] < left || box[4 * e] > right || box[4 * e + 3] < top || box[4 * e + 1] > bottom) continue;
            bool ferry = map.EdgeKind[e] == MapEdgeKind.Ferry;
            if (!ferry && box[4 * e + 2] - box[4 * e] < tiny && box[4 * e + 3] - box[4 * e + 1] < tiny) continue;
            line.Clear();
            int first = map.EdgeFirst[e], last = map.EdgeFirst[e + 1] - 1;
            for (int i = first; i <= last; i++)
            {
                var p = new PointF((map.Points[2 * i] - left) * v.Scale, (map.Points[2 * i + 1] - top) * v.Scale);
                if (i == first || i == last || Sq(p.X - line[^1].X) + Sq(p.Y - line[^1].Y) >= 1) line.Add(p);
            }
            var path = ferry ? ferries : roads;
            path.StartFigure();
            path.AddLines(line.ToArray());
        }
        using (var pen = new Pen(Theme.MapFerry, 1.2f) { DashStyle = DashStyle.Dash })
            g.DrawPath(pen, ferries);
        float width = Math.Clamp(v.Scale * 9f, 1f, 5f);
        if (width > 2.2f)
            using (var edge = new Pen(Theme.MapRoadEdge, width + 2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawPath(edge, roads);
        using (var pen = new Pen(Theme.MapRoad, width) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawPath(pen, roads);
        return bmp;
    }

    static float Sq(float v) => v * v;

    void DrawBase(Graphics g)
    {
        var view = new View(Width, Height, _scale, _centre.X, _centre.Y);
        if (_baseView != view) Want(view);
        if (_base == null || _baseView is not { } b) return;
        if (b == view) { g.DrawImageUnscaled(_base, 0, 0); return; }
        // until the new one is ready, the last one moved and stretched to where it belongs now
        float k = _scale / b.Scale;
        var at = Project(new PointF(b.Cx - b.W / 2f / b.Scale, b.Cy - b.H / 2f / b.Scale));
        var mode = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.Low;
        g.DrawImage(_base, at.X, at.Y, b.W * k, b.H * k);
        g.InterpolationMode = mode;
    }

    void DrawGrid(Graphics g)
    {
        // lat/lon grid every 5 degrees
        using var grid = new Pen(Theme.Grid);
        for (int lat = 30; lat <= 75; lat += 5)
        {
            var y = Project(Schematic(lat, 0)).Y;
            g.DrawLine(grid, 0, y, Width, y);
        }
        for (int lon = -30; lon <= 60; lon += 5)
        {
            var x = Project(Schematic(0, lon)).X;
            g.DrawLine(grid, x, 0, x, Height);
        }
    }

    // ---- painting ----

    bool Hot(MapTruck t) => t.Id == SelectedId || _hoverKey == "truck:" + t.Id;

    // on the road right now (not resting, not waiting for a job)
    static bool Moving(MapTruck t, double? now) =>
        now is { } v && t.Schedule is { } s && v >= s.Start && v < s.End && s.StateAt((long)v).Phase == DriverPhase.Driving;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        _drawn.Clear();
        double? now = VirtualNow();

        var budget = Stopwatch.StartNew();
        bool pending = false;
        var routes = _trucks.Select(t => RouteOf(t, budget, ref pending)).ToList();
        var legend = LegendRows();
        _legendBottom = LegendTop + legend.Count * LegendRow + 4;
        if (_auto || _scale <= 0) Fit(routes);
        if (_scale <= 0)
        {
            TextRenderer.DrawText(g, Message ?? T("Нет данных для карты", "Nothing to show on the map"), Theme.Base, new Point(14, 14), Theme.Muted);
            return;
        }
        if (_world != null) DrawBase(g); else DrawGrid(g);

        DrawCities(g);

        using (var garagePen = new Pen(Theme.Text, 1.5f))
            foreach (var gname in _trucks.Select(t => t.Garage).Distinct())
                if (Place(gname) is { } gc)
                {
                    var p = Project(gc);
                    g.DrawRectangle(garagePen, p.X - 6, p.Y - 6, 12, 12);
                }

        // the selected and the pointed-at driver's way goes on top of the others
        var order = Enumerable.Range(0, _trucks.Count).OrderBy(i => Hot(_trucks[i])).ToList();
        foreach (int i in order)
            if (routes[i] is { } r) DrawRoute(g, _trucks[i], r, now);

        // trucks standing in the same place are spread around it
        var placed = order.Select(i => (t: _trucks[i], at: Where(_trucks[i], now, routes[i]))).Where(x => x.at != null).Select(x => (x.t, at: x.at!.Value)).ToList();
        var labels = new List<(MapTruck T, PointF At)>();
        foreach (var grp in placed.GroupBy(x => (MathF.Round(x.at.X / 6), MathF.Round(x.at.Y / 6))))
        {
            var items = grp.ToList();
            for (int i = 0; i < items.Count; i++)
            {
                var (t, p) = items[i];
                if (items.Count > 1)
                {
                    double ang = 2 * Math.PI * i / items.Count - Math.PI / 2;
                    p = new PointF(p.X + 11 * (float)Math.Cos(ang), p.Y + 11 * (float)Math.Sin(ang));
                }
                _drawn.Add((t.Id, p));
                bool hot = Hot(t);
                float r = hot ? 7 : 5.5f;
                // moving: a full dot; standing (rest, waiting for a job): a ring
                if (Moving(t, now))
                {
                    using var fill = new SolidBrush(t.Color);
                    g.FillEllipse(fill, p.X - r, p.Y - r, 2 * r, 2 * r);
                    using var rim = new Pen(Theme.MapBack, 2f);
                    g.DrawEllipse(rim, p.X - r, p.Y - r, 2 * r, 2 * r);
                }
                else
                {
                    using var hole = new SolidBrush(Theme.MapBack);
                    g.FillEllipse(hole, p.X - r, p.Y - r, 2 * r, 2 * r);
                    using var ring = new Pen(t.Color, 3f);
                    g.DrawEllipse(ring, p.X - r + 1.5f, p.Y - r + 1.5f, 2 * r - 3, 2 * r - 3);
                }
                if (hot) { using var sel = new Pen(Theme.Text, 1.5f); g.DrawEllipse(sel, p.X - r - 3, p.Y - r - 3, 2 * r + 6, 2 * r + 6); }
                if (hot || _trucks.Count <= 4) labels.Add((t, p));
            }
        }
        // the driver's name next to the truck: for a few trucks always, for many only the one in focus
        foreach (var (t, p) in labels)
        {
            var at = new Point((int)p.X + 11, (int)p.Y - 18);
            foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                TextRenderer.DrawText(g, t.Title, Theme.Bold, new Point(at.X + dx, at.Y + dy), Theme.MapBack, TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, t.Title, Theme.Bold, at, Theme.Text, TextFormatFlags.NoPrefix);
        }

        DrawLegend(g, legend, now);
        // the ways that were not found in this paint are found in the next ones
        if (pending && IsHandleCreated) BeginInvoke(Invalidate);
    }

    void DrawCities(Graphics g)
    {
        var named = new HashSet<string>(_trucks.SelectMany(t => new[] { t.City, t.Garage, t.From, t.To }).OfType<string>());
        // close enough, every city gets its name; a name that would run into another one is left out
        bool all = _scale >= 0.011f;
        var taken = new List<Rectangle>();
        var labels = new List<(string City, PointF At, bool Named)>();
        using (var cityBrush = new SolidBrush(_world != null ? Theme.MapCity : Theme.CityDot))
        using (var rim = new Pen(Theme.MapBack, 1.5f))
            foreach (var c in Known())
            {
                var p = Project(Place(c)!.Value);
                if (p.X < -80 || p.Y < -20 || p.X > Width + 20 || p.Y > Height + 20) continue;
                float r = _world != null ? 3f : 2.5f;
                g.FillEllipse(cityBrush, p.X - r, p.Y - r, 2 * r, 2 * r);
                if (_world != null) g.DrawEllipse(rim, p.X - r, p.Y - r, 2 * r, 2 * r);
                bool isNamed = named.Contains(c);
                if (isNamed || all || _hoverKey == "city:" + c) labels.Add((c, p, isNamed));
            }
        foreach (var (c, p, isNamed) in labels.OrderByDescending(l => l.Named).ThenByDescending(l => _hoverKey == "city:" + l.City))
        {
            var text = CityName(c);
            var size = TextRenderer.MeasureText(text, Theme.Small);
            var rect = new Rectangle((int)p.X + 5, (int)p.Y - 7, size.Width, size.Height);
            if (!isNamed && _hoverKey != "city:" + c && taken.Any(t => t.IntersectsWith(rect))) continue;
            taken.Add(rect);
            if (_world != null)
                foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                    TextRenderer.DrawText(g, text, Theme.Small, new Point(rect.X + dx, rect.Y + dy), Theme.MapBack, TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, text, Theme.Small, rect.Location, isNamed ? Theme.Text : Theme.Muted, TextFormatFlags.NoPrefix);
        }
    }

    static Pen RoutePen(MapTruck t, int alpha, float width)
    {
        var pen = new Pen(Color.FromArgb(alpha, t.Color), width) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (t.Dashed) { pen.DashPattern = [2.5f, 1.5f]; pen.DashCap = DashCap.Round; }
        return pen;
    }

    static Pen Casing(int alpha, float width) =>
        new(Color.FromArgb(alpha, Theme.MapBack), width) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };

    // the way ahead thin, the way behind the truck thick, both in the driver's colour
    void DrawRoute(Graphics g, MapTruck t, MapRoute r, double? now)
    {
        var all = new List<PointF>(r.Count);
        var done = new List<PointF>();
        (float X, float Z, int Index)? truck = now is { } v && t.Schedule is { } s ? r.At(s.RouteProgress(v)) : null;
        for (int i = 0; i < r.Count; i++)
        {
            var p = Project(new PointF(r.Points[2 * i], r.Points[2 * i + 1]));
            if (i == 0 || i == r.Count - 1 || Sq(p.X - all[^1].X) + Sq(p.Y - all[^1].Y) >= 1) all.Add(p);
            if (truck is { } tr && i <= tr.Index && (done.Count == 0 || Sq(p.X - done[^1].X) + Sq(p.Y - done[^1].Y) >= 1)) done.Add(p);
        }
        if (truck is { } here) done.Add(Project(new PointF(here.X, here.Z)));
        bool hot = Hot(t);
        // a dark casing keeps a line apart from the roads and from the other drivers' lines under it
        if (all.Count > 1)
        {
            using (var casing = Casing(150, hot ? 6f : 5f)) g.DrawLines(casing, all.ToArray());
            using (var ahead = RoutePen(t, hot ? 235 : 190, hot ? 2.5f : 2f)) g.DrawLines(ahead, all.ToArray());
        }
        if (done.Count > 1)
        {
            using (var casing = Casing(255, hot ? 7f : 6f)) g.DrawLines(casing, done.ToArray());
            using (var behind = RoutePen(t, 255, hot ? 4.5f : 3.5f)) g.DrawLines(behind, done.ToArray());
        }
        // where the job ends
        var end = all[^1];
        using var flag = new SolidBrush(t.Color);
        g.FillRectangle(flag, end.X - 3.5f, end.Y - 3.5f, 7, 7);
        using var flagRim = new Pen(Theme.MapBack, 1.5f);
        g.DrawRectangle(flagRim, end.X - 3.5f, end.Y - 3.5f, 7, 7);
    }

    // ---- legend: who is who, and what the marks mean ----

    const int LegendRow = 22, LegendTop = 6, SwatchWidth = 18;

    // the legend's items laid out left to right in rows: the drivers, then the marks' key a little apart
    List<List<(string? Id, string Text, int Width, int X)>> LegendRows()
    {
        var items = _trucks.Select(t => ((string?)t.Id, t.Title, SwatchWidth + 6 + TextRenderer.MeasureText(t.Title, Theme.Small).Width)).ToList();
        foreach (var text in new[] { T("едет", "moving"), T("стоит", "standing"), T("гараж", "garage"), T("конец рейса", "job's end") })
            items.Add((null, text, 16 + TextRenderer.MeasureText(text, Theme.Small).Width));
        var rows = new List<List<(string?, string, int, int)>> { new() };
        int x = 12;
        bool keys = false;
        foreach (var (id, text, w) in items)
        {
            int gap = id == null && !keys && _trucks.Count > 0 ? 18 : 0;
            if (id == null) keys = true;
            if (x + gap + w > Width - 12 && rows[^1].Count > 0) { rows.Add([]); x = 12; gap = 0; }
            rows[^1].Add((id, text, w, x + gap));
            x += gap + w + 14;
        }
        return rows!;
    }

    void DrawLegend(Graphics g, List<List<(string? Id, string Text, int Width, int X)>> rows, double? now)
    {
        using (var strip = new SolidBrush(Color.FromArgb(_world != null ? 215 : 0, Theme.MapBack)))
        {
            g.FillRectangle(strip, 0, 0, Width, _legendBottom);
            g.FillRectangle(strip, 0, Height - 28, Width, 28);
        }
        _chips.Clear();
        int keyIndex = 0;
        for (int row = 0; row < rows.Count; row++)
        {
            int y = LegendTop + row * LegendRow, mid = y + LegendRow / 2;
            foreach (var (id, text, w, x) in rows[row])
            {
                if (id != null && _trucks.FirstOrDefault(t => t.Id == id) is { } t)
                {
                    bool hot = Hot(t);
                    var chip = new Rectangle(x - 4, y + 1, w + 8, LegendRow - 2);
                    _chips.Add((chip, id));
                    if (hot) using (var back = new SolidBrush(Theme.Raised)) g.FillRectangle(back, chip);
                    using (var pen = RoutePen(t, 255, 4f))
                        g.DrawLine(pen, x + 2, mid, x + SwatchWidth - 2, mid);
                    TextRenderer.DrawText(g, text, Theme.Small, new Point(x + SwatchWidth + 6, mid - 8), hot ? Theme.Text : Theme.Muted, TextFormatFlags.NoPrefix);
                    continue;
                }
                // the marks in a neutral ink: the colour belongs to the driver, not to the mark
                using (var ink = new SolidBrush(Theme.Text))
                using (var pen = new Pen(Theme.Text, 2f))
                    switch (keyIndex++)
                    {
                        case 0: g.FillEllipse(ink, x, mid - 5, 10, 10); break;
                        case 1: g.DrawEllipse(pen, x + 1, mid - 4, 8, 8); break;
                        case 2: using (var thin = new Pen(Theme.Text, 1.5f)) g.DrawRectangle(thin, x, mid - 5, 10, 10); break;
                        default: g.FillRectangle(ink, x + 1.5f, mid - 3.5f, 7, 7); break;
                    }
                TextRenderer.DrawText(g, text, Theme.Small, new Point(x + 16, mid - 8), Theme.Muted, TextFormatFlags.NoPrefix);
            }
        }
        // how to move the map, where there is room for it
        var hint = T("колесо — масштаб · перетаскивание — сдвиг · двойной щелчок — вся компания", "wheel: zoom · drag: move · double click: the whole company");
        int hintWidth = TextRenderer.MeasureText(hint, Theme.Small).Width;
        var lastRow = rows[^1];
        int used = lastRow.Count == 0 ? 12 : lastRow[^1].X + lastRow[^1].Width;
        if (used + hintWidth + 36 < Width)
            TextRenderer.DrawText(g, hint, Theme.Small, new Point(Width - hintWidth - 12, LegendTop + (rows.Count - 1) * LegendRow + LegendRow / 2 - 8), Theme.Muted);

        var missing = _trucks.SelectMany(t => new[] { t.City, t.From, t.To }).OfType<string>().Distinct().Count(c => Place(c) == null);
        var note = (_world != null
                       ? T("Карта и дороги — из файлов игры. Положение — по расписанию рейса, которое считает OCS.",
                           "The map and the roads come from the game's files. Positions follow the job schedule OCS works out.")
                       : T("Положение — по расписанию рейса, которое считает OCS. Линии — по прямой, не по дорогам.",
                           "Positions follow the job schedule OCS works out. Lines are straight, not the roads.") + (Status is { } st ? " " + (st.EndsWith('.') || st.EndsWith('…') ? st : st + ".") : "")) +
                   (missing > 0 ? T($" Не отмечено на карте (города из модов): {missing}.", $" Not on the map (map-mod cities): {missing}.") : "") +
                   (now == null && _trucks.Count > 0 ? T(" Игра запущена — карта на паузе.", " The game is running — the map is paused.") : "");
        TextRenderer.DrawText(g, note, Theme.Small, new Rectangle(12, Height - 24, Width - 24, 20), Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    string Describe(MapTruck t)
    {
        var lines = new List<string> { t.Title, t.State };
        if (t.From != null && t.To != null) lines.Add($"{CityName(t.From)} → {CityName(t.To)}" + (t.Cargo != null ? $" · {t.Cargo}" : ""));
        else lines.Add(CityName(t.City));
        if (t.Schedule is { } s && VirtualNow() is { } v) lines.Add(T($"пройдено {s.RouteProgress(v):P0}", $"{s.RouteProgress(v):P0} of the way"));
        if (t.Eta is { } eta) lines.Add(T($"прибытие {eta:dd.MM HH:mm}", $"arrives {eta:dd.MM HH:mm}"));
        return string.Join("\n", lines);
    }

    // ---- mouse ----

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left || _scale <= 0) return;
        _pressed = e.Location;
        _pressedCentre = _centre;
        _dragged = false;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _pressed = null;
        if (_dragged) Cursor = Cursors.Default;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed is { } from && _scale > 0)
        {
            if (!_dragged && Math.Abs(e.X - from.X) + Math.Abs(e.Y - from.Y) < 4) return;
            _dragged = true;
            _auto = false;
            _tip.Hide(this);
            Cursor = Cursors.SizeAll;
            MoveTo(new PointF(_pressedCentre.X - (e.X - from.X) / _scale, _pressedCentre.Y - (e.Y - from.Y) / _scale));
            return;
        }
        string? key = null, tip = null;
        if (_chips.FirstOrDefault(c => c.At.Contains(e.Location)) is { Id: { } chipId })
        {
            Cursor = Cursors.Hand;
            _tip.Hide(this);
            if (_hoverKey != "truck:" + chipId) { _hoverKey = "truck:" + chipId; Invalidate(); }
            return;
        }
        var truck = _drawn.Select(d => (d.Id, dist: Dist(d.At, e.Location))).Where(d => d.dist < 10).OrderBy(d => d.dist).FirstOrDefault();
        if (truck.Id != null && _trucks.FirstOrDefault(t => t.Id == truck.Id) is { } t) { key = "truck:" + t.Id; tip = Describe(t); }
        else if (_scale > 0)
        {
            var city = Known().Select(c => (c, dist: Dist(Project(Place(c)!.Value), e.Location))).Where(x => x.dist < 7).OrderBy(x => x.dist).FirstOrDefault();
            if (city.c != null) { key = "city:" + city.c; tip = CityName(city.c); }
        }
        Cursor = key?.StartsWith("truck:") == true ? Cursors.Hand : Cursors.Default;
        if (key == _hoverKey) return;
        _hoverKey = key;
        Invalidate();
        if (tip != null) _tip.Show(tip, this, e.X + 14, e.Y + 14);
        else _tip.Hide(this);
    }

    void MoveTo(PointF centre)
    {
        var e = Extent();
        if (!e.IsEmpty) centre = new PointF(Math.Clamp(centre.X, e.Left, e.Right), Math.Clamp(centre.Y, e.Top, e.Bottom));
        _centre = centre;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_scale <= 0 || e.Delta == 0) return;
        var under = Unproject(e.Location);
        float scale = Math.Clamp(_scale * MathF.Pow(1.3f, e.Delta / 120f), MinScale(), MaxScale);
        if (scale == _scale) return;
        _scale = scale;
        _auto = false;
        _tip.Hide(this);
        // the point under the cursor stays under it
        MoveTo(new PointF(under.X - (e.X - Width / 2f) / scale, under.Y - (e.Y - Height / 2f) / scale));
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        _auto = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverKey = null;
        _tip.Hide(this);
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_dragged) return;
        if (_chips.FirstOrDefault(c => c.At.Contains(e.Location)) is { Id: { } chipId }) TruckClicked?.Invoke(chipId);
        else if (_hoverKey?.StartsWith("truck:") == true) TruckClicked?.Invoke(_hoverKey["truck:".Length..]);
    }

    static float Dist(PointF a, Point b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
