using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Ocs.Core;
using TruckLib.HashFs;

namespace Ocs.Launcher;

static class Portraits
{
    static readonly Dictionary<string, Image?> Cache = [];
    static readonly object Gate = new();
    static readonly string Dir = Path.Combine(Path.GetDirectoryName(Store.DefaultPath)!, "portraits");
    static string? _gameDir;
    static bool _tried;
    static int[]? _all;

    public static int NumberOf(string driverId) => int.TryParse(driverId.Replace("driver.", ""), out var n) ? n : -1;

    public static Image? For(int number, bool small = false)
    {
        if (number < 0) return null;
        var key = number + (small ? "s" : "");
        lock (Gate) if (Cache.TryGetValue(key, out var hit)) return hit;
        Image? img = FromDisk(key);
        if (img == null)
        {
            var dir = GameDir();
            if (dir != null)
                try
                {
                    using var r = HashFsReader.Open(Path.Combine(dir, "base.scs"));
                    img = Extract(r, number, small) ?? (small ? Extract(r, number, false) : null);
                }
                catch { img = null; }
        }
        lock (Gate) Cache[key] = img;
        return img;
    }

    public static int[] All()
    {
        if (_all != null) return _all;
        var dir = GameDir();
        if (dir == null) return _all = [];
        try
        {
            using var r = HashFsReader.Open(Path.Combine(dir, "base.scs"));
            return _all = r.GetDirectoryListing("/material/ui/driver", false, false).Files
                .Where(f => f.EndsWith(".tobj")).Select(f => int.TryParse(f[..^5], out var n) ? n : -1)
                .Where(n => n >= 0).Order().ToArray();
        }
        catch { return _all = []; }
    }

    public static void Preload(IEnumerable<int> numbers, Action<int, Image?> done)
    {
        var dir = GameDir();
        IHashFsReader? r = null;
        try
        {
            foreach (var n in numbers)
            {
                var key = n.ToString();
                Image? img;
                lock (Gate) Cache.TryGetValue(key, out img);
                img ??= FromDisk(key);
                if (img == null && dir != null)
                {
                    r ??= HashFsReader.Open(Path.Combine(dir, "base.scs"));
                    img = Extract(r, n, false);
                }
                lock (Gate) Cache[key] = img;
                done(n, img);
            }
        }
        catch { }
        finally { r?.Dispose(); }
    }

    static Image? FromDisk(string key)
    {
        var png = Path.Combine(Dir, key + ".png");
        try { return File.Exists(png) ? Image.FromStream(new MemoryStream(File.ReadAllBytes(png))) : null; }
        catch { return null; }
    }

    static Image? Extract(IHashFsReader r, int number, bool small)
    {
        var path = small ? $"/material/ui/driver/small/{number}.tobj" : $"/material/ui/driver/{number}.tobj";
        if (r.EntryExists(path) == EntryType.NotFound) return null;
        var dds = r.Extract(path).FirstOrDefault(p => p.Length > 148 && p[0] == 'D' && p[1] == 'D' && p[2] == 'S');
        var bmp = dds == null ? null : Decode(dds);
        if (bmp == null) return null;
        try
        {
            Directory.CreateDirectory(Dir);
            bmp.Save(Path.Combine(Dir, number + (small ? "s" : "") + ".png"), ImageFormat.Png);
        }
        catch { }
        return bmp;
    }

    static string? GameDir()
    {
        if (!_tried) { _gameDir = GameDefs.FindGameDir(); _tried = true; }
        return _gameDir;
    }

    // an uncompressed 32-bit DDS, which is what the game's UI pictures are
    public static Bitmap? Decode(byte[] d)
    {
        int h = BitConverter.ToInt32(d, 12), w = BitConverter.ToInt32(d, 16);
        int pfFlags = BitConverter.ToInt32(d, 80), bits = BitConverter.ToInt32(d, 88);
        string fourcc = System.Text.Encoding.ASCII.GetString(d, 84, 4);
        int offset;
        if (fourcc == "DX10")
        {
            int fmt = BitConverter.ToInt32(d, 128);
            if (fmt is not (87 or 91)) return null;
            offset = 148;
        }
        else if ((pfFlags & 0x40) != 0 && bits == 32) offset = 128;
        else return null;
        if (w <= 0 || h <= 0 || d.Length < offset + w * h * 4) return null;
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (int y = 0; y < h; y++) Marshal.Copy(d, offset + y * w * 4, data.Scan0 + y * data.Stride, w * 4);
        bmp.UnlockBits(data);
        return bmp;
    }

    public static void DrawRound(Graphics g, Image? img, Rectangle r, string fallback)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        using var clip = new GraphicsPath();
        clip.AddEllipse(r);
        if (img != null)
        {
            var state = g.Save();
            g.SetClip(clip);
            g.DrawImage(img, r);
            g.Restore(state);
        }
        else
        {
            using var b = new SolidBrush(Theme.Track);
            g.FillPath(b, clip);
            TextRenderer.DrawText(g, fallback, Theme.Small, r, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        using var pen = new Pen(Theme.Border);
        g.DrawEllipse(pen, r);
        g.SmoothingMode = SmoothingMode.Default;
    }
}
