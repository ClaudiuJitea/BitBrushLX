// Color Match — BitBrushLX port of pyrochild's "Color Match" adjustment for Paint.NET
// (reverse-engineered with ilspycmd).
//
// The original's dialog asks for a reference picture (Browse…, PNG/BMP/JPG/GIF; right-clicking the thumbnail
// also offered "Paste" from the clipboard). It tallies the reference's red, green and blue histograms, tallies
// the current layer inside the selection, and remaps each channel of the selection so its histogram matches the
// reference's (UnaryPixelHistogramOps.HistogramMatch):
//
//   num  = reference pixel count, num2 = selection pixel count, num3 = num2 / num
//   reference histograms ·= num3 (truncated), num = (long)(num · num3)
//   selCdf[k] = Σ sel[l] / num2,  refCdf[k] = Σ ref[l] / num        (l ≤ k)
//   z[m] = the last n with refCdf[n] < selCdf[m]
//
// and then maps R, G and B through z, leaving alpha alone. With no reference loaded the original renders
// nothing, i.e. the layer is unchanged.
//
// Deviations
//   * The selection is tallied over its bounding box: effects here receive the selection's bounds, and the host
//     applies the exact selection shape afterwards.
//   * The clipboard "Paste" source is not offered; the reference is always a file.

using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.IO;
using BitBrush.Plugins;

namespace BitBrush.Plugins.Ports.ColorMatch;

public sealed class ColorMatchPlugin : IEffectPlugin
{
    public string Id => "ports.colormatch";
    public string Name => "Color Match";
    public string Version => "1.1.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new ColorMatchEffect() };
}

/// <summary>Matches the selection's colour distribution to a reference picture's.</summary>
public sealed class ColorMatchEffect : EffectBase
{
    private static readonly object CacheLock = new();
    private static (string Path, DateTime Stamp, long[][] Histogram)? _cache;

    public ColorMatchEffect()
    {
        Add(EffectProperty.File("Reference", "Reference image",
            new EffectFileSpec("Image Files (*.PNG *.BMP *.JPG *.GIF)", new[] { "*.png", "*.PNG", "*.bmp", "*.BMP", "*.jpg", "*.JPG", "*.jpeg", "*.JPEG", "*.gif", "*.GIF" })));
    }

    public override string Id => "port.colormatch";
    public override string Name => "Color Match";
    public override string Category => "Color";
    public override string Description => "Remaps the selection's red, green and blue tones to match those of a reference picture.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        CopySource(r);
        var roi = r.Roi.Intersect(r.Source.Bounds);
        if (roi.IsEmpty) return;

        var reference = ReferenceHistogram(r.Config.GetString("Reference"));
        if (reference is null) return;

        var selection = new[] { new long[256], new long[256], new long[256] };
        Tally(r.Source, roi, selection);
        var (z1, z2, z3) = HistogramMatch(reference, selection);
        MapPixels(r, (c, _, _) => new ColorBgra((byte)z3[c.B], (byte)z2[c.G], (byte)z1[c.R], c.A));
    }

    /// <summary>The reference file's RGB histogram, cached by path and modification time.</summary>
    private static long[][]? ReferenceHistogram(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        var stamp = File.GetLastWriteTimeUtc(path);
        lock (CacheLock)
        {
            if (_cache is { } c && c.Path == path && c.Stamp == stamp) return c.Histogram;
        }
        try
        {
            var loaded = ImageIO.Load(path);
            using var flat = loaded.Document.Flatten();
            var histogram = new[] { new long[256], new long[256], new long[256] };
            Tally(flat, flat.Bounds, histogram);
            lock (CacheLock) _cache = (path, stamp, histogram);
            return histogram;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>HistogramRgb.AddSurfaceRectangleToHistogram: [0] = R, [1] = G, [2] = B, every pixel counted.</summary>
    private static void Tally(Surface s, RectI area, long[][] histogram)
    {
        for (int y = area.Y; y < area.Bottom; y++)
        {
            int row = y * s.Width;
            for (int x = area.X; x < area.Right; x++)
            {
                var c = s.Pixels[row + x];
                histogram[2][c.B]++;
                histogram[1][c.G]++;
                histogram[0][c.R]++;
            }
        }
    }

    /// <summary>UnaryPixelHistogramOps.HistogramMatch(HistogramRgb src = reference, HistogramRgb dst = selection).</summary>
    private static (int[] Z1, int[] Z2, int[] Z3) HistogramMatch(long[][] reference, long[][] selection)
    {
        // The original scales its stored reference histogram in place; work on a copy so the cache stays intact.
        var src = reference.Select(h => (long[])h.Clone()).ToArray();
        var dst = selection;
        long num = 0, num2 = 0;
        for (int i = 0; i < 256; i++)
        {
            num += src[0][i];
            num2 += dst[0][i];
        }
        double num3 = (double)num2 / num;
        num = (long)(num * num3);
        for (int j = 0; j < 256; j++)
        {
            src[0][j] = (long)(src[0][j] * num3);
            src[1][j] = (long)(src[1][j] * num3);
            src[2][j] = (long)(src[2][j] * num3);
        }

        var selR = new double[256]; var refR = new double[256];
        var selG = new double[256]; var refG = new double[256];
        var selB = new double[256]; var refB = new double[256];
        for (int k = 0; k < 256; k++)
        {
            double a = 0, b = 0, c = 0, d = 0, e = 0, f = 0;
            // The original re-sums from zero for every k, in this order; kept for identical rounding.
            for (int l = 0; l <= k; l++)
            {
                a += (double)dst[0][l] / num2;
                b += (double)src[0][l] / num;
                c += (double)dst[1][l] / num2;
                d += (double)src[1][l] / num;
                e += (double)dst[2][l] / num2;
                f += (double)src[2][l] / num;
            }
            selR[k] = a; refR[k] = b;
            selG[k] = c; refG[k] = d;
            selB[k] = e; refB[k] = f;
        }

        var z1 = new int[256];
        var z2 = new int[256];
        var z3 = new int[256];
        for (int m = 0; m < 256; m++)
        {
            int v1 = 0, v2 = 0, v3 = 0;
            for (int n = 0; n < 256; n++)
            {
                if (refR[n] < selR[m]) v1 = n;
                if (refG[n] < selG[m]) v2 = n;
                if (refB[n] < selB[m]) v3 = n;
            }
            z1[m] = Math.Clamp(v1, 0, 255);
            z2[m] = Math.Clamp(v2, 0, 255);
            z3[m] = Math.Clamp(v3, 0, 255);
        }
        return (z1, z2, z3);
    }
}
