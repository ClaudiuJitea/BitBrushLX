using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using BitBrush.Core;

namespace BitBrush.Imaging;

public readonly record struct HslColor(double H, double S, double L);

public static class EffectMath
{
    public static HslColor ToHsl(ColorBgra c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2;
        double h = 0, s = 0;
        if (max - min > 1e-9)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6;
        }
        return new HslColor(h, s, l);
    }

    public static ColorBgra FromHsl(HslColor hsl, byte alpha = 255)
    {
        double h = hsl.H - Math.Floor(hsl.H);
        double s = Math.Clamp(hsl.S, 0, 1);
        double l = Math.Clamp(hsl.L, 0, 1);
        double r, g, b;
        if (s < 1e-9) { r = g = b = l; }
        else
        {
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            double p = 2 * l - q;
            r = Hue2Rgb(p, q, h + 1.0 / 3);
            g = Hue2Rgb(p, q, h);
            b = Hue2Rgb(p, q, h - 1.0 / 3);
        }
        return ColorBgra.FromNormalized(r, g, b, alpha);
    }

    private static double Hue2Rgb(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 1.0 / 2) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }

    public static double Luminance(ColorBgra c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    public static ColorBgra Gray(byte v) => new(v, v, v, 255);

    public static double SmoothStep(double edge0, double edge1, double x)
    {
        double t = Math.Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Deterministic value-noise field with bilinear interpolation and octaves.</summary>
    public sealed class NoiseField
    {
        private readonly int _seed;
        private readonly int _period;

        public NoiseField(int seed, int period = 256)
        {
            _seed = seed;
            _period = Math.Max(1, period);
        }

        private double Hash(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + _seed * 2147483647L);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return h / (double)uint.MaxValue;
            }
        }

        public double Sample(double x, double y)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            double fx = x - x0, fy = y - y0;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            double v00 = Hash(Mod(x0), Mod(y0));
            double v10 = Hash(Mod(x0 + 1), Mod(y0));
            double v01 = Hash(Mod(x0), Mod(y0 + 1));
            double v11 = Hash(Mod(x0 + 1), Mod(y0 + 1));
            double a = v00 + (v10 - v00) * fx;
            double b = v01 + (v11 - v01) * fx;
            return a + (b - a) * fy;
        }

        public double Fractal(double x, double y, int octaves, double persistence = 0.5, double lacunarity = 2.0)
        {
            double sum = 0, amp = 1, norm = 0, freq = 1;
            for (int i = 0; i < octaves; i++)
            {
                sum += Sample(x * freq, y * freq) * amp;
                norm += amp;
                amp *= persistence;
                freq *= lacunarity;
            }
            return norm > 0 ? sum / norm : 0;
        }

        public double Turbulence(double x, double y, int octaves)
        {
            double sum = 0, amp = 1, norm = 0, freq = 1;
            for (int i = 0; i < octaves; i++)
            {
                sum += Math.Abs(Sample(x * freq, y * freq) * 2 - 1) * amp;
                norm += amp;
                amp *= 0.5;
                freq *= 2;
            }
            return norm > 0 ? sum / norm : 0;
        }

        private int Mod(int v) => ((v % _period) + _period) % _period;
    }

    /// <summary>Separable Gaussian blur on premultiplied floats with clamped borders.</summary>
    public static void GaussianBlur(Surface src, Surface dst, double radius, CancellationToken ct = default)
        => GaussianBlur(src, dst, radius, 3.0, ct);

    /// <summary>Gaussian blur; <paramref name="extent"/> is the kernel half-width in standard deviations.</summary>
    public static void GaussianBlur(Surface src, Surface dst, double radius, double extent, CancellationToken ct = default)
    {
        if (radius <= 0.01) { dst.CopyFrom(src); return; }
        int w = src.Width, h = src.Height;
        double sigma = Math.Max(0.1, radius / 2.0);
        int kernelRadius = Math.Max(1, (int)Math.Ceiling(sigma * extent));
        var kernel = new double[kernelRadius * 2 + 1];
        double sum = 0;
        for (int i = -kernelRadius; i <= kernelRadius; i++)
        {
            double v = Math.Exp(-(i * i) / (2 * sigma * sigma));
            kernel[i + kernelRadius] = v;
            sum += v;
        }
        for (int i = 0; i < kernel.Length; i++) kernel[i] /= sum;
        var tmp = new double[w * h * 4];
        Parallel.For(0, h, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double b = 0, g = 0, r = 0, a = 0;
                for (int k = -kernelRadius; k <= kernelRadius; k++)
                {
                    int sx = Math.Clamp(x + k, 0, w - 1);
                    var c = src[sx, y];
                    double aa = c.A / 255.0, kw = kernel[k + kernelRadius];
                    b += c.B * aa * kw; g += c.G * aa * kw; r += c.R * aa * kw; a += aa * kw;
                }
                int idx = (y * w + x) * 4;
                tmp[idx] = b; tmp[idx + 1] = g; tmp[idx + 2] = r; tmp[idx + 3] = a;
            }
        });
        Parallel.For(0, h, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int idx = (y * w + x) * 4;
                double b = 0, g = 0, r = 0, a = 0;
                for (int k = -kernelRadius; k <= kernelRadius; k++)
                {
                    int sy = Math.Clamp(y + k, 0, h - 1);
                    int j = (sy * w + x) * 4;
                    double kw = kernel[k + kernelRadius];
                    b += tmp[j] * kw; g += tmp[j + 1] * kw; r += tmp[j + 2] * kw; a += tmp[j + 3] * kw;
                }
                if (a <= 1e-9) { dst[x, y] = ColorBgra.Transparent; continue; }
                dst[x, y] = ColorBgra.FromNormalized(Math.Clamp(r / a / 255.0, 0, 1), Math.Clamp(g / a / 255.0, 0, 1), Math.Clamp(b / a / 255.0, 0, 1),
                    (byte)Math.Clamp(Math.Round(a * 255), 0, 255));
            }
        });
    }

    /// <summary>Separable box blur with running sums (O(1) per pixel whatever the radius), premultiplied.</summary>
    public static void BoxBlur(Surface src, Surface dst, int radius, CancellationToken ct = default)
    {
        if (radius <= 0) { dst.CopyFrom(src); return; }
        int w = src.Width, h = src.Height;
        var tmp = new double[w * h * 4];
        double norm = 1.0 / (2 * radius + 1);
        Parallel.For(0, h, new ParallelOptions { CancellationToken = ct }, y =>
        {
            double b = 0, g = 0, r = 0, a = 0;
            for (int k = -radius; k <= radius; k++) Acc(src[Math.Clamp(k, 0, w - 1), y], 1, ref b, ref g, ref r, ref a);
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                tmp[o] = b * norm; tmp[o + 1] = g * norm; tmp[o + 2] = r * norm; tmp[o + 3] = a * norm;
                Acc(src[Math.Clamp(x - radius, 0, w - 1), y], -1, ref b, ref g, ref r, ref a);
                Acc(src[Math.Clamp(x + radius + 1, 0, w - 1), y], 1, ref b, ref g, ref r, ref a);
            }
        });
        Parallel.For(0, w, new ParallelOptions { CancellationToken = ct }, x =>
        {
            double b = 0, g = 0, r = 0, a = 0;
            for (int k = -radius; k <= radius; k++)
            {
                int o = (Math.Clamp(k, 0, h - 1) * w + x) * 4;
                b += tmp[o]; g += tmp[o + 1]; r += tmp[o + 2]; a += tmp[o + 3];
            }
            for (int y = 0; y < h; y++)
            {
                dst[x, y] = ColorFromPremul(b * norm, g * norm, r * norm, a * norm);
                int o1 = (Math.Clamp(y - radius, 0, h - 1) * w + x) * 4;
                int o2 = (Math.Clamp(y + radius + 1, 0, h - 1) * w + x) * 4;
                b += tmp[o2] - tmp[o1]; g += tmp[o2 + 1] - tmp[o1 + 1]; r += tmp[o2 + 2] - tmp[o1 + 2]; a += tmp[o2 + 3] - tmp[o1 + 3];
            }
        });
    }

    /// <summary>Gaussian approximation by three successive box blurs (sizes from the standard sigma formula).</summary>
    public static void GaussianBoxApprox(Surface src, Surface dst, double radius, CancellationToken ct = default)
    {
        double sigma = Math.Max(0.1, radius / 2.0);
        const int n = 3;
        double wIdeal = Math.Sqrt(12 * sigma * sigma / n + 1);
        int wl = (int)Math.Floor(wIdeal); if (wl % 2 == 0) wl--;
        int wu = wl + 2;
        int m = (int)Math.Round((12 * sigma * sigma - n * wl * wl - 4 * n * wl - 3 * n) / (-4.0 * wl - 4));
        using var a = new Surface(src.Width, src.Height);
        using var b = new Surface(src.Width, src.Height);
        BoxBlur(src, a, ((0 < m ? wl : wu) - 1) / 2, ct);
        BoxBlur(a, b, ((1 < m ? wl : wu) - 1) / 2, ct);
        BoxBlur(b, dst, ((2 < m ? wl : wu) - 1) / 2, ct);
    }

    private static void Acc(ColorBgra c, int sign, ref double b, ref double g, ref double r, ref double a)
    {
        double ca = c.A / 255.0 * sign;
        b += c.B * ca; g += c.G * ca; r += c.R * ca; a += ca;
    }

    /// <summary>
    /// Disc ("lens") blur: every pixel averages a circular neighbourhood. Rows are summed with prefix sums, so the
    /// cost is O(radius) per pixel. <paramref name="feather"/> radii slightly smaller than the disc are averaged in
    /// to soften the highlight edges.
    /// </summary>
    public static void DiscBlur(Surface src, Surface dst, double radius, int feather, CancellationToken ct = default)
    {
        if (radius < 0.5) { dst.CopyFrom(src); return; }
        int w = src.Width, h = src.Height;
        int R = (int)Math.Ceiling(radius);
        // Premultiplied row prefix sums, padded by clamping so the window may run past the edges.
        int pw = w + 2 * R + 1;
        var prefix = new double[h * pw * 4];
        Parallel.For(0, h, new ParallelOptions { CancellationToken = ct }, y =>
        {
            int row = y * pw * 4;
            double b = 0, g = 0, r = 0, a = 0;
            for (int i = 1; i < pw; i++)
            {
                Acc(src[Math.Clamp(i - 1 - R, 0, w - 1), y], 1, ref b, ref g, ref r, ref a);
                int o = row + i * 4;
                prefix[o] = b; prefix[o + 1] = g; prefix[o + 2] = r; prefix[o + 3] = a;
            }
        });
        int passes = Math.Clamp(feather, 1, 4);
        var halfWidths = new int[passes][];
        for (int p = 0; p < passes; p++)
        {
            double rr = Math.Max(0.5, radius - p * Math.Max(0.75, radius * 0.06));
            halfWidths[p] = new int[2 * R + 1];
            for (int dy = -R; dy <= R; dy++)
                halfWidths[p][dy + R] = Math.Abs(dy) > rr ? -1 : (int)Math.Floor(Math.Sqrt(rr * rr - dy * dy));
        }
        Parallel.For(0, h, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double b = 0, g = 0, r = 0, a = 0;
                for (int p = 0; p < passes; p++)
                {
                    double pb = 0, pg = 0, pr = 0, pa = 0, n = 0;
                    var hw = halfWidths[p];
                    for (int dy = -R; dy <= R; dy++)
                    {
                        int half = hw[dy + R];
                        if (half < 0) continue;
                        int sy = Math.Clamp(y + dy, 0, h - 1);
                        int row = sy * pw * 4;
                        int hi = row + (x + R + half + 1) * 4, lo = row + (x + R - half) * 4;
                        pb += prefix[hi] - prefix[lo]; pg += prefix[hi + 1] - prefix[lo + 1];
                        pr += prefix[hi + 2] - prefix[lo + 2]; pa += prefix[hi + 3] - prefix[lo + 3];
                        n += 2 * half + 1;
                    }
                    b += pb / n; g += pg / n; r += pr / n; a += pa / n;
                }
                dst[x, y] = ColorFromPremul(b / passes, g / passes, r / passes, a / passes);
            }
        });
    }

    /// <summary>
    /// Run <paramref name="blur"/> in a gamma-adjusted space: with gamma above 1 bright areas dominate the average
    /// (the "Gamma Boost" bloom of camera blurs); below 1 dark areas do. gamma = 1 is a plain blur.
    /// </summary>
    public static void WithGamma(Surface src, Surface dst, double gamma, Action<Surface, Surface> blur)
    {
        if (Math.Abs(gamma - 1) < 1e-3) { blur(src, dst); return; }
        var enc = new byte[256];
        for (int i = 0; i < 256; i++) enc[i] = ToByte(Math.Pow(i / 255.0, gamma) * 255);
        // Decoding through a 16-bit-ish table would be ideal; 8-bit is adequate at these gammas.
        var dec = new byte[256];
        for (int i = 0; i < 256; i++) dec[i] = ToByte(Math.Pow(i / 255.0, 1 / gamma) * 255);
        using var encoded = new Surface(src.Width, src.Height);
        var sp = src.Pixels; var ep = encoded.Pixels;
        Parallel.For(0, sp.Length / Math.Max(1, src.Width), y =>
        {
            for (int i = y * src.Width, end = i + src.Width; i < end; i++)
            {
                var c = sp[i];
                ep[i] = new ColorBgra(enc[c.B], enc[c.G], enc[c.R], c.A);
            }
        });
        blur(encoded, dst);
        var dp = dst.Pixels;
        Parallel.For(0, dp.Length / Math.Max(1, dst.Width), y =>
        {
            for (int i = y * dst.Width, end = i + dst.Width; i < end; i++)
            {
                var c = dp[i];
                dp[i] = new ColorBgra(dec[c.B], dec[c.G], dec[c.R], c.A);
            }
        });
    }

    /// <summary>Un-premultiply 0..255 channel sums and a 0..1 alpha sum.</summary>
    public static ColorBgra ColorFromPremul(double b, double g, double r, double a)
    {
        if (a <= 1e-9) return ColorBgra.Transparent;
        return ColorBgra.FromNormalized(Math.Clamp(r / a / 255.0, 0, 1), Math.Clamp(g / a / 255.0, 0, 1),
            Math.Clamp(b / a / 255.0, 0, 1), (byte)Math.Clamp(Math.Round(a * 255), 0, 255));
    }

    /// <summary>
    /// Percentile filter over a circular neighbourhood, ranked by luminance. A sliding 256-bin histogram per row
    /// makes it O(radius) per pixel (the previous sort-per-pixel was O(radius² log radius) and took minutes on
    /// photos). The output is the average colour of the neighbourhood pixels in the selected luminance bin.
    /// <paramref name="rowStep"/> > 1 samples every n-th neighbourhood row for speed.
    /// </summary>
    public static void Median(Surface src, Surface dst, int radius, int percentile = 50, CancellationToken ct = default, int rowStep = 1)
    {
        int w = src.Width, h = src.Height;
        if (radius <= 0) { dst.CopyFrom(src); return; }
        rowStep = Math.Max(1, rowStep);
        var half = new int[2 * radius + 1];
        for (int dy = -radius; dy <= radius; dy++) half[dy + radius] = (int)Math.Floor(Math.Sqrt(radius * (double)radius - dy * dy));
        var lum = new byte[w * h];
        var px = src.Pixels;
        for (int i = 0; i < lum.Length; i++) { var c = px[i]; lum[i] = (byte)((c.R * 54 + c.G * 183 + c.B * 19) >> 8); }
        double pct = Math.Clamp(percentile, 0, 100) / 100.0;
        Parallel.For(0, h, new ParallelOptions { CancellationToken = ct }, y =>
        {
            var count = new int[256];
            var sb = new double[256]; var sg = new double[256]; var sr = new double[256]; var sa = new double[256];
            int total = 0;
            void Add(int x, int yy, int sign)
            {
                int i = yy * w + x;
                int bin = lum[i];
                var c = px[i];
                double a = c.A / 255.0;
                count[bin] += sign; total += sign;
                sb[bin] += sign * c.B * a; sg[bin] += sign * c.G * a; sr[bin] += sign * c.R * a; sa[bin] += sign * a;
            }
            for (int dy = -radius; dy <= radius; dy += rowStep)
            {
                int yy = Math.Clamp(y + dy, 0, h - 1);
                int hw = half[dy + radius];
                for (int dx = -hw; dx <= hw; dx++) Add(Math.Clamp(dx, 0, w - 1), yy, 1);
            }
            for (int x = 0; x < w; x++)
            {
                int target = Math.Clamp((int)(total * pct), 0, Math.Max(0, total - 1));
                int acc = 0, bin = 0;
                for (; bin < 255; bin++)
                {
                    acc += count[bin];
                    if (acc > target) break;
                }
                int n = Math.Max(1, count[bin]);
                dst[x, y] = ColorFromPremul(sb[bin] / n, sg[bin] / n, sr[bin] / n, sa[bin] / n);
                if (x + 1 < w)
                {
                    for (int dy = -radius; dy <= radius; dy += rowStep)
                    {
                        int yy = Math.Clamp(y + dy, 0, h - 1);
                        int hw = half[dy + radius];
                        Add(Math.Clamp(x - hw, 0, w - 1), yy, -1);
                        Add(Math.Clamp(x + 1 + hw, 0, w - 1), yy, 1);
                    }
                }
            }
        });
    }

    /// <summary>
    /// Edge-preserving smoothing: neighbours are averaged with a Gaussian spatial weight, but only while their
    /// colour is within <paramref name="threshold"/> (0..1 of full scale, per channel on average) of the centre.
    /// Large radii sample a sparse grid so the cost stays bounded.
    /// </summary>
    public static void Bilateral(Surface src, Surface dst, int radius, double threshold, CancellationToken ct = default)
    {
        int w = src.Width, h = src.Height;
        if (radius <= 0 || threshold <= 0) { dst.CopyFrom(src); return; }
        int step = Math.Max(1, (int)Math.Ceiling(radius / 6.0));
        double sigma2 = 2 * Math.Pow(Math.Max(1, radius / 2.0), 2);
        double range = threshold * 255;           // per-channel average difference allowed
        double range2 = 2 * range * range;
        // Both weights only depend on small whole numbers, so they come from tables: one entry per neighbour, and one
        // per sum of the three channel differences.
        var offsets = new List<(int X, int Y)>();
        for (int dy = -radius; dy <= radius; dy += step)
            for (int dx = -radius; dx <= radius; dx += step)
                if (dx * dx + dy * dy <= radius * radius) offsets.Add((dx, dy));
        var near = offsets.Select(o => (float)Math.Exp(-(o.X * o.X + o.Y * o.Y) / sigma2)).ToArray();
        var jumps = offsets.Select(o => o.Y * w + o.X).ToArray();
        var alike = new float[766];
        for (int i = 0; i < alike.Length; i++)
        {
            double diff = i / 3.0;
            alike[i] = diff > range * 2.5 ? 0 : (float)Math.Exp(-diff * diff / range2);
        }
        Parallel.For(0, h, new ParallelOptions { CancellationToken = ct }, y =>
        {
            const uint Opaque = 0xFF000000; // the alpha byte: all ones here, so that it neither counts as a difference nor in the color
            var pixels = MemoryMarshal.Cast<ColorBgra, uint>(src.Pixels.AsSpan());
            bool inside = y >= radius && y < h - radius;
            for (int x = 0; x < w; x++)
            {
                int at = y * w + x;
                uint center = pixels[at] | Opaque;
                var sum = Vector128<float>.Zero; // the colors times their alpha, and the alpha times 255
                float total = 0;
                bool free = inside && x >= radius && x < w - radius;
                for (int i = 0; i < near.Length; i++)
                {
                    uint c = pixels[free ? at + jumps[i] : Math.Clamp(y + offsets[i].Y, 0, h - 1) * w + Math.Clamp(x + offsets[i].X, 0, w - 1)];
                    float weight = near[i] * alike[Difference(c | Opaque, center)];
                    total += weight;
                    var channels = Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalarUnsafe(c | Opaque).AsByte()));
                    sum += Vector128.ConvertToSingle(channels.AsInt32()) * (weight * (c >> 24));
                }
                double scale = total * 255.0;
                dst.Pixels[at] = total > 0 ? ColorFromPremul(sum[0] / scale, sum[1] / scale, sum[2] / scale, sum[3] / scale / 255) : src.Pixels[at];
            }
        });

        // The sum over all four bytes of how far they are apart.
        static int Difference(uint a, uint b) => Sse2.IsSupported
            ? Sse2.ConvertToInt32(Sse2.SumAbsoluteDifferences(Vector128.CreateScalarUnsafe(a).AsByte(), Vector128.CreateScalarUnsafe(b).AsByte()).AsInt32()) & 0xFFFF
            : Math.Abs((int)(byte)a - (byte)b) + Math.Abs((int)(byte)(a >> 8) - (byte)(b >> 8)) + Math.Abs((int)(byte)(a >> 16) - (byte)(b >> 16));
    }

    public static void Convolve3x3(Surface src, Surface dst, double[] kernel, double bias = 0, bool alphaAware = true)
    {
        int w = src.Width, h = src.Height;
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double b = 0, g = 0, r = 0, a = 0;
                for (int ky = -1; ky <= 1; ky++)
                {
                    for (int kx = -1; kx <= 1; kx++)
                    {
                        var c = src.GetPixel(Math.Clamp(x + kx, 0, w - 1), Math.Clamp(y + ky, 0, h - 1));
                        double aa = alphaAware ? c.A / 255.0 : 1.0;
                        double k = kernel[(ky + 1) * 3 + (kx + 1)];
                        b += c.B * aa * k; g += c.G * aa * k; r += c.R * aa * k; a += c.A * k;
                    }
                }
                if (alphaAware)
                {
                    a /= 255.0;
                    if (a <= 1e-9) { dst[x, y] = ColorBgra.Transparent; continue; }
                    dst[x, y] = ColorBgra.FromNormalized(
                        Math.Clamp(r / 255.0 / a + bias, 0, 1),
                        Math.Clamp(g / 255.0 / a + bias, 0, 1),
                        Math.Clamp(b / 255.0 / a + bias, 0, 1),
                        (byte)Math.Clamp(Math.Round(a * 255), 0, 255));
                }
                else
                {
                    dst[x, y] = new ColorBgra(
                        ByteMath.Clamp(b / 255.0 + bias),
                        ByteMath.Clamp(g / 255.0 + bias),
                        ByteMath.Clamp(r / 255.0 + bias),
                        ByteMath.Clamp(a / 255.0 + bias));
                }
            }
        });
    }

    public static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    public static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
}
