using System.Drawing.Drawing2D;
using static Ocs.Core.Loc;

namespace Ocs.Launcher;

static class ChartAxis
{
    public static double Nice(double v)
    {
        if (v <= 0) return 1;
        double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) if (m * p >= v) return m * p;
        return 10 * p;
    }

    public static (double Bottom, double Top, double Step) Range(double min, double max)
    {
        double step = Nice((max - min) / 4.0);
        double top = Math.Ceiling(max / step) * step, bottom = Math.Floor(min / step) * step;
        if (top == bottom) top = bottom + step;
        return (bottom, top, step);
    }

    public static void NoData(Graphics g, string title, string text)
    {
        TextRenderer.DrawText(g, title, Theme.Bold, new Point(12, 8), Theme.Text);
        TextRenderer.DrawText(g, text, Theme.Base, new Point(12, 36), Theme.Muted);
    }
}

// a line over days; points from Dashed onwards are drawn dashed (an estimate past a limit)
sealed class LineChart : Control
{
    public string Title { get; set; } = "";
    public string Empty { get; set; } = T("Пока нет данных", "No data yet");
    public IReadOnlyList<(DateTime At, long Value)> Data { get => _data; set { _data = value; _hover = -1; Invalidate(); } }
    public int Dashed { get; set; } = int.MaxValue;
    public Func<long, string> Format { get; set; } = v => v.ToString("N0");
    IReadOnlyList<(DateTime At, long Value)> _data = [];
    readonly ToolTip _tip = new() { InitialDelay = 0, ReshowDelay = 0 };
    readonly List<PointF> _pts = [];
    int _hover = -1;

    public LineChart() { DoubleBuffered = true; ResizeRedraw = true; BackColor = Theme.Window; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        _pts.Clear();
        if (_data.Count < 2) { ChartAxis.NoData(g, Title, Empty); return; }
        TextRenderer.DrawText(g, Title, Theme.Bold, new Point(12, 8), Theme.Text);
        var (bottom, top, step) = ChartAxis.Range(Math.Min(0, _data.Min(d => d.Value)), Math.Max(0, _data.Max(d => d.Value)));
        int labelW = Enumerable.Range(0, 6).Select(i => TextRenderer.MeasureText(Format((long)(bottom + i * step)), Theme.Small).Width).Max() + 16;
        var plot = new Rectangle(labelW, 36, Width - labelW - 18, Height - 36 - 26);
        if (plot.Width < 20 || plot.Height < 20) return;
        float Y(double v) => plot.Bottom - (float)((v - bottom) / (top - bottom) * plot.Height);

        using var grid = new Pen(Color.FromArgb(238, 240, 243));
        using var axis = new Pen(Theme.Border);
        for (double t = bottom; t <= top + step / 2; t += step)
        {
            float y = Y(t);
            g.DrawLine(Math.Abs(t) < step / 1000 ? axis : grid, plot.Left, y, plot.Right, y);
            var label = Format((long)t);
            var sz = TextRenderer.MeasureText(label, Theme.Small);
            TextRenderer.DrawText(g, label, Theme.Small, new Point(plot.Left - sz.Width - 6, (int)y - sz.Height / 2), Theme.Muted);
        }
        for (int i = 0; i < _data.Count; i++)
            _pts.Add(new PointF(plot.Left + plot.Width * i / (float)(_data.Count - 1), Y(_data[i].Value)));

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var area = new GraphicsPath();
        area.AddLine(_pts[0].X, Y(Math.Max(bottom, 0)), _pts[0].X, _pts[0].Y);
        area.AddLines(_pts.ToArray());
        area.AddLine(_pts[^1].X, _pts[^1].Y, _pts[^1].X, Y(Math.Max(bottom, 0)));
        using (var fill = new SolidBrush(Color.FromArgb(28, Theme.Accent))) g.FillPath(fill, area);
        using var solid = new Pen(Theme.Accent, 2.2f);
        using var dashed = new Pen(Theme.Accent, 2.2f) { DashStyle = DashStyle.Dash };
        for (int i = 1; i < _pts.Count; i++) g.DrawLine(i > Dashed ? dashed : solid, _pts[i - 1], _pts[i]);
        for (int i = 0; i < _pts.Count; i++)
        {
            float r = i == _hover ? 5 : 3.5f;
            using var b = new SolidBrush(_data[i].Value < 0 ? Theme.Warn : Theme.Accent);
            g.FillEllipse(b, _pts[i].X - r, _pts[i].Y - r, 2 * r, 2 * r);
        }
        int every = Math.Max(1, (int)Math.Ceiling(50 / (plot.Width / (float)Math.Max(1, _data.Count - 1))));
        for (int i = 0; i < _data.Count; i += every)
        {
            var lbl = _data[i].At.ToString("dd.MM");
            var sz = TextRenderer.MeasureText(lbl, Theme.Small);
            TextRenderer.DrawText(g, lbl, Theme.Small, new Point((int)_pts[i].X - sz.Width / 2, plot.Bottom + 6), Theme.Muted);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = _pts.Count == 0 ? -1 : Enumerable.Range(0, _pts.Count).OrderBy(i => Math.Abs(_pts[i].X - e.X)).First();
        if (idx >= 0 && Math.Abs(_pts[idx].X - e.X) > 30) idx = -1;
        if (idx == _hover) return;
        _hover = idx;
        Invalidate();
        if (idx >= 0) _tip.Show($"{_data[idx].At:dd.MM HH:mm}: {Format(_data[idx].Value)}", this, e.X + 12, e.Y + 12);
        else _tip.Hide(this);
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; _tip.Hide(this); Invalidate(); }
}

// one horizontal bar per item, positive to the right of zero, negative to the left
sealed class HBarChart : Control
{
    public string Title { get; set; } = "";
    public string Empty { get; set; } = T("Пока нет данных", "No data yet");
    public IReadOnlyList<(string Label, long Value)> Data { get => _data; set { _data = value; Invalidate(); } }
    public Func<long, string> Format { get; set; } = v => v.ToString("N0");
    IReadOnlyList<(string Label, long Value)> _data = [];

    public HBarChart() { DoubleBuffered = true; ResizeRedraw = true; BackColor = Theme.Window; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (_data.Count == 0) { ChartAxis.NoData(g, Title, Empty); return; }
        TextRenderer.DrawText(g, Title, Theme.Bold, new Point(12, 8), Theme.Text);
        int labelW = _data.Max(d => TextRenderer.MeasureText(d.Label, Theme.Base).Width) + 20;
        int valueW = _data.Max(d => TextRenderer.MeasureText(Format(d.Value), Theme.Small).Width) + 12;
        var plot = new Rectangle(labelW, 36, Width - labelW - valueW - 12, Height - 36 - 10);
        if (plot.Width < 30 || plot.Height < 10) return;
        double max = Math.Max(1, _data.Max(d => d.Value)), min = Math.Min(0, _data.Min(d => d.Value));
        float X(double v) => plot.Left + (float)((v - min) / (max - min) * plot.Width);
        float rowH = Math.Min(26, plot.Height / (float)_data.Count);
        float zero = X(0);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < _data.Count; i++)
        {
            var (label, value) = _data[i];
            float y = plot.Top + rowH * i;
            TextRenderer.DrawText(g, label, Theme.Base, new Rectangle(8, (int)y, labelW - 14, (int)rowH), Theme.Text,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            float x1 = X(value);
            var r = new RectangleF(Math.Min(zero, x1), y + rowH * 0.2f, Math.Max(2, Math.Abs(x1 - zero)), rowH * 0.6f);
            using var b = new SolidBrush(value >= 0 ? Theme.Accent : Theme.Warn);
            using var path = AppIcon.Rounded(r, Math.Min(3, r.Height / 2));
            g.FillPath(b, path);
            TextRenderer.DrawText(g, Format(value), Theme.Small, new Point((int)Math.Max(zero, x1) + 6, (int)(y + rowH / 2 - 7)), Theme.Muted);
        }
        using var axis = new Pen(Theme.Border);
        g.DrawLine(axis, zero, plot.Top, zero, plot.Top + rowH * _data.Count);
    }
}
