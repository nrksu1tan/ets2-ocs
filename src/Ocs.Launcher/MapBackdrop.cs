using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using TruckLib.HashFs;

namespace Ocs.Launcher;

// The map picture of the game's own UI (land, sea, country borders): four tiles in base.scs, joined into one image
// and kept as a PNG next to the other caches. Where on the map it lies is in GameMap.
static class MapBackdrop
{
    // side of the joined picture; the game's is twice that, which is 64 MB in memory
    const int Side = 2048;

    // stamp: what the picture is kept under, so a game update makes a new one
    public static Bitmap? Load(string gameDir, string cacheDir, string stamp)
    {
        var png = Path.Combine(cacheDir, $"mapbg-{stamp}.png");
        try
        {
            if (File.Exists(png))
                using (var cached = Image.FromStream(new MemoryStream(File.ReadAllBytes(png))))
                    return Premultiplied(cached);
        }
        catch (Exception e) when (e is IOException or ArgumentException or OutOfMemoryException) { }

        Bitmap? joined = null;
        try
        {
            using var r = HashFsReader.Open(Path.Combine(gameDir, "base.scs"));
            joined = Join(r);
            if (joined == null) return null;
            Directory.CreateDirectory(cacheDir);
            foreach (var old in Directory.GetFiles(cacheDir, "mapbg-*.png")) File.Delete(old);
            joined.Save(png, ImageFormat.Png);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            // the picture itself is still good when only keeping it failed
        }
        return joined;
    }

    static Bitmap? Join(IHashFsReader r)
    {
        var bmp = new Bitmap(Side, Side, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using var attrs = new ImageAttributes();
        attrs.SetWrapMode(WrapMode.TileFlipXY);
        // tiles go down the columns: 0 north-west, 1 south-west, 2 north-east, 3 south-east
        for (int i = 0; i < 4; i++)
        {
            using var tile = Tile(r, $"/material/ui/map/map{i}.tobj");
            if (tile == null) { bmp.Dispose(); return null; }
            g.DrawImage(tile, new Rectangle(i / 2 * (Side / 2), i % 2 * (Side / 2), Side / 2, Side / 2), 0, 0, tile.Width, tile.Height, GraphicsUnit.Pixel, attrs);
        }
        return bmp;
    }

    static Bitmap? Tile(IHashFsReader r, string path)
    {
        if (r.EntryExists(path) == EntryType.NotFound) return null;
        var dds = r.Extract(path).FirstOrDefault(p => p.Length > 148 && p[0] == 'D' && p[1] == 'D' && p[2] == 'S');
        return dds == null ? null : Portraits.Decode(dds);
    }

    static Bitmap Premultiplied(Image img)
    {
        var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(img, new Rectangle(0, 0, img.Width, img.Height));
        return bmp;
    }
}
