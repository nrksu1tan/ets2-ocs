using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Ocs.Launcher;

static class Theme
{
    public static readonly Color Window = Color.White;
    public static readonly Color Panel = Color.FromArgb(247, 247, 245);
    public static readonly Color Border = Color.FromArgb(226, 226, 222);
    public static readonly Color Text = Color.FromArgb(28, 30, 33);
    public static readonly Color Muted = Color.FromArgb(108, 112, 118);

    public static readonly Color Header = Color.FromArgb(29, 33, 38);
    public static readonly Color HeaderText = Color.FromArgb(240, 241, 242);
    public static readonly Color HeaderMuted = Color.FromArgb(150, 156, 164);
    public static readonly Color HeaderBorder = Color.FromArgb(62, 68, 76);

    public static readonly Color Accent = Color.FromArgb(232, 126, 36);
    public static readonly Color AccentHover = Color.FromArgb(209, 106, 20);
    public static readonly Color AccentSoft = Color.FromArgb(247, 196, 150);

    public static readonly Color Driving = Color.FromArgb(46, 125, 50);
    public static readonly Color Resting = Color.FromArgb(52, 101, 164);
    public static readonly Color Idle = Color.FromArgb(146, 150, 156);
    public static readonly Color Warn = Color.FromArgb(146, 82, 0);
    public static readonly Color WarnBack = Color.FromArgb(255, 245, 228);
    public static readonly Color RowAlt = Color.FromArgb(251, 251, 250);
    public static readonly Color Selection = Color.FromArgb(255, 241, 226);

    public static readonly Font Base = new("Segoe UI", 9f);
    public static readonly Font Small = new("Segoe UI", 8f);
    public static readonly Font Bold = new("Segoe UI Semibold", 9f);
    public static readonly Font Title = new("Segoe UI Semibold", 11f);
    public static readonly Font Big = new("Segoe UI Semibold", 16f);
    public static readonly Font Metric = new("Segoe UI Semibold", 15f);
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
        using var rounded = Rounded(new RectangleF(1 * s, 1 * s, 30 * s, 30 * s), 7 * s);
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
            using var ring = new SolidBrush(Color.White);
            using var fill = new SolidBrush(c);
            g.FillEllipse(ring, 19 * s, 19 * s, 13 * s, 13 * s);
            g.FillEllipse(fill, 21 * s, 21 * s, 9 * s, 9 * s);
        }
        return bmp;
    }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
