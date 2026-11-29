using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Ocs.Launcher;

// Dark graphite with an amber accent, square corners and a condensed face, in the spirit of the game's own menus.
static class Theme
{
    public static readonly Color Window = Color.FromArgb(21, 24, 28);
    public static readonly Color Panel = Color.FromArgb(29, 33, 38);
    public static readonly Color Raised = Color.FromArgb(36, 41, 47);
    public static readonly Color Border = Color.FromArgb(48, 54, 61);
    public static readonly Color Grid = Color.FromArgb(34, 38, 44);
    public static readonly Color Track = Color.FromArgb(44, 50, 57);
    public static readonly Color Text = Color.FromArgb(230, 231, 233);
    public static readonly Color Muted = Color.FromArgb(140, 147, 155);

    public static readonly Color Header = Color.FromArgb(14, 16, 19);
    public static readonly Color HeaderText = Color.FromArgb(236, 237, 239);
    public static readonly Color HeaderMuted = Color.FromArgb(128, 135, 143);
    public static readonly Color HeaderBorder = Color.FromArgb(52, 58, 66);
    public static readonly Color HeaderHover = Color.FromArgb(34, 38, 44);

    public static readonly Color Accent = Color.FromArgb(247, 168, 27);
    public static readonly Color AccentHover = Color.FromArgb(255, 188, 64);
    public static readonly Color AccentSoft = Color.FromArgb(120, 88, 30);
    public static readonly Color AccentText = Color.FromArgb(18, 20, 23);

    public static readonly Color Driving = Color.FromArgb(112, 191, 76);
    public static readonly Color Resting = Color.FromArgb(84, 156, 230);
    public static readonly Color Idle = Color.FromArgb(118, 125, 133);
    public static readonly Color Warn = Color.FromArgb(243, 178, 70);
    public static readonly Color WarnBack = Color.FromArgb(46, 37, 20);
    public static readonly Color RowAlt = Color.FromArgb(25, 28, 33);
    public static readonly Color RowHover = Color.FromArgb(33, 37, 43);
    public static readonly Color Selection = Color.FromArgb(48, 42, 30);

    public static readonly Color MapBack = Color.FromArgb(17, 20, 23);
    public static readonly Color CityDot = Color.FromArgb(70, 78, 87);
    public static readonly Color SkillGained = Color.FromArgb(84, 156, 230);

    static readonly HashSet<string> Families = new(new System.Drawing.Text.InstalledFontCollection().Families.Select(f => f.Name));
    static Font F(string family, float size, string fallback = "Segoe UI", FontStyle style = FontStyle.Regular) =>
        new(Families.Contains(family) ? family : fallback, size, style);

    public static readonly Font Base = F("Bahnschrift", 9.75f);
    public static readonly Font Small = F("Bahnschrift", 8.5f);
    public static readonly Font Bold = F("Bahnschrift SemiBold", 9.75f, "Segoe UI Semibold");
    public static readonly Font Title = F("Bahnschrift SemiBold", 12f, "Segoe UI Semibold");
    public static readonly Font Big = F("Bahnschrift SemiBold Condensed", 20f, "Segoe UI Semibold");
    public static readonly Font Metric = F("Bahnschrift SemiBold", 16f, "Segoe UI Semibold");
    // captions, column headers and tabs: condensed capitals
    public static readonly Font Caps = F("Bahnschrift SemiBold SemiConden", 8.75f, "Segoe UI Semibold");
    public static readonly Font CapsLarge = F("Bahnschrift SemiBold SemiConden", 10.5f, "Segoe UI Semibold");
    public static readonly Font Mono = F("Cascadia Mono", 9f, "Consolas");

    // ---- applying the theme to stock WinForms controls ----

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    public static void DarkScrollbars(Control c, string theme = "DarkMode_Explorer")
    {
        if (c.IsHandleCreated) SetWindowTheme(c.Handle, theme, null);
        else c.HandleCreated += (_, _) => SetWindowTheme(c.Handle, theme, null);
    }

    static void DarkTitleBar(Form f)
    {
        void Set()
        {
            int on = 1;
            if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4);
        }
        if (f.IsHandleCreated) Set(); else f.HandleCreated += (_, _) => Set();
    }

    // dark title bar, then every control inside, including the ones added later
    public static void Apply(Form f)
    {
        DarkTitleBar(f);
        if (IsSystem(f.BackColor)) f.BackColor = Window;
        f.ForeColor = Text;
        Style(f);
    }

    static bool IsSystem(Color c) => c.IsSystemColor || c == Color.White || c.IsEmpty;

    static void Style(Control c)
    {
        switch (c)
        {
            case ListView lv: ListStyle.Apply(lv); break;
            case DataGridView dgv:
                foreach (Control sb in dgv.Controls) if (sb is ScrollBar) DarkScrollbars(sb);
                break;
            case TextBox tb:
                if (IsSystem(tb.BackColor)) tb.BackColor = tb.ReadOnly && tb.BorderStyle == BorderStyle.None ? Window : Raised;
                tb.ForeColor = Text;
                if (tb.BorderStyle == BorderStyle.Fixed3D) tb.BorderStyle = BorderStyle.FixedSingle;
                if (tb.Multiline) DarkScrollbars(tb);
                break;
            case ComboBox cb:
                cb.FlatStyle = FlatStyle.Flat;
                cb.BackColor = Raised;
                cb.ForeColor = Text;
                break;
            case NumericUpDown nud:
                nud.BackColor = Raised; nud.ForeColor = Text; nud.BorderStyle = BorderStyle.FixedSingle;
                break;
            case LinkLabel ll:
                ll.LinkColor = Accent; ll.ActiveLinkColor = AccentHover; ll.VisitedLinkColor = Accent; ll.DisabledLinkColor = Muted;
                break;
            case CheckBox or RadioButton:
                if (IsSystem(c.ForeColor)) c.ForeColor = Text;
                ((ButtonBase)c).FlatStyle = FlatStyle.Flat;
                ((ButtonBase)c).FlatAppearance.BorderColor = Border;
                ((ButtonBase)c).FlatAppearance.CheckedBackColor = Accent;
                break;
            case Button b when b.FlatStyle != FlatStyle.Flat:
                Ui.MakeSecondary(b);
                break;
            case ScrollableControl sc when sc.AutoScroll:
                DarkScrollbars(sc);
                break;
        }
        if (c is Label or GroupBox && IsSystem(c.ForeColor)) c.ForeColor = Text;
        if (c is System.Windows.Forms.Panel or GroupBox or TabPage or SplitterPanel or SplitContainer or FlowLayoutPanel or TableLayoutPanel or UserControl
            && IsSystem(c.BackColor)) c.BackColor = Window;
        foreach (Control child in c.Controls) Style(child);
        c.ControlAdded -= OnAdded;
        c.ControlAdded += OnAdded;
    }

    static void OnAdded(object? sender, ControlEventArgs e) { if (e.Control != null) Style(e.Control); }
}

// menus, the tray menu and the status bar
sealed class DarkRenderer : ToolStripProfessionalRenderer
{
    public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (e.Item.Owner is not StatusStrip) e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Muted;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.Muted;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = new Rectangle(e.ImageRectangle.X + 3, e.ImageRectangle.Y + 3, e.ImageRectangle.Width - 6, e.ImageRectangle.Height - 6);
        using var b = new SolidBrush(Theme.Accent);
        e.Graphics.FillRectangle(b, r);
    }

    protected override void OnRenderStatusStripSizingGrip(ToolStripRenderEventArgs e) { }

    sealed class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Panel;
        public override Color ImageMarginGradientBegin => Theme.Panel;
        public override Color ImageMarginGradientMiddle => Theme.Panel;
        public override Color ImageMarginGradientEnd => Theme.Panel;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Theme.Selection;
        public override Color MenuItemSelected => Theme.Selection;
        public override Color MenuItemSelectedGradientBegin => Theme.Selection;
        public override Color MenuItemSelectedGradientEnd => Theme.Selection;
        public override Color MenuItemPressedGradientBegin => Theme.Raised;
        public override Color MenuItemPressedGradientEnd => Theme.Raised;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Panel;
        public override Color CheckBackground => Theme.Panel;
        public override Color CheckSelectedBackground => Theme.Selection;
        public override Color CheckPressedBackground => Theme.Selection;
        public override Color StatusStripGradientBegin => Theme.Header;
        public override Color StatusStripGradientEnd => Theme.Header;
        public override Color ToolStripBorder => Theme.Border;
        public override Color ButtonSelectedHighlight => Theme.Selection;
        public override Color ButtonSelectedBorder => Theme.Border;
    }
}

// Details-view lists drawn by hand: the stock ones stay white whatever their colours are set to.
static class ListStyle
{
    static readonly HashSet<ListView> Done = [];

    public static void Apply(ListView lv)
    {
        if (!Done.Add(lv)) return;
        lv.OwnerDraw = true;
        lv.BackColor = Theme.Window;
        lv.ForeColor = Theme.Text;
        lv.BorderStyle = BorderStyle.None;
        lv.FullRowSelect = true;
        lv.Font = Theme.Base;
        // taller rows: a 1-pixel-wide image list sets the row height
        lv.SmallImageList ??= new ImageList { ImageSize = new Size(1, 24) };
        Theme.DarkScrollbars(lv);
        typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(lv, true);
        // what the list paints itself (past the last column, below the last row, the rest of the header) is painted over
        if (lv.IsHandleCreated) ListPainter.Attach(lv);
        lv.HandleCreated += (_, _) => ListPainter.Attach(lv);
        lv.DrawColumnHeader += (_, e) => Header(e);
        lv.DrawItem += (_, e) => { if (lv.View != View.Details) e.DrawDefault = true; };
        lv.DrawSubItem += (_, e) => Cell(lv, e);
        lv.MouseMove += (_, e) =>
        {
            var hot = lv.GetItemAt(e.X, e.Y);
            if (lv.Tag == hot) return;
            if (lv.Tag is ListViewItem old && old.ListView != null) lv.Invalidate(RowRect(lv, old));
            lv.Tag = hot;
            if (hot != null) lv.Invalidate(RowRect(lv, hot));
        };
        lv.MouseLeave += (_, _) => { if (lv.Tag is ListViewItem it && it.ListView != null) { lv.Tag = null; lv.Invalidate(RowRect(lv, it)); } };
    }

    static Rectangle RowRect(ListView lv, ListViewItem it) => new(0, it.Bounds.Y, lv.ClientSize.Width, it.Bounds.Height);

    public static Color RowBack(ListView lv, ListViewItem it) =>
        it.Selected ? Theme.Selection : lv.Tag == it ? Theme.RowHover : it.Index % 2 == 1 ? Theme.RowAlt : Theme.Window;

    static TextFormatFlags Align(HorizontalAlignment a) => a switch
    {
        HorizontalAlignment.Right => TextFormatFlags.Right,
        HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
        _ => TextFormatFlags.Left,
    };

    public static void PaintHeaderBack(Graphics g, Rectangle r)
    {
        using (var b = new SolidBrush(Theme.Panel)) g.FillRectangle(b, r);
        using var p = new Pen(Theme.Border);
        g.DrawLine(p, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);
    }

    static void Header(DrawListViewColumnHeaderEventArgs e)
    {
        PaintHeaderBack(e.Graphics, e.Bounds);
        var r = Rectangle.Inflate(e.Bounds, -8, 0);
        TextRenderer.DrawText(e.Graphics, e.Header?.Text.ToUpperInvariant(), Theme.Caps, r, Theme.Muted,
            Align(e.Header?.TextAlign ?? HorizontalAlignment.Left) | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    static void Cell(ListView lv, DrawListViewSubItemEventArgs e)
    {
        if (e.Item == null) return;
        var g = e.Graphics;
        using (var b = new SolidBrush(RowBack(lv, e.Item))) g.FillRectangle(b, e.Bounds);
        if (e.Item.Selected && e.ColumnIndex == 0)
            using (var a = new SolidBrush(Theme.Accent)) g.FillRectangle(a, e.Bounds.X, e.Bounds.Y, 3, e.Bounds.Height);
        if (e.SubItem == null) return;
        var ink = e.Item.ForeColor.IsSystemColor || e.Item.ForeColor == Color.Empty ? Theme.Text : e.Item.ForeColor;
        var r = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height);
        TextRenderer.DrawText(g, e.SubItem.Text, e.Item.Font ?? Theme.Base, r, ink,
            Align(lv.Columns[e.ColumnIndex].TextAlign) | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }
}

// Paints, after the list and its header have painted themselves, the parts they paint in stock colours:
// the rest of each row past the last column, the empty area below the rows, and the header past the last column.
sealed class ListPainter : NativeWindow
{
    const int WM_PAINT = 0x000F, LVM_GETHEADER = 0x101F, HDM_GETITEMCOUNT = 0x1200, HDM_GETITEMRECT = 0x1207;
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref RECT l);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    struct RECT { public int L, T, R, B; }

    readonly ListView _lv;
    readonly bool _isHeader;
    static readonly Dictionary<IntPtr, ListPainter> Attached = [];

    ListPainter(ListView lv, IntPtr handle, bool header)
    {
        _lv = lv;
        _isHeader = header;
        AssignHandle(handle);
        Attached[handle] = this;
    }

    public static void Attach(ListView lv)
    {
        if (!Attached.ContainsKey(lv.Handle)) new ListPainter(lv, lv.Handle, false);
        var header = SendMessage(lv.Handle, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
        if (header != IntPtr.Zero && !Attached.ContainsKey(header)) new ListPainter(lv, header, true);
        lv.HandleDestroyed += (_, _) =>
        {
            foreach (var k in Attached.Where(kv => kv.Value._lv == lv).Select(kv => kv.Key).ToList())
            {
                Attached[k].ReleaseHandle();
                Attached.Remove(k);
            }
        };
    }

    // right edge of the last column, in header (and list) coordinates
    static int ColumnsRight(IntPtr header)
    {
        int n = (int)SendMessage(header, HDM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
        if (n <= 0) return 0;
        var r = new RECT();
        SendMessage(header, HDM_GETITEMRECT, n - 1, ref r);
        return r.R;
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != WM_PAINT || _lv.View != View.Details) return;
        if (_isHeader) PaintHeader(); else PaintList();
    }

    void PaintHeader()
    {
        GetClientRect(Handle, out var c);
        int right = ColumnsRight(Handle);
        if (right >= c.R) return;
        var dc = GetDC(Handle);
        try
        {
            using var g = Graphics.FromHdc(dc);
            ListStyle.PaintHeaderBack(g, new Rectangle(right, 0, c.R - right, c.B));
        }
        finally { ReleaseDC(Handle, dc); }
    }

    void PaintList()
    {
        int w = _lv.ClientSize.Width, h = _lv.ClientSize.Height;
        var header = SendMessage(_lv.Handle, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
        int top = header != IntPtr.Zero && GetClientRect(header, out var hr) ? hr.B : 0;
        using var g = _lv.CreateGraphics();
        int bottom = top;
        if (_lv.Items.Count > 0)
        {
            for (int i = _lv.TopItem?.Index ?? 0; i < _lv.Items.Count; i++)
            {
                var it = _lv.Items[i];
                var b = it.Bounds;
                if (b.Top >= h) break;
                if (b.Right < w)
                    using (var br = new SolidBrush(ListStyle.RowBack(_lv, it))) g.FillRectangle(br, b.Right, b.Y, w - b.Right, b.Height);
                bottom = b.Bottom;
            }
        }
        int from = Math.Max(top, bottom);
        if (from < h)
            using (var br = new SolidBrush(_lv.BackColor)) g.FillRectangle(br, 0, from, w, h - from);
    }
}

// Tabs with the stock header and border taken away; TabStrip draws the header.
sealed class FlatTabs : TabControl
{
    const int TCM_ADJUSTRECT = 0x1328;

    public FlatTabs()
    {
        Appearance = TabAppearance.Buttons;
        SizeMode = TabSizeMode.Fixed;
        ItemSize = new Size(0, 1);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == TCM_ADJUSTRECT && !DesignMode) { m.Result = 1; return; }
        base.WndProc(ref m);
    }
}

sealed class TabStrip : Control
{
    readonly TabControl _tabs;
    readonly List<(Rectangle R, int Index)> _hits = [];
    int _hover = -1;

    public TabStrip(TabControl tabs)
    {
        _tabs = tabs;
        DoubleBuffered = true;
        ResizeRedraw = true;
        Height = 36;
        Dock = DockStyle.Top;
        BackColor = Theme.Panel;
        Cursor = Cursors.Hand;
        tabs.SelectedIndexChanged += (_, _) => Invalidate();
        tabs.ControlAdded += (_, e) => { if (e.Control != null) e.Control.TextChanged += (_, _) => Invalidate(); Invalidate(); };
        foreach (TabPage p in tabs.TabPages) p.TextChanged += (_, _) => Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        _hits.Clear();
        using (var line = new Pen(Theme.Border)) g.DrawLine(line, 0, Height - 1, Width, Height - 1);
        int x = 10;
        for (int i = 0; i < _tabs.TabCount; i++)
        {
            var text = _tabs.TabPages[i].Text.ToUpperInvariant();
            int w = TextRenderer.MeasureText(text, Theme.Caps).Width + 22;
            var r = new Rectangle(x, 0, w, Height);
            bool on = i == _tabs.SelectedIndex;
            if (i == _hover && !on) using (var b = new SolidBrush(Theme.RowHover)) g.FillRectangle(b, r);
            TextRenderer.DrawText(g, text, Theme.Caps, r, on ? Theme.Text : i == _hover ? Theme.Text : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (on) using (var a = new SolidBrush(Theme.Accent)) g.FillRectangle(a, r.X + 6, Height - 3, r.Width - 12, 3);
            _hits.Add((r, i));
            x += w;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = HitAt(e.Location);
        if (h != _hover) { _hover = h; Invalidate(); }
    }

    int HitAt(Point p) { int i = _hits.FindIndex(t => t.R.Contains(p)); return i < 0 ? -1 : _hits[i].Index; }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int h = HitAt(e.Location);
        if (h >= 0) _tabs.SelectedIndex = h;
    }
}

static class AppIcon
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    public static Icon Create(int size, Color? dot = null)
    {
        using var bmp = Draw(size, dot);
        var h = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return icon;
    }

    public static Bitmap Draw(int size, Color? dot = null)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float s = size / 32f;
        using var body = new SolidBrush(Theme.Accent);
        using var rounded = Rounded(new RectangleF(1 * s, 1 * s, 30 * s, 30 * s), 4 * s);
        g.FillPath(body, rounded);
        using var ink = new SolidBrush(Theme.Header);
        g.FillRectangle(ink, 5 * s, 9 * s, 13 * s, 11 * s);
        g.FillRectangle(ink, 19 * s, 12 * s, 8 * s, 8 * s);
        using var win = new SolidBrush(Theme.Accent);
        g.FillRectangle(win, 21 * s, 13.5f * s, 4 * s, 3 * s);
        g.FillEllipse(ink, 7 * s, 20 * s, 5 * s, 5 * s);
        g.FillEllipse(ink, 20 * s, 20 * s, 5 * s, 5 * s);
        if (dot is { } c)
        {
            using var ring = new SolidBrush(Theme.Header);
            using var fill = new SolidBrush(c);
            g.FillEllipse(ring, 19 * s, 19 * s, 13 * s, 13 * s);
            g.FillEllipse(fill, 21 * s, 21 * s, 9 * s, 9 * s);
        }
        return bmp;
    }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        if (radius < 0.5f) { p.AddRectangle(r); return p; }
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
