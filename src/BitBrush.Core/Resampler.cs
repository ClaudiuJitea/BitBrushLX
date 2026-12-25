namespace BitBrush.Core;

/// <summary>
/// High-quality resampling on premultiplied doubles. Resampling choices follow the specified
/// ResamplingAlgorithm enum; the kernels are the classic published filters (design decision for
/// the exact coefficient tables, documented in docs/design/decisions.md).
/// </summary>
public static class Resampler
{
    public static Surface Resample(Surface source, int width, int height, ResamplingAlgorithm algorithm, bool gammaCorrect = false)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (source.Width == width && source.Height == height) return source.Clone();
        return algorithm switch
        {
            ResamplingAlgorithm.NearestNeighbor => Nearest(source, width, height),
            ResamplingAlgorithm.SuperSampling or ResamplingAlgorithm.AdaptiveBestQuality => Adaptive(source, width, height, gammaCorrect),
            ResamplingAlgorithm.Lanczos3 => Separable(source, width, height, Lanczos3, 3, gammaCorrect),
            ResamplingAlgorithm.CubicSmooth => Separable(source, width, height, Bspline, 2, gammaCorrect),
            ResamplingAlgorithm.Cubic or ResamplingAlgorithm.Bicubic or ResamplingAlgorithm.AdaptiveHighQuality => Separable(source, width, height, CatmullRom, 2, gammaCorrect),
            ResamplingAlgorithm.Fant => Separable(source, width, height, Mitchell, 2, gammaCorrect),
            _ => Separable(source, width, height, Triangle, 1, gammaCorrect),
        };
    }

    private static Surface Nearest(Surface source, int width, int height)
    {
        var result = new Surface(width, height);
        for (int y = 0; y < height; y++)
        {
            int sy = Math.Clamp((int)((y + 0.5) * source.Height / height), 0, source.Height - 1);
            for (int x = 0; x < width; x++)
            {
                int sx = Math.Clamp((int)((x + 0.5) * source.Width / width), 0, source.Width - 1);
                result[x, y] = source[sx, sy];
            }
        }
        return result;
    }

    /// <summary>
    /// The best filter for the direction: shrinking averages exactly the area each new pixel covers, enlarging
    /// interpolates (bicubic). Averaging while enlarging would only repeat pixels and look like Nearest Neighbor.
    /// </summary>
    private static Surface Adaptive(Surface source, int width, int height, bool gammaCorrect)
        => Separable(source, width, height, AdaptiveTaps(source.Width, width), AdaptiveTaps(source.Height, height), gammaCorrect);

    private static Taps[] AdaptiveTaps(int from, int to) => to < from ? AreaTaps(from, to) : BuildTaps(from, to, CatmullRom, 2);

    private static Taps[] AreaTaps(int from, int to)
    {
        var taps = new Taps[to];
        double scale = from / (double)to;
        for (int i = 0; i < to; i++)
        {
            double start = i * scale, end = Math.Min(from, (i + 1) * scale);
            int first = (int)start, last = Math.Min(from - 1, (int)Math.Ceiling(end) - 1);
            var index = new int[last - first + 1];
            var weight = new double[index.Length];
            for (int k = 0; k < index.Length; k++)
            {
                index[k] = first + k;
                weight[k] = (Math.Min(end, first + k + 1) - Math.Max(start, first + k)) / (end - start);
            }
            taps[i] = new Taps(index, weight);
        }
        return taps;
    }

    private delegate double Kernel(double x);

    private static double Triangle(double x) => Math.Abs(x) < 1 ? 1 - Math.Abs(x) : 0;
    private static double CatmullRom(double x)
    {
        x = Math.Abs(x);
        if (x < 1) return 1.5 * x * x * x - 2.5 * x * x + 1;
        if (x < 2) return -0.5 * x * x * x + 2.5 * x * x - 4 * x + 2;
        return 0;
    }
    private static double Bspline(double x)
    {
        x = Math.Abs(x);
        if (x < 1) return (4 - 6 * x * x + 3 * x * x * x) / 6;
        if (x < 2) return (2 - x) * (2 - x) * (2 - x) / 6;
        return 0;
    }
    private static double Mitchell(double x)
    {
        x = Math.Abs(x);
        const double B = 1.0 / 3.0, C = 1.0 / 3.0;
        if (x < 1) return ((12 - 9 * B - 6 * C) * x * x * x + (-18 + 12 * B + 6 * C) * x * x + (6 - 2 * B)) / 6;
        if (x < 2) return ((-B - 6 * C) * x * x * x + (6 * B + 30 * C) * x * x + (-12 * B - 48 * C) * x + (8 * B + 24 * C)) / 6;
        return 0;
    }
    private static double Lanczos3(double x)
    {
        x = Math.Abs(x);
        if (x < 1e-9) return 1;
        if (x >= 3) return 0;
        return Math.Sin(Math.PI * x) / (Math.PI * x) * Math.Sin(Math.PI * x / 3) / (Math.PI * x / 3);
    }

    /// <summary>Contributing source indices and normalised weights for one output sample.</summary>
    private readonly record struct Taps(int[] Index, double[] Weight);

    private static Taps[] BuildTaps(int srcSize, int dstSize, Kernel kernel, double support)
    {
        double scale = srcSize / (double)dstSize;
        // When shrinking, stretch the kernel over the source footprint of one output pixel; otherwise most
        // source pixels are skipped and the result aliases (the filter would act like nearest-neighbour).
        double filterScale = Math.Max(1.0, scale);
        double radius = support * filterScale;
        var taps = new Taps[dstSize];
        for (int i = 0; i < dstSize; i++)
        {
            double center = (i + 0.5) * scale - 0.5;
            int lo = (int)Math.Floor(center - radius);
            int hi = (int)Math.Ceiling(center + radius);
            var idx = new List<int>(hi - lo + 1);
            var wts = new List<double>(hi - lo + 1);
            double sum = 0;
            for (int s = lo; s <= hi; s++)
            {
                double w = kernel((s - center) / filterScale);
                if (w == 0) continue;
                idx.Add(Math.Clamp(s, 0, srcSize - 1));
                wts.Add(w);
                sum += w;
            }
            if (Math.Abs(sum) < 1e-12)
            {
                idx.Clear(); wts.Clear();
                idx.Add(Math.Clamp((int)Math.Round(center), 0, srcSize - 1));
                wts.Add(1);
                sum = 1;
            }
            var weights = wts.ToArray();
            for (int k = 0; k < weights.Length; k++) weights[k] /= sum;
            taps[i] = new Taps(idx.ToArray(), weights);
        }
        return taps;
    }

    /// <summary>
    /// Two-pass separable filter on premultiplied, normalised (0..1) channels. Colour channels are linearised
    /// first when <paramref name="gammaCorrect"/> is set.
    /// </summary>
    private static Surface Separable(Surface source, int width, int height, Kernel kernel, double support, bool gammaCorrect)
        => Separable(source, width, height, BuildTaps(source.Width, width, kernel, support), BuildTaps(source.Height, height, kernel, support), gammaCorrect);

    private static Surface Separable(Surface source, int width, int height, Taps[] xTaps, Taps[] yTaps, bool gammaCorrect)
    {
        int sw = source.Width, sh = source.Height;
        var toLinear = new double[256];
        for (int i = 0; i < 256; i++) toLinear[i] = gammaCorrect ? Math.Pow(i / 255.0, 2.2) : i / 255.0;

        // Horizontal pass: source rows -> width columns, premultiplied B,G,R,A.
        var horizontal = new float[width * sh * 4]; // float: half the memory, still far finer than 8 bits
        var src = source.Pixels;
        Parallel.For(0, sh, y =>
        {
            int row = y * sw;
            for (int x = 0; x < width; x++)
            {
                var t = xTaps[x];
                double b = 0, g = 0, r = 0, a = 0;
                for (int k = 0; k < t.Index.Length; k++)
                {
                    var c = src[row + t.Index[k]];
                    double w = t.Weight[k];
                    double ca = c.A / 255.0 * w;
                    b += toLinear[c.B] * ca;
                    g += toLinear[c.G] * ca;
                    r += toLinear[c.R] * ca;
                    a += ca;
                }
                int o = (y * width + x) * 4;
                horizontal[o] = (float)b; horizontal[o + 1] = (float)g; horizontal[o + 2] = (float)r; horizontal[o + 3] = (float)a;
            }
        });

        var result = new Surface(width, height);
        double invGamma = 1 / 2.2;
        Parallel.For(0, height, y =>
        {
            var t = yTaps[y];
            for (int x = 0; x < width; x++)
            {
                double b = 0, g = 0, r = 0, a = 0;
                for (int k = 0; k < t.Index.Length; k++)
                {
                    int o = (t.Index[k] * width + x) * 4;
                    double w = t.Weight[k];
                    b += horizontal[o] * w;
                    g += horizontal[o + 1] * w;
                    r += horizontal[o + 2] * w;
                    a += horizontal[o + 3] * w;
                }
                if (a <= 1e-9) { result[x, y] = ColorBgra.Transparent; continue; }
                double aa = Math.Min(1, a);
                // Un-premultiply; ringing kernels (Lanczos, Catmull-Rom) can overshoot, so clamp.
                double bb = Math.Clamp(b / a, 0, 1), gg = Math.Clamp(g / a, 0, 1), rr = Math.Clamp(r / a, 0, 1);
                if (gammaCorrect) { bb = Math.Pow(bb, invGamma); gg = Math.Pow(gg, invGamma); rr = Math.Pow(rr, invGamma); }
                result[x, y] = ColorBgra.FromNormalized(rr, gg, bb, (byte)Math.Round(aa * 255));
            }
        });
        return result;
    }
}

/// <summary>Whole-image geometry operations.</summary>
public static class ImageOps
{
    /// <summary>
    /// The part of a picture that is not border: what is not transparent or, when nothing at the edge is, what differs
    /// from the colour of the corners. Empty when that leaves nothing.
    /// </summary>
    public static RectI ContentBounds(Surface source, int tolerance = 8)
    {
        var corner = source[0, 0];
        bool Differs(ColorBgra c) => Math.Abs(c.A - corner.A) > tolerance || Math.Abs(c.R - corner.R) > tolerance || Math.Abs(c.G - corner.G) > tolerance || Math.Abs(c.B - corner.B) > tolerance;
        var opaque = Bounds(c => c.A != 0);
        return opaque != source.Bounds || corner.A == 0 ? opaque : Bounds(Differs);

        RectI Bounds(Func<ColorBgra, bool> counts)
        {
            int left = source.Width, top = source.Height, right = -1, bottom = -1;
            for (int y = 0; y < source.Height; y++)
            {
                int first = 0, last = source.Width - 1;
                while (first <= last && !counts(source[first, y])) first++;
                if (first > last) continue;
                while (!counts(source[last, y])) last--;
                left = Math.Min(left, first);
                right = Math.Max(right, last);
                top = Math.Min(top, y);
                bottom = y;
            }
            return right < 0 ? RectI.Empty : RectI.FromLtrb(left, top, right + 1, bottom + 1);
        }
    }

    public static Surface FlipHorizontal(Surface source)
    {
        var result = new Surface(source.Width, source.Height);
        for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
                result[x, y] = source[source.Width - 1 - x, y];
        return result;
    }

    public static Surface FlipVertical(Surface source)
    {
        var result = new Surface(source.Width, source.Height);
        for (int y = 0; y < source.Height; y++)
            Array.Copy(source.Pixels, y * source.Width, result.Pixels, (source.Height - 1 - y) * source.Width, source.Width);
        return result;
    }

    public static Surface Rotate90(Surface source, bool clockwise)
    {
        var result = new Surface(source.Height, source.Width);
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                if (clockwise) result[source.Height - 1 - y, x] = source[x, y];
                else result[y, source.Width - 1 - x] = source[x, y];
            }
        }
        return result;
    }

    public static Surface Rotate180(Surface source) => FlipVertical(FlipHorizontal(source));

    public static Surface Crop(Surface source, RectI rect)
    {
        rect = rect.Intersect(source.Bounds);
        return source.Clone(rect);
    }

    /// <summary>Rotate arbitrary angle with bilinear sampling around the image center.</summary>
    public static Surface Rotate(Surface source, double degrees, ColorBgra fill)
    {
        double rad = degrees * Math.PI / 180.0;
        double cs = Math.Cos(rad), sn = Math.Sin(rad);
        int w = source.Width, h = source.Height;
        var result = new Surface(w, h, fill);
        double cx = w / 2.0, cy = h / 2.0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
                double sx = cs * dx + sn * dy + cx - 0.5;
                double sy = -sn * dx + cs * dy + cy - 0.5;
                result[x, y] = SampleBilinear(source, sx, sy, fill);
            }
        }
        return result;
    }

    public static ColorBgra SampleBilinear(Surface source, double x, double y, ColorBgra outside)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        double fx = x - x0, fy = y - y0;
        var c00 = source.GetPixel(x0, y0);
        var c10 = source.GetPixel(x0 + 1, y0);
        var c01 = source.GetPixel(x0, y0 + 1);
        var c11 = source.GetPixel(x0 + 1, y0 + 1);
        if (x0 < 0 || y0 < 0 || x0 >= source.Width - 1 || y0 >= source.Height - 1) return outside;
        static ColorBgra Lerp(ColorBgra a, ColorBgra b, double t) => ColorBgra.Lerp(a, b, t);
        return Lerp(Lerp(c00, c10, fx), Lerp(c01, c11, fx), fy);
    }
}
