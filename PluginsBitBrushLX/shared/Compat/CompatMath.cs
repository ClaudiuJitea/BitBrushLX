// Classic-maths compatibility routines shared by the PluginsBitBrushLX effects.
//
// The original plugins call into the classic own classes: ColorBgra helpers, Surface.GetBilinearSample, the
// UserBlendOps and the classic CPU effects (Gaussian Blur, Motion Blur, Zoom Blur, Add Noise,
// Brightness / Contrast). BitBrushLX's built-ins of the same names are not bit-for-bit the same maths, so
// each port links this file and calls these transcriptions instead. Integer arithmetic, rounding and
// truncation follow the classic 3.x/4.x maths, which is what the originals were built against.
//
// This file is compiled into every plugin that needs it (a linked <Compile> item), so it is internal.

using BitBrush.Core;

namespace PluginsBitBrushLX.Shared;

internal static class Compat
{
    // ------------------------------------------------------------------ scalar helpers

    /// <summary>Utility.ClampToByte(int).</summary>
    public static byte ClampToByte(int x) => x > 255 ? (byte)255 : x < 0 ? (byte)0 : (byte)x;

    /// <summary>Utility.ClampToByte(double): clamp, then truncate.</summary>
    public static byte ClampToByte(double x) => x > 255 ? (byte)255 : x < 0 ? (byte)0 : (byte)x;

    /// <summary>ColorBgra.GetIntensityByte.</summary>
    public static byte GetIntensityByte(ColorBgra c) => (byte)((7471 * c.B + 38470 * c.G + 19595 * c.R) >> 16);

    /// <summary>ColorBgra.Lerp: per channel from + (to - from) * frac, clamped and truncated.</summary>
    public static ColorBgra Lerp(ColorBgra from, ColorBgra to, float frac) => new(
        ClampToByte(from.B + frac * (to.B - from.B)),
        ClampToByte(from.G + frac * (to.G - from.G)),
        ClampToByte(from.R + frac * (to.R - from.R)),
        ClampToByte(from.A + frac * (to.A - from.A)));

    /// <summary>ColorBgra.Lerp with a double fraction.</summary>
    public static ColorBgra Lerp(ColorBgra from, ColorBgra to, double frac) => new(
        ClampToByte(from.B + frac * (to.B - from.B)),
        ClampToByte(from.G + frac * (to.G - from.G)),
        ClampToByte(from.R + frac * (to.R - from.R)),
        ClampToByte(from.A + frac * (to.A - from.A)));

    /// <summary>ColorBgra.Blend(colors, count): alpha-weighted average, truncating.</summary>
    public static ColorBgra Blend(ReadOnlySpan<ColorBgra> colors)
    {
        int count = colors.Length;
        if (count == 0) return ColorBgra.Transparent;
        ulong aSum = 0;
        for (int i = 0; i < count; i++) aSum += colors[i].A;
        byte a = (byte)(aSum / (ulong)count);
        byte b = 0, g = 0, r = 0;
        if (aSum != 0)
        {
            ulong bSum = 0, gSum = 0, rSum = 0;
            for (int i = 0; i < count; i++)
            {
                var c = colors[i];
                bSum += (ulong)(c.A * c.B);
                gSum += (ulong)(c.A * c.G);
                rSum += (ulong)(c.A * c.R);
            }
            b = (byte)(bSum / aSum);
            g = (byte)(gSum / aSum);
            r = (byte)(rSum / aSum);
        }
        return new ColorBgra(b, g, r, a);
    }

    /// <summary>ColorBgra.BlendColorsWFP: weighted, alpha-weighted average with double weights, truncating.</summary>
    public static ColorBgra BlendColorsWFP(ReadOnlySpan<ColorBgra> colors, ReadOnlySpan<double> weights)
    {
        double a = 0, b = 0, g = 0, r = 0;
        for (int i = 0; i < colors.Length; i++)
        {
            double wa = colors[i].A * weights[i];
            a += wa;
            b += colors[i].B * wa;
            g += colors[i].G * wa;
            r += colors[i].R * wa;
        }
        if (a == 0) return ColorBgra.Transparent;
        b /= a;
        g /= a;
        r /= a;
        return new ColorBgra(ClampToByte(b), ClampToByte(g), ClampToByte(r), ClampToByte(a));
    }

    /// <summary>ColorBgra.BlendColors4W16IP: four colours with 16-bit weights that sum to 65536.</summary>
    public static ColorBgra BlendColors4W16IP(ColorBgra c1, uint w1, ColorBgra c2, uint w2, ColorBgra c3, uint w3, ColorBgra c4, uint w4)
    {
        const uint ww = 32768;
        uint af = c1.A * w1 + c2.A * w2 + c3.A * w3 + c4.A * w4;
        uint a = (af + ww) >> 16;
        uint b, g, r;
        if (a == 0)
        {
            b = g = r = 0;
        }
        else
        {
            b = (uint)(((long)c1.A * c1.B * w1 + (long)c2.A * c2.B * w2 + (long)c3.A * c3.B * w3 + (long)c4.A * c4.B * w4) / af);
            g = (uint)(((long)c1.A * c1.G * w1 + (long)c2.A * c2.G * w2 + (long)c3.A * c3.G * w3 + (long)c4.A * c4.G * w4) / af);
            r = (uint)(((long)c1.A * c1.R * w1 + (long)c2.A * c2.R * w2 + (long)c3.A * c3.R * w3 + (long)c4.A * c4.R * w4) / af);
        }
        return new ColorBgra((byte)b, (byte)g, (byte)r, (byte)a);
    }

    /// <summary>
    /// Surface.GetBilinearSample: transparent outside [0, width) × [0, height); the right/bottom neighbour is
    /// clamped on the last column/row; 8-bit fractions; alpha-weighted mix.
    /// </summary>
    public static ColorBgra GetBilinearSample(Surface s, float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y)) return ColorBgra.Transparent;
        int width = s.Width, height = s.Height;
        if (!(x >= 0 && y >= 0 && x < width && y < height)) return ColorBgra.Transparent;
        int iu = (int)MathF.Floor(x);
        uint sxfrac = (uint)(256 * (x - iu));
        uint sxfracinv = 256 - sxfrac;
        int iv = (int)MathF.Floor(y);
        uint syfrac = (uint)(256 * (y - iv));
        uint syfracinv = 256 - syfrac;
        uint wul = sxfracinv * syfracinv;
        uint wur = sxfrac * syfracinv;
        uint wll = sxfracinv * syfrac;
        uint wlr = sxfrac * syfrac;
        int sright = iu == width - 1 ? iu : iu + 1;
        int sbottom = iv == height - 1 ? iv : iv + 1;
        var px = s.Pixels;
        return BlendColors4W16IP(
            px[iv * width + iu], wul,
            px[iv * width + sright], wur,
            px[sbottom * width + iu], wll,
            px[sbottom * width + sright], wlr);
    }

    // ------------------------------------------------------------------ UserBlendOps

    /// <summary>The classic layer blend modes, in UserBlendOps order.</summary>
    public enum BlendMode
    {
        Normal,
        Multiply,
        Additive,
        ColorBurn,
        ColorDodge,
        Reflect,
        Glow,
        Overlay,
        Difference,
        Negation,
        Lighten,
        Darken,
        Screen,
        Xor,
    }

    public static readonly string[] BlendModeNames =
    {
        "Normal", "Multiply", "Additive", "Color Burn", "Color Dodge", "Reflect", "Glow", "Overlay",
        "Difference", "Negation", "Lighten", "Darken", "Screen", "Xor",
    };

    private static int Mul255(int a, int b)
    {
        int x = a * b + 0x80;
        return ((x >> 8) + x) >> 8;
    }

    private static int Channel(BlendMode mode, int a, int b) => mode switch
    {
        BlendMode.Multiply => Mul255(a, b),
        BlendMode.Additive => Math.Min(255, a + b),
        BlendMode.ColorBurn => b == 0 ? 0 : Math.Max(0, 255 - (255 - a) * 255 / b),
        BlendMode.ColorDodge => b == 255 ? 255 : Math.Min(255, a * 255 / (255 - b)),
        BlendMode.Reflect => b == 255 ? 255 : Math.Min(255, a * a / (255 - b)),
        BlendMode.Glow => a == 255 ? 255 : Math.Min(255, b * b / (255 - a)),
        BlendMode.Overlay => a < 128 ? Mul255(2 * a, b) : 255 - Mul255(2 * (255 - a), 255 - b),
        BlendMode.Difference => Math.Abs(b - a),
        BlendMode.Negation => 255 - Math.Abs(255 - a - b),
        BlendMode.Lighten => Math.Max(a, b),
        BlendMode.Darken => Math.Min(a, b),
        BlendMode.Screen => b + a - Mul255(b, a),
        BlendMode.Xor => a ^ b,
        _ => b,
    };

    /// <summary>
    /// UserBlendOps.*BlendOp.Apply(lhs, rhs): <paramref name="lhs"/> is the bottom layer, <paramref name="rhs"/>
    /// the top one. Straight-alpha compositing with the classic integer weights.
    /// </summary>
    public static ColorBgra BlendOp(BlendMode mode, ColorBgra lhs, ColorBgra rhs)
    {
        int lhsA = lhs.A;
        int rhsA = rhs.A;
        int y = lhsA * (255 - rhsA) + 0x80;
        y = ((y >> 8) + y) >> 8;
        int totalA = y + rhsA;
        if (totalA == 0) return ColorBgra.Transparent;
        int fB = Channel(mode, lhs.B, rhs.B);
        int fG = Channel(mode, lhs.G, rhs.G);
        int fR = Channel(mode, lhs.R, rhs.R);
        int x = lhsA * rhsA + 0x80;
        x = ((x >> 8) + x) >> 8;
        int z = rhsA - x;
        int b = (lhs.B * y + rhs.B * z + fB * x) / totalA;
        int g = (lhs.G * y + rhs.G * z + fG * x) / totalA;
        int r = (lhs.R * y + rhs.R * z + fR * x) / totalA;
        return new ColorBgra((byte)b, (byte)g, (byte)r, (byte)totalA);
    }

    // ------------------------------------------------------------------ classic effects

    /// <summary>GaussianBlurEffect: triangular kernel 16·(i+1), alpha-weighted with wp·(A + (A >> 7)).</summary>
    public static void GaussianBlur(Surface src, Surface dst, RectI rect, int radius, CancellationToken token = default)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        if (radius <= 0)
        {
            CopyRect(src, dst, rect);
            return;
        }
        int r = radius;
        int wlen = 1 + r * 2;
        var w = new int[wlen];
        for (int i = 0; i <= r; i++)
        {
            w[i] = 16 * (i + 1);
            w[wlen - i - 1] = w[i];
        }
        int width = src.Width, height = src.Height;
        var px = src.Pixels;
        var dpx = dst.Pixels;
        Parallel.For(rect.Y, rect.Bottom, new ParallelOptions { CancellationToken = token }, y =>
        {
            // Column sums for every source column the row's kernel can reach.
            int colStart = rect.X - r;
            int cols = rect.Width + wlen - 1;
            var waSums = new long[cols];
            var wcSums = new long[cols];
            var aSums = new long[cols];
            var bSums = new long[cols];
            var gSums = new long[cols];
            var rSums = new long[cols];
            for (int ci = 0; ci < cols; ci++)
            {
                int srcX = colStart + ci;
                if (srcX < 0 || srcX >= width) continue;
                for (int wy = 0; wy < wlen; wy++)
                {
                    int srcY = y + wy - r;
                    if (srcY < 0 || srcY >= height) continue;
                    var c = px[srcY * width + srcX];
                    long wp = w[wy];
                    waSums[ci] += wp;
                    wp *= c.A + (c.A >> 7);
                    wcSums[ci] += wp;
                    wp >>= 8;
                    aSums[ci] += wp * c.A;
                    bSums[ci] += wp * c.B;
                    gSums[ci] += wp * c.G;
                    rSums[ci] += wp * c.R;
                }
            }
            for (int x = rect.X; x < rect.Right; x++)
            {
                long waSum = 0, wcSum = 0, aSum = 0, bSum = 0, gSum = 0, rSum = 0;
                int baseCol = x - rect.X;
                for (int wx = 0; wx < wlen; wx++)
                {
                    int srcX = x + wx - r;
                    if (srcX < 0 || srcX >= width) continue;
                    int ci = baseCol + wx;
                    long wwx = w[wx];
                    waSum += wwx * waSums[ci];
                    wcSum += wwx * wcSums[ci];
                    aSum += wwx * aSums[ci];
                    bSum += wwx * bSums[ci];
                    gSum += wwx * gSums[ci];
                    rSum += wwx * rSums[ci];
                }
                wcSum >>= 8;
                if (waSum == 0 || wcSum == 0)
                {
                    dpx[y * width + x] = ColorBgra.Transparent;
                }
                else
                {
                    dpx[y * width + x] = new ColorBgra((byte)(bSum / wcSum), (byte)(gSum / wcSum), (byte)(rSum / wcSum), (byte)(aSum / waSum));
                }
            }
        });
    }

    /// <summary>
    /// MotionBlurEffect: θ = (angle + 180)·2π/360, ((1 + distance)·3)/2 evenly spaced bilinear samples along
    /// the vector (centred on the pixel when <paramref name="centered"/>), averaged with ColorBgra.Blend.
    /// When <paramref name="src"/> and <paramref name="dst"/> are the same surface the blur runs in place in
    /// row order, the way the classic single-threaded render over a shared surface does.
    /// </summary>
    public static void MotionBlur(Surface src, Surface dst, RectI rect, double angle, int distance, bool centered, CancellationToken token = default)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        double theta = (angle + 180) * 2 * Math.PI / 360.0;
        double alpha = distance;
        float endX = (float)alpha * (float)Math.Cos(theta);
        float endY = (float)(-alpha * Math.Sin(theta));
        float startX = 0, startY = 0;
        if (centered)
        {
            startX = -endX / 2.0f;
            startY = -endY / 2.0f;
            endX /= 2.0f;
            endY /= 2.0f;
        }
        int n = (1 + distance) * 3 / 2;
        var pointsX = new float[n];
        var pointsY = new float[n];
        if (n > 1)
        {
            for (int i = 0; i < n; i++)
            {
                float frac = i / (float)(n - 1);
                pointsX[i] = startX + (endX - startX) * frac;
                pointsY[i] = startY + (endY - startY) * frac;
            }
        }
        int width = src.Width, height = src.Height;

        void Row(int y, ColorBgra[] samples)
        {
            for (int x = rect.X; x < rect.Right; x++)
            {
                int count = 0;
                for (int j = 0; j < n; j++)
                {
                    float sx = pointsX[j] + x;
                    float sy = pointsY[j] + y;
                    if (sx >= 0 && sy >= 0 && sx <= width - 1 && sy <= height - 1)
                    {
                        samples[count++] = GetBilinearSample(src, sx, sy);
                    }
                }
                dst.Pixels[y * width + x] = Blend(samples.AsSpan(0, count));
            }
        }

        if (ReferenceEquals(src, dst))
        {
            var samples = new ColorBgra[Math.Max(1, n)];
            for (int y = rect.Y; y < rect.Bottom; y++)
            {
                token.ThrowIfCancellationRequested();
                Row(y, samples);
            }
        }
        else
        {
            Parallel.For(rect.Y, rect.Bottom, new ParallelOptions { CancellationToken = token },
                () => new ColorBgra[Math.Max(1, n)],
                (y, _, samples) => { Row(y, samples); return samples; },
                _ => { });
        }
    }

    /// <summary>
    /// ZoomBlurEffect: 64 fixed-point steps towards the centre (w/2 + offset.X·w/2, h/2 + offset.Y·h/2),
    /// alpha-weighted average of the samples that land on the picture.
    /// </summary>
    public static void ZoomBlur(Surface src, Surface dst, RectI rect, int amount, double offsetX, double offsetY, CancellationToken token = default)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        long w = dst.Width;
        long h = dst.Height;
        long fox = (long)(dst.Width * offsetX * 32768.0);
        long foy = (long)(dst.Height * offsetY * 32768.0);
        long fcx = fox + (w << 15);
        long fcy = foy + (h << 15);
        long fz = amount;
        const int n = 64;
        int width = src.Width, height = src.Height;
        var px = src.Pixels;
        Parallel.For(rect.Y, rect.Bottom, new ParallelOptions { CancellationToken = token }, y =>
        {
            for (int x = rect.X; x < rect.Right; x++)
            {
                long fx = ((long)x << 16) - fcx;
                long fy = ((long)y << 16) - fcy;
                var c0 = px[y * width + x];
                int sr = c0.R * c0.A, sg = c0.G * c0.A, sb = c0.B * c0.A, sa = c0.A, sc = 1;
                for (int i = 0; i < n; i++)
                {
                    fx -= ((fx >> 4) * fz) >> 10;
                    fy -= ((fy >> 4) * fz) >> 10;
                    int u = (int)((fx + fcx + 32768) >> 16);
                    int v = (int)((fy + fcy + 32768) >> 16);
                    if (u >= 0 && v >= 0 && u < width && v < height)
                    {
                        var c = px[v * width + u];
                        sr += c.R * c.A;
                        sg += c.G * c.A;
                        sb += c.B * c.A;
                        sa += c.A;
                        sc++;
                    }
                }
                dst.Pixels[y * width + x] = sa != 0
                    ? new ColorBgra(ClampToByte(sb / sa), ClampToByte(sg / sa), ClampToByte(sr / sa), ClampToByte(sa / sc))
                    : ColorBgra.Transparent;
            }
        });
    }

    /// <summary>BrightnessAndContrastAdjustment, with its intensity-keyed 64K lookup table.</summary>
    public static void BrightnessContrast(Surface src, Surface dst, RectI rect, int brightness, int contrast)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        int multiply, divide;
        if (contrast < 0) { multiply = contrast + 100; divide = 100; }
        else if (contrast > 0) { multiply = 100; divide = 100 - contrast; }
        else { multiply = 1; divide = 1; }

        var table = new byte[65536];
        if (divide == 0)
        {
            for (int intensity = 0; intensity < 256; intensity++)
                table[intensity] = intensity + brightness < 128 ? (byte)0 : (byte)255;
        }
        else if (divide == 100)
        {
            for (int intensity = 0; intensity < 256; intensity++)
            {
                int shift = (intensity - 127) * multiply / divide + 127 - intensity + brightness;
                for (int col = 0; col < 256; col++) table[intensity * 256 + col] = ClampToByte(col + shift);
            }
        }
        else
        {
            for (int intensity = 0; intensity < 256; intensity++)
            {
                int shift = (intensity - 127 + brightness) * multiply / divide + 127 - intensity;
                for (int col = 0; col < 256; col++) table[intensity * 256 + col] = ClampToByte(col + shift);
            }
        }

        int width = src.Width;
        Parallel.For(rect.Y, rect.Bottom, y =>
        {
            for (int x = rect.X; x < rect.Right; x++)
            {
                var col = src.Pixels[y * width + x];
                int i = GetIntensityByte(col);
                if (divide == 0)
                {
                    byte c = table[i];
                    dst.Pixels[y * width + x] = new ColorBgra(c, c, c, col.A);
                }
                else
                {
                    int shiftIndex = i * 256;
                    dst.Pixels[y * width + x] = new ColorBgra(table[shiftIndex + col.B], table[shiftIndex + col.G], table[shiftIndex + col.R], col.A);
                }
            }
        });
    }

    private const int NoiseTableSize = 16384;
    private static readonly Lazy<int[]> NoiseLookup = new(InitNoiseLookup);

    private static double NormalCurve(double x, double scale) => scale * Math.Exp(-x * x / 2);

    private static int[] InitNoiseLookup()
    {
        double l = 5, r = 10, scale = 50, sum;
        while (r - l > 0.0000001)
        {
            sum = 0;
            scale = (l + r) * 0.5;
            for (int i = 0; i < NoiseTableSize; i++)
            {
                sum += NormalCurve(16.0 * ((double)i - NoiseTableSize / 2) / NoiseTableSize, scale);
                if (sum > 1000000) break;
            }
            if (sum > NoiseTableSize) r = scale;
            else if (sum < NoiseTableSize) l = scale;
            else break;
        }
        var lookup = new int[NoiseTableSize];
        sum = 0;
        int roundedSum = 0;
        for (int i = 0; i < NoiseTableSize; i++)
        {
            sum += NormalCurve(16.0 * ((double)i - NoiseTableSize / 2) / NoiseTableSize, scale);
            int lastRoundedSum = roundedSum;
            roundedSum = (int)sum;
            for (int j = lastRoundedSum; j < roundedSum && j < NoiseTableSize; j++)
                lookup[j] = (i - NoiseTableSize / 2) * 65536 / NoiseTableSize;
        }
        return lookup;
    }

    /// <summary>
    /// AddNoiseEffect: normal-distributed per-channel noise from a 16384-entry table, mixed towards its luma by
    /// <paramref name="colorSaturation"/>, scaled by intensity²/4. The classic effect seeds from the clock; the port
    /// takes an explicit <paramref name="random"/> so a seed can reproduce a result. Rows are processed in
    /// order with one generator, as a single render thread would.
    /// </summary>
    public static void AddNoise(Surface src, Surface dst, RectI rect, int intensity, int colorSaturation, int coverage, Random random)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty) return;
        int dev = intensity * intensity / 4;
        int sat = colorSaturation * 4096 / 100;
        double cover = 0.01 * coverage;
        var lookup = NoiseLookup.Value;
        int width = src.Width;
        for (int y = rect.Y; y < rect.Bottom; y++)
        {
            for (int x = rect.X; x < rect.Right; x++)
            {
                var s = src.Pixels[y * width + x];
                if (random.NextDouble() > cover)
                {
                    dst.Pixels[y * width + x] = s;
                    continue;
                }
                int r = lookup[random.Next(NoiseTableSize)];
                int g = lookup[random.Next(NoiseTableSize)];
                int b = lookup[random.Next(NoiseTableSize)];
                int i = (4899 * r + 9618 * g + 1867 * b) >> 14;
                r = i + (((r - i) * sat) >> 12);
                g = i + (((g - i) * sat) >> 12);
                b = i + (((b - i) * sat) >> 12);
                dst.Pixels[y * width + x] = new ColorBgra(
                    ClampToByte(s.B + ((b * dev + 32768) >> 16)),
                    ClampToByte(s.G + ((g * dev + 32768) >> 16)),
                    ClampToByte(s.R + ((r * dev + 32768) >> 16)),
                    s.A);
            }
        }
    }

    public static void CopyRect(Surface src, Surface dst, RectI rect)
    {
        rect = rect.Intersect(src.Bounds);
        if (rect.IsEmpty || ReferenceEquals(src, dst)) return;
        int width = src.Width;
        for (int y = rect.Y; y < rect.Bottom; y++)
            Array.Copy(src.Pixels, y * width + rect.X, dst.Pixels, y * width + rect.X, rect.Width);
    }
}
