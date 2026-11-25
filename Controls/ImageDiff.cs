using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CompleteGit.Controls;

/// <summary>
/// Two versions of an image file decoded to pixels, and their per-pixel difference. Either side may be missing
/// (file added or deleted), in which case there is nothing to difference.
/// When the dimensions changed there are two ways to line the versions up, and which is right depends on what was
/// done to the image: the canvas grew or was cropped (keep the pixels 1:1 and find where the old image sits in the
/// new one), or the artwork was resampled (scale the old one to the new size).
/// </summary>
public sealed class ImageDiff
{
    /// <summary>Per image, and for the compared area. Bigger ones fall back to the text diff rather than eat gigabytes.</summary>
    private const long MaxPixels = 8192L * 8192;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".webp", ".dds", ".jxr", ".wdp",
    };

    /// <summary>True for file types Windows' imaging codecs can usually decode. Decoding can still fail; then there is no ImageDiff.</summary>
    public static bool IsImagePath(string path) => Extensions.Contains(Path.GetExtension(path));

    public sealed record Side(BitmapSource Bitmap, int Width, int Height, long Bytes)
    {
        public string Info => $"{Width} × {Height}   {FormatBytes(Bytes)}";
    }

    /// <summary>One way of lining the two versions up, and the difference image that results.</summary>
    public sealed class Comparison
    {
        /// <summary>The old image was resampled to the new one's size; otherwise both keep their pixels and sit at the offsets below.</summary>
        public bool Scaled { get; init; }
        /// <summary>Where the smaller image sits in the larger ("top left", "centre"…); empty when the sizes match or it was scaled.</summary>
        public string Anchor { get; init; } = "";
        /// <summary>The area both are drawn in: big enough to hold the two of them as placed.</summary>
        public int Width { get; init; }
        public int Height { get; init; }
        public int Ax { get; init; }
        public int Ay { get; init; }
        public int Bx { get; init; }
        public int By { get; init; }
        /// <summary>Differing pixels within the area both images cover.</summary>
        public long ChangedPixels { get; init; }
        public long SharedPixels => (long)(_sx1 - _sx0) * (_sy1 - _sy0);

        internal byte[] _diff = [];
        internal byte _max;
        internal int _sx0, _sy0, _sx1, _sy1; // the shared area
        private BitmapSource? _plain, _amplified;

        /// <summary>
        /// Black where the pixels match, the absolute per-channel difference where they don't. Area only one version
        /// covers is striped green (added) or red (removed) instead, with whatever is drawn there in a bright green or
        /// red, so a size change can't be mistaken for edits.
        /// Amplified, differences are scaled so the biggest is full brightness and faint changes can be seen.
        /// </summary>
        public BitmapSource Difference(bool amplify)
        {
            if (!amplify || _max is 0 or 255) return _plain ??= ToBitmap(_diff, Width, Height, PixelFormats.Bgr32);
            if (_amplified != null) return _amplified;
            var lut = new byte[256];
            for (int i = 0; i < 256; i++) lut[i] = (byte)Math.Min(255, i * 255 / _max);
            var scaled = (byte[])_diff.Clone();
            for (int y = _sy0; y < _sy1; y++)
                for (int i = (y * Width + _sx0) * 4, end = (y * Width + _sx1) * 4; i < end; i++) scaled[i] = lut[scaled[i]];
            return _amplified = ToBitmap(scaled, Width, Height, PixelFormats.Bgr32);
        }
    }

    public Side? A { get; private init; }
    public Side? B { get; private init; }
    /// <summary>Both versions exist and their dimensions differ.</summary>
    public bool Resized => _a != null && _b != null && (_a.Width != _b.Width || _a.Height != _b.Height);
    /// <summary>For a resized image: scaling the old one to fit matches the new one better than any 1:1 placement does.</summary>
    public bool AutoScaled { get; private set; }

    private Pixels? _a, _b;
    private (int Ax, int Ay, int Bx, int By, string Name) _anchor;
    private Comparison? _placed, _scaled;
    private bool _placedTooLarge;

    /// <summary>Decodes and compares off the UI thread. Null when there is no image to show: both sides missing, or one won't decode.</summary>
    public static Task<ImageDiff?> LoadAsync(byte[]? a, byte[]? b) => Task.Run(() => Build(a, b));

    private static ImageDiff? Build(byte[]? a, byte[]? b)
    {
        if (a == null && b == null) return null;
        Pixels? pa = null, pb = null;
        if (a != null && (pa = Decode(a)) == null) return null;
        if (b != null && (pb = Decode(b)) == null) return null;
        var result = new ImageDiff
        {
            A = pa == null ? null : new Side(ToBitmap(pa.Data, pa.Width, pa.Height, PixelFormats.Bgra32), pa.Width, pa.Height, a!.Length),
            B = pb == null ? null : new Side(ToBitmap(pb.Data, pb.Width, pb.Height, PixelFormats.Bgra32), pb.Width, pb.Height, b!.Length),
            _a = pa, _b = pb,
        };
        if (pa != null && pb != null)
        {
            if (result.Resized)
            {
                result._anchor = BestAnchor(pa, pb, out double placedScore);
                // Only when clearly better: a grown or cropped canvas matches exactly once placed, a resample never quite does.
                result.AutoScaled = ScaledScore(pa, pb) < placedScore * 0.8;
            }
            result.Compare(result.AutoScaled); // the one that will be shown first, while still off the UI thread
        }
        return result;
    }

    /// <summary>The difference with the old image scaled to fit, or placed 1:1. Null when a side is missing or the area is too large.</summary>
    public Comparison? Compare(bool scaled)
    {
        if (_a == null || _b == null) return null;
        if (scaled && Resized) return _scaled ??= Diff(Resample(_a, _b.Width, _b.Height), 0, 0, _b, 0, 0, _b.Width, _b.Height, true, "");
        if (_placed != null || _placedTooLarge) return _placed;
        int w = Math.Max(_a.Width, _b.Width), h = Math.Max(_a.Height, _b.Height);
        if ((long)w * h > MaxPixels) { _placedTooLarge = true; return null; }
        return _placed = Diff(_a, _anchor.Ax, _anchor.Ay, _b, _anchor.Bx, _anchor.By, w, h, false, _anchor.Name ?? "");
    }

    private static Comparison Diff(Pixels a, int ax, int ay, Pixels b, int bx, int by, int w, int h, bool scaled, string anchor)
    {
        var diff = new byte[w * h * 4];
        long changed = 0;
        int max = 0;
        var gate = new object();
        Parallel.For(0, h, () => (Changed: 0L, Max: 0), (y, _, local) =>
        {
            int ya = y - ay, yb = y - by;
            bool rowA = ya >= 0 && ya < a.Height, rowB = yb >= 0 && yb < b.Height;
            int id = y * w * 4;
            for (int x = 0; x < w; x++, id += 4)
            {
                int xa = x - ax, xb = x - bx;
                bool inA = rowA && xa >= 0 && xa < a.Width, inB = rowB && xb >= 0 && xb < b.Width;
                if (inA && inB)
                {
                    int ia = (ya * a.Width + xa) * 4, ib = (yb * b.Width + xb) * 4;
                    // The difference image is opaque, so a change in alpha is added to every channel and shows as grey.
                    int da = Math.Abs(a.Data[ia + 3] - b.Data[ib + 3]);
                    int db = Math.Min(255, Math.Abs(a.Data[ia] - b.Data[ib]) + da);
                    int dg = Math.Min(255, Math.Abs(a.Data[ia + 1] - b.Data[ib + 1]) + da);
                    int dr = Math.Min(255, Math.Abs(a.Data[ia + 2] - b.Data[ib + 2]) + da);
                    diff[id] = (byte)db; diff[id + 1] = (byte)dg; diff[id + 2] = (byte)dr;
                    int m = Math.Max(db, Math.Max(dg, dr));
                    if (m > 0) local.Changed++;
                    if (m > local.Max) local.Max = m;
                }
                else
                {
                    // Only in one version: diagonal stripes, green for area that was added and red for area that went.
                    // Anything drawn there (not transparent) stands out of the stripes in a bright green or red.
                    bool light = (((x + y) >> 2) & 1) == 0;
                    if (inB) Blend(light ? 0x2F : 0x22, light ? 0x6A : 0x4C, light ? 0x1F : 0x17, 0x8F, 0xFF, 0x7F, b.Data[(yb * b.Width + xb) * 4 + 3]);
                    else if (inA) Blend(light ? 0x26 : 0x1C, light ? 0x26 : 0x1C, light ? 0x7A : 0x58, 0x70, 0x70, 0xFF, a.Data[(ya * a.Width + xa) * 4 + 3]);
                    else diff[id] = diff[id + 1] = diff[id + 2] = 0x14;

                    void Blend(int sb, int sg, int sr, int cb, int cg, int cr, int alpha)
                    {
                        diff[id] = (byte)(sb + (cb - sb) * alpha / 255);
                        diff[id + 1] = (byte)(sg + (cg - sg) * alpha / 255);
                        diff[id + 2] = (byte)(sr + (cr - sr) * alpha / 255);
                    }
                }
            }
            return local;
        }, local => { lock (gate) { changed += local.Changed; max = Math.Max(max, local.Max); } });

        return new Comparison
        {
            Scaled = scaled, Anchor = anchor, Width = w, Height = h, Ax = ax, Ay = ay, Bx = bx, By = by, ChangedPixels = changed,
            _diff = diff, _max = (byte)max,
            _sx0 = Math.Max(ax, bx), _sy0 = Math.Max(ay, by),
            _sx1 = Math.Min(ax + a.Width, bx + b.Width), _sy1 = Math.Min(ay + a.Height, by + b.Height),
        };
    }

    // ---------------------------------------------------------------- lining up resized images

    /// <summary>
    /// Tries the smaller image against each edge, corner and the centre of the larger, and keeps the placement where
    /// the overlapping pixels differ least: padding added on the left should line up on the right, and so on.
    /// </summary>
    private static (int, int, int, int, string) BestAnchor(Pixels a, Pixels b, out double best)
    {
        int w = Math.Max(a.Width, b.Width), h = Math.Max(a.Height, b.Height);
        string[] vNames = ["top", "middle", "bottom"], hNames = ["left", "centre", "right"];
        (int, int, int, int, string) pick = (0, 0, 0, 0, "");
        best = double.MaxValue;
        for (int v = 0; v < 3; v++)
        {
            if (v > 0 && a.Height == b.Height) break;
            for (int hz = 0; hz < 3; hz++)
            {
                if (hz > 0 && a.Width == b.Width) break;
                int ax = (w - a.Width) * hz / 2, ay = (h - a.Height) * v / 2, bx = (w - b.Width) * hz / 2, by = (h - b.Height) * v / 2;
                double score = PlacedScore(a, ax, ay, b, bx, by);
                if (score >= best) continue; // ties keep the earlier, more conventional placement (top left first)
                best = score;
                string name = a.Height == b.Height ? hNames[hz] : a.Width == b.Width ? vNames[v] : v == 1 && hz == 1 ? "centre" : $"{vNames[v]} {hNames[hz]}";
                pick = (ax, ay, bx, by, name);
            }
        }
        return pick;
    }

    private const double ScoreSamples = 40000;

    /// <summary>Mean channel difference over a grid of sample points in the area both images cover.</summary>
    private static double PlacedScore(Pixels a, int ax, int ay, Pixels b, int bx, int by)
    {
        int x0 = Math.Max(ax, bx), y0 = Math.Max(ay, by), x1 = Math.Min(ax + a.Width, bx + b.Width), y1 = Math.Min(ay + a.Height, by + b.Height);
        if (x1 <= x0 || y1 <= y0) return double.MaxValue;
        int step = Math.Max(1, (int)Math.Sqrt((double)(x1 - x0) * (y1 - y0) / ScoreSamples));
        long sum = 0, n = 0;
        for (int y = y0; y < y1; y += step)
            for (int x = x0; x < x1; x += step, n++)
                sum += PixelDistance(a, x - ax, y - ay, b, x - bx, y - by);
        return (double)sum / n;
    }

    /// <summary>The same measure with the old image stretched over the new one.</summary>
    private static double ScaledScore(Pixels a, Pixels b)
    {
        int step = Math.Max(1, (int)Math.Sqrt((double)b.Width * b.Height / ScoreSamples));
        long sum = 0, n = 0;
        for (int y = 0; y < b.Height; y += step)
            for (int x = 0; x < b.Width; x += step, n++)
                sum += PixelDistance(a, (int)((long)x * a.Width / b.Width), (int)((long)y * a.Height / b.Height), b, x, y);
        return (double)sum / n;
    }

    private static int PixelDistance(Pixels a, int xa, int ya, Pixels b, int xb, int yb)
    {
        int ia = (ya * a.Width + xa) * 4, ib = (yb * b.Width + xb) * 4;
        return Math.Abs(a.Data[ia] - b.Data[ib]) + Math.Abs(a.Data[ia + 1] - b.Data[ib + 1])
             + Math.Abs(a.Data[ia + 2] - b.Data[ib + 2]) + Math.Abs(a.Data[ia + 3] - b.Data[ib + 3]);
    }

    private static Pixels Resample(Pixels p, int w, int h)
    {
        var scaled = new TransformedBitmap(ToBitmap(p.Data, p.Width, p.Height, PixelFormats.Bgra32),
            new ScaleTransform((double)w / p.Width, (double)h / p.Height));
        int tw = scaled.PixelWidth, th = scaled.PixelHeight;
        var px = new byte[tw * th * 4];
        scaled.CopyPixels(px, tw * 4, 0);
        if (tw == w && th == h) return new Pixels(px, w, h);
        // Rounding can leave it a pixel out; repeat or drop the last row/column to land on the exact size.
        var exact = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                Buffer.BlockCopy(px, (Math.Min(y, th - 1) * tw + Math.Min(x, tw - 1)) * 4, exact, (y * w + x) * 4, 4);
        return new Pixels(exact, w, h);
    }

    // ---------------------------------------------------------------- decoding

    private sealed record Pixels(byte[] Data, int Width, int Height);

    /// <summary>First frame as straight-alpha BGRA, or null when it isn't an image a codec on this machine understands.</summary>
    private static Pixels? Decode(byte[] data)
    {
        try
        {
            var decoder = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            BitmapSource frame = decoder.Frames[0];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            if (w <= 0 || h <= 0 || (long)w * h > MaxPixels) return null;
            if (frame.Format != PixelFormats.Bgra32) frame = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            var px = new byte[w * h * 4];
            frame.CopyPixels(px, w * 4, 0);
            return new Pixels(px, w, h);
        }
        catch (Exception) { return null; } // the codecs throw all sorts: NotSupported, FileFormat, COM, Overflow…
    }

    /// <summary>96 dpi whatever the file said, so actual size means one image pixel per layout pixel.</summary>
    private static BitmapSource ToBitmap(byte[] px, int w, int h, PixelFormat format)
    {
        var bmp = BitmapSource.Create(w, h, 96, 96, format, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    private static string FormatBytes(long n) => n < 1024 ? $"{n} bytes" : n < 1024 * 1024 ? $"{n / 1024.0:0.#} KB" : $"{n / (1024.0 * 1024):0.##} MB";
}
