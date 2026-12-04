using BitBrush.Core;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Support;

/// <summary>
/// Transcriptions of the classic CPU effects the BoltBait pack composes (Gaussian blur, median,
/// oil painting, pencil sketch, sharpen, edge detect, vignette and the small adjustment chains).
/// </summary>
internal static class Classic
{
    public static void Gaussian(Surface src, Surface dst, RectI rect, int radius, CancellationToken ct = default)
        => Compat.GaussianBlur(src, dst, rect, radius, ct);

    public static void BrightnessContrast(Surface src, Surface dst, RectI rect, int brightness, int contrast)
        => Compat.BrightnessContrast(src, dst, rect, brightness, contrast);

    public static void Sharpen(Surface src, Surface dst, RectI rect, int amount, CancellationToken ct = default)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        int w = src.Width, h = src.Height;
        double a = Math.Clamp(amount, 1, 20) / 10.0;
        double center = 1.0 + 8.0 * a;
        Parallel.For(rect.Y, rect.Bottom, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = rect.X; x < rect.Right; x++)
            {
                double b = 0, g = 0, r = 0, aa = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int sy = Math.Clamp(y + dy, 0, h - 1);
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int sx = Math.Clamp(x + dx, 0, w - 1);
                        double k = dx == 0 && dy == 0 ? center : -a;
                        var c = src[sx, sy];
                        b += c.B * k; g += c.G * k; r += c.R * k; aa += c.A * k;
                    }
                }
                var s = src[x, y];
                dst[x, y] = new ColorBgra(Compat.ClampToByte(b), Compat.ClampToByte(g), Compat.ClampToByte(r), s.A);
            }
        });
    }

    public static void EdgeDetect(Surface src, Surface dst, RectI rect, double angleDegrees, CancellationToken ct = default)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        int w = src.Width, h = src.Height;
        double rad = angleDegrees * Math.PI / 180.0;
        double cx = Math.Cos(rad), cy = -Math.Sin(rad);
        // Two-sided derivative along the chosen direction, plus a light cross-derivative.
        Parallel.For(rect.Y, rect.Bottom, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = rect.X; x < rect.Right; x++)
            {
                var p1 = Compat.GetBilinearSample(src, (float)(x + cx), (float)(y + cy));
                var p2 = Compat.GetBilinearSample(src, (float)(x - cx), (float)(y - cy));
                int db = Math.Abs(p1.B - p2.B), dg = Math.Abs(p1.G - p2.G), dr = Math.Abs(p1.R - p2.R);
                int v = Math.Max(db, Math.Max(dg, dr));
                v = Math.Clamp(v * 2, 0, 255);
                var s = src[x, y];
                dst[x, y] = new ColorBgra((byte)v, (byte)v, (byte)v, s.A);
            }
        });
    }

    public static void Median(Surface src, Surface dst, RectI rect, int radius, int percentile, CancellationToken ct = default)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        radius = Math.Clamp(radius, 1, 30);
        int w = src.Width, h = src.Height;
        int n = (2 * radius + 1) * (2 * radius + 1);
        int pick = Math.Clamp((int)(percentile / 100.0 * (n - 1)), 0, n - 1);
        Parallel.For(rect.Y, rect.Bottom, new ParallelOptions { CancellationToken = ct },
            () => new MedianBuffers(),
            (y, _, buffer) =>
            {
                for (int x = rect.X; x < rect.Right; x++)
                {
                    Array.Clear(buffer.B); Array.Clear(buffer.G); Array.Clear(buffer.R); Array.Clear(buffer.A);
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        int sy = Math.Clamp(y + dy, 0, h - 1);
                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            int sx = Math.Clamp(x + dx, 0, w - 1);
                            var c = src[sx, sy];
                            buffer.B[c.B]++; buffer.G[c.G]++; buffer.R[c.R]++; buffer.A[c.A]++;
                        }
                    }
                    dst[x, y] = new ColorBgra(Nth(buffer.B, pick), Nth(buffer.G, pick), Nth(buffer.R, pick), Nth(buffer.A, pick));
                }
                return buffer;
            },
            _ => { });

        static byte Nth(int[] hist, int n)
        {
            int sum = 0;
            for (int i = 0; i < 256; i++) { sum += hist[i]; if (sum > n) return (byte)i; }
            return 255;
        }
    }

    public static void OilPainting(Surface src, Surface dst, RectI rect, int radius, int levels, CancellationToken ct = default)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        radius = Math.Clamp(radius, 1, 10);
        levels = Math.Clamp(levels, 2, 255);
        int w = src.Width, h = src.Height;
        Parallel.For(rect.Y, rect.Bottom, new ParallelOptions { CancellationToken = ct },
            () => new OilBuffers(levels),
            (y, _, buffer) =>
            {
                for (int x = rect.X; x < rect.Right; x++)
                {
                    buffer.Clear();
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        int sy = Math.Clamp(y + dy, 0, h - 1);
                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            int sx = Math.Clamp(x + dx, 0, w - 1);
                            var c = src[sx, sy];
                            int bin = (c.R + c.G + c.B) * levels / 768;
                            if (bin >= levels) bin = levels - 1;
                            buffer.Counts[bin]++;
                            buffer.B[bin] += c.B; buffer.G[bin] += c.G; buffer.R[bin] += c.R; buffer.A[bin] += c.A;
                        }
                    }
                    int best = 0;
                    for (int i = 1; i < levels; i++) if (buffer.Counts[i] > buffer.Counts[best]) best = i;
                    int cn = Math.Max(1, buffer.Counts[best]);
                    dst[x, y] = new ColorBgra((byte)(buffer.B[best] / cn), (byte)(buffer.G[best] / cn), (byte)(buffer.R[best] / cn), (byte)(buffer.A[best] / cn));
                }
                return buffer;
            },
            _ => { });
    }

    /// <summary>Separable box blur of a grey surface (the value lives in every colour channel), clamped at the edges.</summary>
    private static void BoxBlurGray(Surface gray, int radius)
    {
        int w = gray.Width, h = gray.Height;
        var line = new int[w * h];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int sum = 0;
                for (int d = -radius; d <= radius; d++) sum += gray[Math.Clamp(x + d, 0, w - 1), y].R;
                line[y * w + x] = sum;
            }
        });
        int n = (2 * radius + 1) * (2 * radius + 1);
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int sum = 0;
                for (int d = -radius; d <= radius; d++) sum += line[Math.Clamp(y + d, 0, h - 1) * w + x];
                byte v = (byte)Math.Clamp((sum + n / 2) / n, 0, 255);
                gray[x, y] = new ColorBgra(v, v, v, 255);
            }
        });
    }

    public static void PencilSketch(Surface src, Surface dst, RectI rect, int size, int contrast, CancellationToken ct = default)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        int w = src.Width, h = src.Height;
        size = Math.Clamp(size, 1, 20);
        using var gray = new Surface(w, h);
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                var c = src[x, y];
                byte v = (byte)((c.R * 299 + c.G * 587 + c.B * 114) / 1000);
                gray[x, y] = new ColorBgra(v, v, v, 255);
            }
        });
        // The pencil tip size widens the strokes: the grey image is box-blurred by (size - 1) first, which
        // spreads every edge over n = 2·(size - 1) + 1 pixels and divides its slope by n. The slope is scaled back
        // up by √n, so a wider tip draws a broader, still dark line without turning faint tonal steps (noise,
        // posterised bands) into contour lines. Size 1 is the plain 3×3 Sobel sketch.
        int tip = size - 1;
        double gain = Math.Sqrt(2 * tip + 1);
        if (tip > 0) BoxBlurGray(gray, tip);
        double k = Math.Clamp(contrast, 0, 100) / 100.0;
        Parallel.For(rect.Y, rect.Bottom, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = rect.X; x < rect.Right; x++)
            {
                int gx = 0, gy = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int sy = Math.Clamp(y + dy, 0, h - 1);
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int sx = Math.Clamp(x + dx, 0, w - 1);
                        int v = gray[sx, sy].R;
                        gx += dx * v; gy += dy * v;
                    }
                }
                int edge = Math.Min(255, (int)(Math.Sqrt(gx * gx + gy * gy) * gain * (1.0 + k * 2.0)));
                int tone = 255 - edge;
                // The original sketch has a light paper tone; keep it mostly white.
                tone = Math.Clamp((int)(tone * 0.92 + 10), 0, 255);
                byte a = (byte)(edge > 0 ? 255 : 0);
                dst[x, y] = new ColorBgra((byte)tone, (byte)tone, (byte)tone, a);
            }
        });
    }

    public static void Vignette(Surface src, Surface dst, RectI rect, RectI bounds, ColorBgra color, double transition, double strength, CancellationToken ct = default)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        transition = Math.Clamp(transition, 0.0001, 1.0);
        strength = Math.Clamp(strength, 0, 1);
        double cx = (bounds.X + bounds.Right - 1) / 2.0;
        double cy = (bounds.Y + bounds.Bottom - 1) / 2.0;
        double rx = Math.Max(1, bounds.Width / 2.0);
        double ry = Math.Max(1, bounds.Height / 2.0);
        Parallel.For(rect.Y, rect.Bottom, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = rect.X; x < rect.Right; x++)
            {
                double dx = (x - cx) / rx, dy = (y - cy) / ry;
                double d = Math.Sqrt(dx * dx + dy * dy);
                double inner = 1.0 - transition;
                double t = d <= inner ? 0 : Math.Clamp((d - inner) / transition, 0, 1);
                t = t * t * (3 - 2 * t) * strength;
                var s = src[x, y];
                dst[x, y] = new ColorBgra(
                    Compat.ClampToByte(s.B + (color.B - s.B) * t),
                    Compat.ClampToByte(s.G + (color.G - s.G) * t),
                    Compat.ClampToByte(s.R + (color.R - s.R) * t),
                    s.A);
            }
        });
    }

    public static void HueSaturationLightness(Surface src, Surface dst, RectI rect, double hue, double saturation, double lightness, CancellationToken ct = default)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        Parallel.For(rect.Y, rect.Bottom, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = rect.X; x < rect.Right; x++)
                dst[x, y] = PdnColor.SetHueSaturationLightness(src[x, y], hue, saturation, lightness);
        });
    }

    private sealed class MedianBuffers
    {
        public readonly int[] B = new int[256];
        public readonly int[] G = new int[256];
        public readonly int[] R = new int[256];
        public readonly int[] A = new int[256];
    }

    private sealed class OilBuffers
    {
        public readonly int[] Counts;
        public readonly long[] B;
        public readonly long[] G;
        public readonly long[] R;
        public readonly long[] A;
        public OilBuffers(int levels) { Counts = new int[levels]; B = new long[levels]; G = new long[levels]; R = new long[levels]; A = new long[levels]; }
        public void Clear() { Array.Clear(Counts); Array.Clear(B); Array.Clear(G); Array.Clear(R); Array.Clear(A); }
    }

    public static void CopyRect(Surface src, Surface dst, RectI rect)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        for (int y = rect.Y; y < rect.Bottom; y++)
            Array.Copy(src.Pixels, y * src.Width + rect.X, dst.Pixels, y * dst.Width + rect.X, rect.Width);
    }
}
