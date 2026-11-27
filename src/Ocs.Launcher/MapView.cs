using System.Drawing.Drawing2D;
using Ocs.Core;
using static Ocs.Core.Loc;

namespace Ocs.Launcher;

sealed record MapTruck(string Id, string Title, Color Color, string State, string City, string Garage,
    string? From, string? To, JobSchedule? Schedule, string? Cargo, DateTime? Eta);

// Schematic map of the company: cities at their real positions, trucks moved along their job's schedule every second.
// Rest stops keep the truck in place; the line between two cities is straight, not the game's road.
sealed class MapView : Control
{
    IReadOnlyList<MapTruck> _trucks = [];
    IReadOnlyList<string> _cities = [];
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    readonly ToolTip _tip = new() { InitialDelay = 0, ReshowDelay = 0, AutoPopDelay = 30000 };
    readonly List<(string Id, PointF At)> _drawn = [];
    string? _hoverKey;
    Func<(double Lat, double Lon), PointF>? _project;

    public IReadOnlyList<MapTruck> Trucks { get => _trucks; set { _trucks = value; Invalidate(); } }
    public IReadOnlyList<string> Cities { get => _cities; set { _cities = value; Invalidate(); } }
    public Func<string, string> CityName { get; set; } = s => s;
    // the game minute the map shows; null while the game is running
    public Func<double?> VirtualNow { get; set; } = () => null;
    public string? Message { get; set; }
    public string? SelectedId { get; set; }
    public event Action<string>? TruckClicked;

    public MapView()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(244, 247, 250);
        _timer.Tick += (_, _) => { if (Visible && _trucks.Count > 0 && VirtualNow() != null) Invalidate(); };
        _timer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _tip.Dispose(); }
        base.Dispose(disposing);
    }

    PointF? Where(MapTruck t, double? now)
    {
        if (_project == null) return null;
        if (now is { } v && t.Schedule is { } s && t.From != null && t.To != null
            && CityCoords.TryGet(t.From, out var a) && CityCoords.TryGet(t.To, out var b))
        {
            double f = s.RouteProgress(v);
            PointF pa = _project(a), pb = _project(b);
            return new PointF(pa.X + (pb.X - pa.X) * (float)f, pa.Y + (pb.Y - pa.Y) * (float)f);
        }
        return CityCoords.TryGet(t.City, out var c) ? _project(c) : null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        _drawn.Clear();
        double? now = VirtualNow();

        var tokens = _cities.Concat(_trucks.SelectMany(t => new[] { t.City, t.Garage, t.From, t.To })).OfType<string>()
            .Where(c => CityCoords.TryGet(c, out _)).Distinct().ToList();
        if (tokens.Count == 0)
        {
            TextRenderer.DrawText(g, Message ?? T("Нет данных для карты", "Nothing to show on the map"), Theme.Base, new Point(14, 14), Theme.Muted);
            return;
        }
        var pts = tokens.Select(c => CityCoords.All[c]).ToList();
        double minLat = pts.Min(p => p.Lat), maxLat = pts.Max(p => p.Lat), minLon = pts.Min(p => p.Lon), maxLon = pts.Max(p => p.Lon);
        double kx = Math.Cos((minLat + maxLat) / 2 * Math.PI / 180);
        double w = Math.Max(1, (maxLon - minLon) * kx), h = Math.Max(1, maxLat - minLat);
        var area = new RectangleF(40, 46, Width - 80, Height - 76);
        if (area.Width < 50 || area.Height < 50) return;
        float scale = (float)Math.Min(area.Width / w, area.Height / h);
        float ox = area.Left + (area.Width - (float)(w * scale)) / 2, oy = area.Top + (area.Height - (float)(h * scale)) / 2;
        _project = p => new PointF(ox + (float)((p.Lon - minLon) * kx * scale), oy + (float)((maxLat - p.Lat) * scale));

        // lat/lon grid every 5 degrees
        using (var grid = new Pen(Color.FromArgb(228, 233, 239)))
        {
            for (int lat = (int)Math.Floor(minLat / 5) * 5; lat <= maxLat + 5; lat += 5)
            {
                var y = _project((lat, minLon)).Y;
                g.DrawLine(grid, 0, y, Width, y);
            }
            for (int lon = (int)Math.Floor(minLon / 5) * 5; lon <= maxLon + 5; lon += 5)
            {
                var x = _project((minLat, lon)).X;
                g.DrawLine(grid, x, 0, x, Height);
            }
        }

        var named = new HashSet<string>(_trucks.SelectMany(t => new[] { t.City, t.Garage, t.To }).OfType<string>());
        using (var cityBrush = new SolidBrush(Color.FromArgb(178, 186, 196)))
            foreach (var c in tokens)
            {
                var p = _project(CityCoords.All[c]);
                g.FillEllipse(cityBrush, p.X - 2.5f, p.Y - 2.5f, 5, 5);
                if (named.Contains(c) || _hoverKey == "city:" + c)
                    TextRenderer.DrawText(g, CityName(c), Theme.Small, new Point((int)p.X + 5, (int)p.Y - 7), named.Contains(c) ? Theme.Text : Theme.Muted);
            }

        using (var garagePen = new Pen(Theme.Accent, 2f))
            foreach (var gname in _trucks.Select(t => t.Garage).Distinct())
                if (CityCoords.TryGet(gname, out var gc))
                {
                    var p = _project(gc);
                    g.DrawRectangle(garagePen, p.X - 6, p.Y - 6, 12, 12);
                }

        foreach (var t in _trucks)
        {
            if (t.From == null || t.To == null || !CityCoords.TryGet(t.From, out var a) || !CityCoords.TryGet(t.To, out var b)) continue;
            PointF pa = _project(a), pb = _project(b);
            using var ahead = new Pen(Color.FromArgb(120, t.Color), 1.5f) { DashStyle = DashStyle.Dash };
            g.DrawLine(ahead, pa, pb);
            if (Where(t, now) is { } at)
            {
                using var behind = new Pen(t.Color, 2.5f);
                g.DrawLine(behind, pa, at);
            }
        }

        // trucks standing in the same place are spread around it
        var placed = _trucks.Select(t => (t, at: Where(t, now))).Where(x => x.at != null).Select(x => (x.t, at: x.at!.Value)).ToList();
        foreach (var grp in placed.GroupBy(x => (MathF.Round(x.at.X / 6), MathF.Round(x.at.Y / 6))))
        {
            var items = grp.ToList();
            for (int i = 0; i < items.Count; i++)
            {
                var (t, at) = items[i];
                if (items.Count > 1)
                {
                    double ang = 2 * Math.PI * i / items.Count - Math.PI / 2;
                    at = new PointF(at.X + 11 * (float)Math.Cos(ang), at.Y + 11 * (float)Math.Sin(ang));
                }
                _drawn.Add((t.Id, at));
                bool hot = t.Id == SelectedId || _hoverKey == "truck:" + t.Id;
                float r = hot ? 7 : 5.5f;
                using var fill = new SolidBrush(t.Color);
                g.FillEllipse(fill, at.X - r, at.Y - r, 2 * r, 2 * r);
                using var ring = new Pen(Color.White, 2f);
                g.DrawEllipse(ring, at.X - r, at.Y - r, 2 * r, 2 * r);
                if (hot) { using var sel = new Pen(Theme.Accent, 2f); g.DrawEllipse(sel, at.X - r - 3, at.Y - r - 3, 2 * r + 6, 2 * r + 6); }
            }
        }

        DrawLegend(g, tokens.Count);
    }

    void DrawLegend(Graphics g, int shown)
    {
        int x = 12;
        void Item(Color c, string text, bool square = false)
        {
            if (square) { using var p = new Pen(c, 2f); g.DrawRectangle(p, x, 15, 9, 9); }
            else { using var b = new SolidBrush(c); g.FillEllipse(b, x, 15, 10, 10); }
            x += 14;
            TextRenderer.DrawText(g, text, Theme.Small, new Point(x, 12), Theme.Text);
            x += TextRenderer.MeasureText(text, Theme.Small).Width + 12;
        }
        Item(Theme.Driving, T("в пути", "driving"));
        Item(Theme.Resting, T("отдыхает", "resting"));
        Item(Theme.Idle, T("свободен", "idle"));
        Item(Theme.Accent, T("гараж", "garage"), square: true);
        var missing = _trucks.SelectMany(t => new[] { t.City, t.From, t.To }).OfType<string>().Distinct().Count(c => !CityCoords.TryGet(c, out _));
        var note = T("Положение — по расписанию рейса, которое считает OCS. Линии — по прямой, не по дорогам.",
                     "Positions follow the job schedule OCS works out. Lines are straight, not the roads.") +
                   (missing > 0 ? T($" Городов без координат: {missing}.", $" Cities without coordinates: {missing}.") : "") +
                   (VirtualNow() == null && _trucks.Count > 0 ? T(" Игра запущена — карта на паузе.", " The game is running — the map is paused.") : "");
        TextRenderer.DrawText(g, note, Theme.Small, new Point(12, Height - 22), Theme.Muted);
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

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        string? key = null, tip = null;
        var truck = _drawn.Select(d => (d.Id, dist: Dist(d.At, e.Location))).Where(d => d.dist < 10).OrderBy(d => d.dist).FirstOrDefault();
        if (truck.Id != null && _trucks.FirstOrDefault(t => t.Id == truck.Id) is { } t) { key = "truck:" + t.Id; tip = Describe(t); }
        else if (_project != null)
        {
            var city = _cities.Where(c => CityCoords.TryGet(c, out _))
                .Select(c => (c, dist: Dist(_project(CityCoords.All[c]), e.Location))).Where(x => x.dist < 7).OrderBy(x => x.dist).FirstOrDefault();
            if (city.c != null) { key = "city:" + city.c; tip = CityName(city.c); }
        }
        Cursor = key?.StartsWith("truck:") == true ? Cursors.Hand : Cursors.Default;
        if (key == _hoverKey) return;
        _hoverKey = key;
        Invalidate();
        if (tip != null) _tip.Show(tip, this, e.X + 14, e.Y + 14);
        else _tip.Hide(this);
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
        if (_hoverKey?.StartsWith("truck:") == true) TruckClicked?.Invoke(_hoverKey["truck:".Length..]);
    }

    static float Dist(PointF a, Point b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
