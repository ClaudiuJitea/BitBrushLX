using BitBrush.Core;

namespace PluginsBitBrushLX.Shared;

/// <summary>
/// Disk-shaped neighbourhood operations used by the Blurs and Drop Shadow effects.
/// The original assemblies compute the half-width table of a rasterised circle
/// (Algorithms.CalculateCircle) and accumulate row windows; the same table is used here.
/// </summary>
internal static class DiskKernel
{
    /// <summary>Half-width of the filled circle for each |dy| (index 0 = centre row).</summary>
    public static byte[] Circle(int radius)
    {
        var result = new byte[radius + 1];
        result[0] = (byte)radius;
        if (radius <= 1) return result;

        int x = 0;
        int y = radius;
        int decision = (5 - radius * 4) / 4;
        do
        {
            x++;
            if (decision >= 0)
            {
                y--;
                decision -= 2 * y;
            }
            decision += 2 * x + 1;
            result[x] = (byte)y;
            result[y] = (byte)x;
        }
        while (x < y);

        return result;
    }

    public static int CountPixels(byte[] circle)
    {
        int sum = 0;
        foreach (byte halfWidth in circle) sum += halfWidth;
        return sum * 4 + 1;
    }

    private static int Clamp(int value, int max) => value < 0 ? 0 : value >= max ? max - 1 : value;

    /// <summary>Mean of every BGRA channel over a filled circle (AverageBlurEffect).</summary>
    public static void AverageBlur(Surface source, Surface destination, int radius,
        CancellationToken cancellationToken = default, IProgress<double>? progress = null)
    {
        int width = source.Width;
        int height = source.Height;
        if (radius < 1)
        {
            destination.CopyPixelsFrom(source);
            return;
        }

        byte[] circle = Circle(radius);
        int count = CountPixels(circle);
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;
        int done = 0;

        Parallel.For(0, height, new ParallelOptions { CancellationToken = cancellationToken },
            () => new AverageBuffers(width),
            (y, _, buffer) =>
            {
                buffer.Reset();
                for (int dy = -radius; dy <= radius; dy++)
                {
                    int halfWidth = circle[Math.Abs(dy)];
                    int sy = Clamp(y + dy, height);
                    int row = sy * width;
                    buffer.BuildPrefixes(src, row, width);
                    buffer.AccumulateRow(halfWidth, width);
                }

                int dstRow = y * width;
                for (int x = 0; x < width; x++)
                {
                    dst[dstRow + x] = new ColorBgra(
                        PortMath.ToByte(buffer.SumB[x] / (double)count),
                        PortMath.ToByte(buffer.SumG[x] / (double)count),
                        PortMath.ToByte(buffer.SumR[x] / (double)count),
                        PortMath.ToByte(buffer.SumA[x] / (double)count));
                }

                int d = Interlocked.Increment(ref done);
                if ((d & 15) == 0) progress?.Report(d / (double)height);
                return buffer;
            },
            _ => { });

        progress?.Report(1);
    }

    private sealed class AverageBuffers
    {
        private readonly int[] _prefixB;
        private readonly int[] _prefixG;
        private readonly int[] _prefixR;
        private readonly int[] _prefixA;
        public readonly int[] SumB;
        public readonly int[] SumG;
        public readonly int[] SumR;
        public readonly int[] SumA;

        public AverageBuffers(int width)
        {
            _prefixB = new int[width + 1];
            _prefixG = new int[width + 1];
            _prefixR = new int[width + 1];
            _prefixA = new int[width + 1];
            SumB = new int[width];
            SumG = new int[width];
            SumR = new int[width];
            SumA = new int[width];
        }

        public void Reset()
        {
            Array.Clear(SumB);
            Array.Clear(SumG);
            Array.Clear(SumR);
            Array.Clear(SumA);
        }

        public void BuildPrefixes(ColorBgra[] pixels, int row, int width)
        {
            int b = 0, g = 0, r = 0, a = 0;
            for (int x = 0; x < width; x++)
            {
                ColorBgra c = pixels[row + x];
                b += c.B;
                g += c.G;
                r += c.R;
                a += c.A;
                _prefixB[x + 1] = b;
                _prefixG[x + 1] = g;
                _prefixR[x + 1] = r;
                _prefixA[x + 1] = a;
            }
        }

        public void AccumulateRow(int halfWidth, int width)
        {
            // Transforms.AverageBlur samples clamped coordinates, so pixels at the image
            // edge are counted several times. Reproduce that edge weighting exactly.
            int b0 = _prefixB[1], g0 = _prefixG[1], r0 = _prefixR[1], a0 = _prefixA[1];
            int bLast = _prefixB[width] - _prefixB[width - 1];
            int gLast = _prefixG[width] - _prefixG[width - 1];
            int rLast = _prefixR[width] - _prefixR[width - 1];
            int aLast = _prefixA[width] - _prefixA[width - 1];

            for (int x = 0; x < width; x++)
            {
                int lo = x - halfWidth;
                if (lo < 0) lo = 0;
                int hi = x + halfWidth;
                if (hi >= width) hi = width - 1;

                int leftExtra = x < halfWidth ? halfWidth - x : 0;
                int rightExtra = x + halfWidth >= width ? halfWidth - (width - 1 - x) : 0;

                SumB[x] += _prefixB[hi + 1] - _prefixB[lo] + leftExtra * b0 + rightExtra * bLast;
                SumG[x] += _prefixG[hi + 1] - _prefixG[lo] + leftExtra * g0 + rightExtra * gLast;
                SumR[x] += _prefixR[hi + 1] - _prefixR[lo] + leftExtra * r0 + rightExtra * rLast;
                SumA[x] += _prefixA[hi + 1] - _prefixA[lo] + leftExtra * a0 + rightExtra * aLast;
            }
        }
    }

    /// <summary>Extracts the alpha channel and dilates it with a filled circle (AlphaSurface).</summary>
    public static byte[] WidenAlpha(Surface source, int radius, CancellationToken cancellationToken = default)
    {
        int width = source.Width;
        int height = source.Height;
        var alpha = new byte[width * height];
        ColorBgra[] pixels = source.Pixels;
        for (int i = 0; i < alpha.Length; i++) alpha[i] = pixels[i].A;

        var widened = new byte[alpha.Length];
        if (radius < 1)
        {
            Array.Copy(alpha, widened, alpha.Length);
            return widened;
        }

        byte[] circle = Circle(radius);
        Parallel.For(0, height, new ParallelOptions { CancellationToken = cancellationToken },
            () => new MaxBuffers(width),
            (y, _, buffer) =>
            {
                int outRow = y * width;
                Array.Clear(widened, outRow, width);
                for (int dy = -radius; dy <= radius; dy++)
                {
                    int halfWidth = circle[Math.Abs(dy)];
                    int sy = Clamp(y + dy, height);
                    buffer.SlidingMax(alpha, sy * width, width, halfWidth);
                    for (int x = 0; x < width; x++)
                    {
                        if (buffer.Window[x] > widened[outRow + x]) widened[outRow + x] = buffer.Window[x];
                    }
                }
                return buffer;
            },
            _ => { });

        return widened;
    }

    private sealed class MaxBuffers
    {
        private readonly int[] _deque;
        public readonly byte[] Window;

        public MaxBuffers(int width)
        {
            _deque = new int[width];
            Window = new byte[width];
        }

        public void SlidingMax(byte[] row, int offset, int width, int halfWidth)
        {
            int head = 0, tail = 0, next = 0;
            for (int x = 0; x < width; x++)
            {
                int right = x + halfWidth;
                if (right >= width) right = width - 1;
                while (next <= right)
                {
                    byte value = row[offset + next];
                    while (tail > head && row[offset + _deque[tail - 1]] <= value) tail--;
                    _deque[tail++] = next;
                    next++;
                }
                int left = x - halfWidth;
                if (left < 0) left = 0;
                while (_deque[head] < left) head++;
                Window[x] = row[offset + _deque[head]];
            }
        }
    }

    /// <summary>Average of an alpha plane over a filled circle (SumSurface + AverageBlurAlpha).</summary>
    public static byte[] AverageAlpha(byte[] alpha, int width, int height, int radius,
        CancellationToken cancellationToken = default)
    {
        if (radius < 1)
        {
            var copy = new byte[alpha.Length];
            Array.Copy(alpha, copy, alpha.Length);
            return copy;
        }

        byte[] circle = Circle(radius);
        int count = CountPixels(circle);
        var result = new byte[alpha.Length];
        Parallel.For(0, height, new ParallelOptions { CancellationToken = cancellationToken },
            () => new AlphaBuffers(width),
            (y, _, buffer) =>
            {
                Array.Clear(buffer.Sums);
                for (int dy = -radius; dy <= radius; dy++)
                {
                    int halfWidth = circle[Math.Abs(dy)];
                    int sy = Clamp(y + dy, height);
                    int row = sy * width;
                    int acc = 0;
                    buffer.Prefix[0] = 0;
                    for (int x = 0; x < width; x++)
                    {
                        acc += alpha[row + x];
                        buffer.Prefix[x + 1] = acc;
                    }
                    for (int x = 0; x < width; x++)
                    {
                        int lo = x - halfWidth;
                        if (lo < 0) lo = 0;
                        int hi = x + halfWidth;
                        if (hi >= width) hi = width - 1;
                        buffer.Sums[x] += buffer.Prefix[hi + 1] - buffer.Prefix[lo];
                    }
                }

                int outRow = y * width;
                for (int x = 0; x < width; x++)
                {
                    result[outRow + x] = PortMath.ToByte(buffer.Sums[x] / (double)count);
                }
                return buffer;
            },
            _ => { });

        return result;
    }

    private sealed class AlphaBuffers
    {
        public readonly int[] Prefix;
        public readonly int[] Sums;

        public AlphaBuffers(int width)
        {
            Prefix = new int[width + 1];
            Sums = new int[width];
        }
    }
}
