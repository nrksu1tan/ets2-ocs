using System.Drawing.Drawing2D;
using Ocs.Core;
using static Ocs.Core.Loc;

namespace Ocs.Launcher;

static class Ui
{
    // the one action that matters on a screen: amber, dark capitals
    public static Button Primary(string text)
    {
        var b = new Button
        {
            Text = text.ToUpperInvariant(), FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Theme.AccentText,
            Font = Theme.CapsLarge, AutoSize = true, Padding = new Padding(14, 5, 14, 5), Cursor = Cursors.Hand,
            Margin = new Padding(6, 0, 0, 0), UseMnemonic = false,
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Theme.AccentHover;
        b.FlatAppearance.MouseDownBackColor = Theme.AccentHover;
        b.EnabledChanged += (_, _) =>
        {
            b.BackColor = b.Enabled ? Theme.Accent : Theme.Track;
            b.ForeColor = b.Enabled ? Theme.AccentText : Theme.Muted;
        };
        return b;
    }

    // on the dark header bar
    public static Button Ghost(string text)
    {
        var b = new Button
        {
            Text = text.ToUpperInvariant(), FlatStyle = FlatStyle.Flat, BackColor = Theme.Header, ForeColor = Theme.HeaderText,
            Font = Theme.CapsLarge, AutoSize = true, Padding = new Padding(10, 5, 10, 5), Cursor = Cursors.Hand,
            Margin = new Padding(6, 0, 0, 0), UseMnemonic = false,
        };
        b.FlatAppearance.BorderColor = Theme.HeaderBorder;
        b.FlatAppearance.MouseOverBackColor = Theme.HeaderHover;
        b.FlatAppearance.MouseDownBackColor = Theme.HeaderHover;
        b.EnabledChanged += (_, _) => b.ForeColor = b.Enabled ? Theme.HeaderText : Theme.HeaderMuted;
        return b;
    }

    public static Button Secondary(string text)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
        MakeSecondary(b);
        return b;
    }

    public static void MakeSecondary(Button b)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.BackColor = Theme.Raised;
        b.ForeColor = Theme.Text;
        b.Font = Theme.Base;
        b.Padding = new Padding(10, 4, 10, 4);
        b.Cursor = Cursors.Hand;
        b.UseVisualStyleBackColor = false;
        b.FlatAppearance.BorderColor = Theme.Border;
        b.FlatAppearance.MouseOverBackColor = Theme.Track;
        b.FlatAppearance.MouseDownBackColor = Theme.Track;
        b.EnabledChanged += (_, _) => b.ForeColor = b.Enabled ? Theme.Text : Theme.Muted;
    }

    public static void Dot(Graphics g, Color c, int x, int y, int d = 8)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var b = new SolidBrush(c);
        g.FillEllipse(b, x, y, d, d);
        g.SmoothingMode = SmoothingMode.Default;
    }

    public static void Bar(Graphics g, Rectangle r, double frac, Color fill)
    {
        using var back = new SolidBrush(Theme.Track);
        using var f = new SolidBrush(fill);
        g.FillRectangle(back, r);
        g.FillRectangle(f, r.X, r.Y, (int)Math.Round(r.Width * Math.Clamp(frac, 0, 1)), r.Height);
    }
}

sealed class MetricBlock : Control
{
    public string Caption { get; set; } = "";
    public string Value { get => _value; set { _value = value; Invalidate(); } }
    public string Note { get => _note; set { _note = value; Invalidate(); } }
    public Color ValueColor { get; set; } = Theme.Text;
    string _value = "—", _note = "";

    public MetricBlock()
    {
        DoubleBuffered = true;
        Size = new Size(190, 66);
        Margin = new Padding(0);
        BackColor = Theme.Panel;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        TextRenderer.DrawText(g, Caption, Theme.Caps, new Point(16, 8), Theme.Muted);
        TextRenderer.DrawText(g, Value, Theme.Metric, new Point(14, 24), ValueColor);
        if (Note.Length > 0)
        {
            var w = TextRenderer.MeasureText(Value, Theme.Metric).Width;
            TextRenderer.DrawText(g, Note, Theme.Small, new Point(12 + w, 32), Theme.Muted);
        }
        using var p = new Pen(Theme.Border);
        g.DrawLine(p, Width - 1, 12, Width - 1, Height - 12);
    }
}

sealed record DriverView(
    string Title, string Number, int Level, int LevelBefore, string Policy, string Garage, string City,
    string State, Color StateColor, string? Route, string? Cargo, int Km, double? Progress, DateTime? Delivery,
    IReadOnlyList<(DateTime At, string What, bool Past)> Schedule,
    DriverSkills Before, DriverSkills After, int OfflineJobs, string OfflineNetText, long OfflineXp, string Note, Image? Photo = null);

sealed class DriverCard : Panel
{
    DriverView? _v;
    readonly LinkLabel _edit = new() { Text = T("Изменить имя и фото", "Edit name and photo"), AutoSize = true, LinkColor = Theme.Accent, ActiveLinkColor = Theme.AccentHover, Visible = false };
    public event Action? EditRequested;
    public DriverView? View
    {
        get => _v;
        set
        {
            bool other = _v?.Title != value?.Title;
            _v = value;
            if (other) AutoScrollPosition = Point.Empty;
            _edit.Visible = value != null;
            Invalidate();
        }
    }

    public DriverCard()
    {
        DoubleBuffered = true;
        BackColor = Theme.Panel;
        Padding = new Padding(16);
        ResizeRedraw = true;
        AutoScroll = true;
        Controls.Add(_edit);
        _edit.LinkClicked += (_, _) => EditRequested?.Invoke();
    }

    protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int offset = AutoScrollPosition.Y;
        int bottom = Draw(g, 14 + offset) - offset;
        _edit.Location = new Point(84, 62 + offset);
        using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, 0, 0, Height);
        var need = new Size(0, bottom + 16);
        if (AutoScrollMinSize != need) AutoScrollMinSize = need;
    }

    int Draw(Graphics g, int y)
    {
        int x = 16, w = ClientSize.Width - 32;
        if (_v is not { } v)
        {
            TextRenderer.DrawText(g, T("Выберите водителя в таблице", "Select a driver in the table"), Theme.Base, new Point(x, y), Theme.Muted);
            return y + 20;
        }

        Portraits.DrawRound(g, v.Photo, new Rectangle(x, y, 56, 56), "");
        int tx = x + 68;
        TextRenderer.DrawText(g, v.Title, Theme.Title, new Point(tx, y + 2), Theme.Text);
        var lvl = v.Level > v.LevelBefore ? T($"уровень {v.LevelBefore} → {v.Level}", $"level {v.LevelBefore} → {v.Level}") : T($"уровень {v.Level}", $"level {v.Level}");
        TextRenderer.DrawText(g, $"{v.Number}  ·  {lvl}", Theme.Bold, new Point(tx, y + 24), v.Level > v.LevelBefore ? Theme.Accent : Theme.Muted);
        y += 72;
        TextRenderer.DrawText(g, T($"Приоритет обучения: {v.Policy}", $"Training priority: {v.Policy}"), Theme.Base, new Point(x, y), Theme.Muted);
        y += 18;
        TextRenderer.DrawText(g, T($"Гараж: {v.Garage}   ·   сейчас: {v.City}", $"Garage: {v.Garage}   ·   now: {v.City}"), Theme.Base, new Point(x, y), Theme.Muted);
        y += 28;

        Section(g, T("Навыки", "Skills"), x, ref y, w);
        foreach (var k in DriverSkills.All)
        {
            TextRenderer.DrawText(g, DriverSkills.Name(k), Theme.Base, new Point(x, y), Theme.Text);
            int segW = 14, gap = 3, sx = x + w - 6 * (segW + gap);
            for (int i = 0; i < 6; i++)
            {
                var c = i < v.Before[k] ? Theme.Accent : i < v.After[k] ? Theme.SkillGained : Theme.Track;
                using var b = new SolidBrush(c);
                g.FillRectangle(b, sx + i * (segW + gap), y + 4, segW, 8);
            }
            y += 20;
        }
        if (v.After.Xp > v.Before.Xp)
        {
            TextRenderer.DrawText(g, T("светлым — получено офлайн", "light — earned offline"), Theme.Small, new Point(x, y), Theme.Muted);
            y += 16;
        }
        y += 10;

        Section(g, T("Сейчас", "Now"), x, ref y, w);
        Ui.Dot(g, v.StateColor, x, y + 5);
        TextRenderer.DrawText(g, v.State, Theme.Bold, new Point(x + 14, y), v.StateColor);
        y += 22;
        if (v.Route != null)
        {
            TextRenderer.DrawText(g, v.Route, Theme.Bold, new Point(x, y), Theme.Text);
            y += 18;
            TextRenderer.DrawText(g, $"{v.Cargo} · {v.Km:N0} {T("км", "km")}", Theme.Base, new Point(x, y), Theme.Muted);
            y += 22;
            if (v.Progress is { } pr)
            {
                Ui.Bar(g, new Rectangle(x, y, w - 46, 8), pr, Theme.Accent);
                TextRenderer.DrawText(g, $"{pr:P0}", Theme.Base, new Point(x + w - 40, y - 4), Theme.Text);
                y += 18;
            }
            if (v.Delivery is { } dlv)
            {
                var left = LauncherService.FormatSpan((long)Math.Max(0, (dlv - DateTime.Now).TotalMinutes));
                TextRenderer.DrawText(g, T($"Доставка: {dlv:dd.MM HH:mm}  (через {left})", $"Delivery: {dlv:dd.MM HH:mm}  (in {left})"),
                    Theme.Base, new Point(x, y), Theme.Text);
                y += 24;
            }
        }
        if (v.Note.Length > 0)
        {
            var h = TextRenderer.MeasureText(g, v.Note, Theme.Base, new Size(w, 0), TextFormatFlags.WordBreak).Height;
            TextRenderer.DrawText(g, v.Note, Theme.Base, new Rectangle(x, y, w, h), Theme.Muted, TextFormatFlags.WordBreak);
            y += h + 6;
        }

        if (v.Schedule.Count > 0)
        {
            y += 6;
            Section(g, T("График рейса (реальное время)", "Job schedule (real time)"), x, ref y, w);
            foreach (var (at, what, past) in v.Schedule)
            {
                var c = past ? Theme.Idle : Theme.Text;
                TextRenderer.DrawText(g, at.ToString("dd.MM HH:mm"), Theme.Base, new Point(x, y), c);
                TextRenderer.DrawText(g, what, Theme.Base, new Point(x + 90, y), c);
                y += 18;
            }
        }

        if (v.OfflineJobs > 0)
        {
            y += 10;
            Section(g, T("Пока игра закрыта", "While the game is closed"), x, ref y, w);
            TextRenderer.DrawText(g, T($"Рейсов закрыто: {v.OfflineJobs}", $"Jobs completed: {v.OfflineJobs}"), Theme.Base, new Point(x, y), Theme.Text);
            y += 18;
            TextRenderer.DrawText(g, T($"Чистыми: {v.OfflineNetText} (оценка)", $"Net: {v.OfflineNetText} (estimate)"), Theme.Base, new Point(x, y), Theme.Text);
            y += 18;
            TextRenderer.DrawText(g, T($"Опыт: +{v.OfflineXp:N0}", $"XP: +{v.OfflineXp:N0}"), Theme.Base, new Point(x, y), Theme.Text);
            y += 18;
        }
        return y;
    }

    static void Section(Graphics g, string title, int x, ref int y, int w)
    {
        TextRenderer.DrawText(g, title.ToUpperInvariant(), Theme.Caps, new Point(x, y), Theme.Accent);
        using var p = new Pen(Theme.Border);
        int tw = TextRenderer.MeasureText(title.ToUpperInvariant(), Theme.Caps).Width;
        g.DrawLine(p, x + tw + 8, y + 9, x + w, y + 9);
        y += 22;
    }
}

sealed class BarChart : Control
{
    public string Title { get; set; } = "";
    public IReadOnlyList<(DateTime Day, long Value)> Data { get => _data; set { _data = value; _hover = -1; Invalidate(); } }
    public Func<long, string> Format { get; set; } = v => v.ToString("N0");
    IReadOnlyList<(DateTime Day, long Value)> _data = [];
    int _hover = -1;
    readonly ToolTip _tip = new() { InitialDelay = 0, ReshowDelay = 0 };
    Rectangle _plot;

    public BarChart()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Window;
    }

    static double Nice(double v)
    {
        if (v <= 0) return 1;
        double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) if (m * p >= v) return m * p;
        return 10 * p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        TextRenderer.DrawText(g, Title.ToUpperInvariant(), Theme.Caps, new Point(12, 10), Theme.Muted);
        if (_data.Count == 0)
        {
            TextRenderer.DrawText(g, T("Пока нет данных — появятся после офлайн-рейсов", "No data yet — appears after offline jobs"),
                Theme.Base, new Point(12, 36), Theme.Muted);
            return;
        }
        double max = Math.Max(0, _data.Max(d => d.Value)), min = Math.Min(0, _data.Min(d => d.Value));
        double step = Nice((max - min) / 4.0);
        double top = Math.Ceiling(max / step) * step, bottom = Math.Floor(min / step) * step;
        if (top == bottom) top = bottom + step;

        int labelW = Enumerable.Range(0, 6).Select(i => TextRenderer.MeasureText(Format((long)(bottom + i * step)), Theme.Small).Width).Max() + 16;
        _plot = new Rectangle(labelW, 36, Width - labelW - 14, Height - 36 - 26);
        if (_plot.Width < 20 || _plot.Height < 20) return;
        int Y(double v) => _plot.Bottom - (int)Math.Round((v - bottom) / (top - bottom) * _plot.Height);

        using var grid = new Pen(Theme.Grid);
        using var axis = new Pen(Theme.Border);
        for (double t = bottom; t <= top + step / 2; t += step)
        {
            int y = Y(t);
            g.DrawLine(Math.Abs(t) < step / 1000 ? axis : grid, _plot.Left, y, _plot.Right, y);
            var label = Format((long)t);
            var sz = TextRenderer.MeasureText(label, Theme.Small);
            TextRenderer.DrawText(g, label, Theme.Small, new Point(_plot.Left - sz.Width - 6, y - sz.Height / 2), Theme.Muted);
        }

        float slot = (float)_plot.Width / _data.Count;
        float barW = Math.Clamp(slot * 0.6f, 4, 28);
        int every = Math.Max(1, (int)Math.Ceiling(44 / slot));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < _data.Count; i++)
        {
            var (day, value) = _data[i];
            float x = _plot.Left + slot * i + (slot - barW) / 2;
            int y0 = Y(0), y1 = Y(value);
            if (y0 != y1)
            {
                var r = new RectangleF(x, Math.Min(y0, y1), barW, Math.Abs(y1 - y0));
                using var brush = new SolidBrush(i == _hover ? Theme.AccentHover : Theme.Accent);
                g.FillRectangle(brush, r);
            }
            if (i % every == 0)
            {
                var lbl = day.ToString("dd.MM");
                var sz = TextRenderer.MeasureText(lbl, Theme.Small);
                TextRenderer.DrawText(g, lbl, Theme.Small, new Point((int)(_plot.Left + slot * i + slot / 2 - sz.Width / 2), _plot.Bottom + 6), Theme.Muted);
            }
        }
        g.SmoothingMode = SmoothingMode.Default;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = -1;
        if (_data.Count > 0 && _plot.Width > 0 && e.X >= _plot.Left && e.X < _plot.Right && e.Y >= _plot.Top - 10 && e.Y <= _plot.Bottom + 20)
            idx = Math.Clamp((int)((e.X - _plot.Left) / ((float)_plot.Width / _data.Count)), 0, _data.Count - 1);
        if (idx == _hover) return;
        _hover = idx;
        Invalidate();
        if (idx >= 0) _tip.Show($"{_data[idx].Day:dd.MM.yyyy}: {Format(_data[idx].Value)}", this, e.X + 12, e.Y + 12);
        else _tip.Hide(this);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        _tip.Hide(this);
        Invalidate();
    }
}

// a closed profile list must not switch profiles on a stray mouse wheel
sealed class ProfileCombo : ComboBox
{
    const int WM_MOUSEWHEEL = 0x020A;

    // drawn by hand: a stock drop-down list stays light whatever its colours
    public ProfileCombo()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        BackColor = Theme.HeaderHover;
        ForeColor = Theme.HeaderText;
        ItemHeight = 22;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
        bool sel = (e.State & DrawItemState.Selected) != 0 && !edit;
        using (var b = new SolidBrush(sel ? Theme.Selection : edit ? Theme.HeaderHover : Theme.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
        if (sel) using (var a = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(a, e.Bounds.X, e.Bounds.Y, 3, e.Bounds.Height);
        if (e.Index >= 0)
            TextRenderer.DrawText(e.Graphics, Items[e.Index]?.ToString(), Theme.Bold, Rectangle.Inflate(e.Bounds, -6, 0),
                edit ? Theme.HeaderText : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEWHEEL && !DroppedDown) return;
        base.WndProc(ref m);
        if (m.Msg == 0x000F) PaintButton(); // WM_PAINT: the drop-down button is drawn by Windows in light colours
    }

    void PaintButton()
    {
        using var g = CreateGraphics();
        int w = SystemInformation.VerticalScrollBarWidth;
        var r = new Rectangle(ClientSize.Width - w - 1, 1, w, ClientSize.Height - 2);
        using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, r);
        using (var p = new Pen(Theme.HeaderBorder)) g.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        using var a = new SolidBrush(Enabled ? Theme.Accent : Theme.HeaderMuted);
        g.FillPolygon(a, new[] { new Point(cx - 4, cy - 2), new Point(cx + 4, cy - 2), new Point(cx, cy + 3) });
    }
}
