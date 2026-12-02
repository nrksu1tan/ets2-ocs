using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Ocs.Launcher;

// The app's mark: a job's way on a graphite tile, from where the truck starts (a ring) to where the job ends
// (a square), drawn like the routes on the map tab. Flat shapes only, so it stays sharp down to 16 px.
// app.ico is made from the same drawing (sizes 16 to 256); keep the two the same.
static class AppIcon
{
    static readonly Color Tile = Color.FromArgb(24, 27, 31);
    static readonly Color Edge = Color.FromArgb(58, 64, 72);
    static readonly Color Amber = Color.FromArgb(247, 168, 27);

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    public static Icon Create(int size, Color? dot = null)
    {
        using var bmp = Draw(size, dot);
        var h = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return icon;
    }

    // dot: a status light in the lower right corner (the tray icon)
    public static Bitmap Draw(int size, Color? dot = null)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
        // drawn on a 32-unit grid
        g.ScaleTransform(size / 32f, size / 32f);
        bool small = size < 24;

        using (var tile = Rounded(new RectangleF(1, 1, 30, 30), 7))
        {
            using var fill = new SolidBrush(Tile);
            g.FillPath(fill, tile);
            // an edge keeps the dark tile apart from a dark taskbar; at 16 px it would only blur
            if (!small) { using var edge = new Pen(Edge, Math.Max(1.5f * 32 / size, 0.35f)); g.DrawPath(edge, tile); }
        }

        // the way: out of the start, over to the other lane, into the end
        using (var road = new Pen(Amber, small ? 3.4f : 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawBezier(road, new PointF(8.5f, 22.5f), new PointF(16.5f, 22.5f), new PointF(15.5f, 9.5f), new PointF(23.5f, 9.5f));

        using (var amber = new SolidBrush(Amber))
        {
            // the start: a ring, as a standing truck is drawn on the map
            g.FillEllipse(amber, 4.3f, 18.3f, 8.4f, 8.4f);
            using var hole = new SolidBrush(Tile);
            if (!small) g.FillEllipse(hole, 6.8f, 20.8f, 3.4f, 3.4f);
            // the end of the job: a square
            g.FillRectangle(amber, 20.3f, 6.3f, 6.4f, 6.4f);
        }

        if (dot is { } c)
        {
            using var ring = new SolidBrush(Tile);
            using var fill = new SolidBrush(c);
            g.FillEllipse(ring, 19, 19, 13, 13);
            g.FillEllipse(fill, 21, 21, 9, 9);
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
