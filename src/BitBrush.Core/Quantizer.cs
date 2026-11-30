namespace BitBrush.Core;

/// <summary>
/// Builds a colour table from a picture's own pixels and maps the picture onto it.
/// Used by writers whose format has a limited palette (GIF today). Deterministic throughout:
/// integer arithmetic only, fixed iteration order, no randomness, no culture-sensitive comparisons.
/// </summary>

public static class Quantizer
{
    /// <summary>Bits kept per channel by the histogram used to choose colours.</summary>
    public const int BucketBits = 5;

    /// <summary>How many colours a full table holds.</summary>
    public const int MaxColors = 256;

    private const int BucketLevels = 1 << BucketBits;
    private const int BucketShift = 8 - BucketBits;
    private const int BucketCount = BucketLevels * BucketLevels * BucketLevels;

    /// <summary>
    /// Chooses at most <paramref name="maxColors"/> opaque colours that best represent
    /// <paramref name="source"/>, ordered by how many pixels each covers (most first).
    /// Pixels with alpha below <paramref name="alphaThreshold"/> are ignored.
    /// </summary>
    public static ColorBgra[] BuildPalette(Surface source, int maxColors, byte alphaThreshold = 128)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxColors, 1);

        var counts = new int[BucketCount];
        var sumR = new long[BucketCount];
        var sumG = new long[BucketCount];
        var sumB = new long[BucketCount];

        ReadOnlySpan<ColorBgra> pixels = source.ReadOnlySpan;
        int used = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            ColorBgra c = pixels[i];
            if (c.A < alphaThreshold)
            {
                continue;
            }

            int key = BucketKey(c.R, c.G, c.B);
            if (counts[key] == 0)
            {
                used++;
            }

            counts[key]++;
            sumR[key] += c.R;
            sumG[key] += c.G;
            sumB[key] += c.B;
        }

        if (used == 0)
        {
            return new[] { ColorBgra.Black };
        }

        // Compact the occupied buckets into ascending key order, so the split order never depends on hashing.
        var buckets = new int[used];
        int write = 0;
        for (int k = 0; k < BucketCount; k++)
        {
            if (counts[k] != 0)
            {
                buckets[write++] = k;
            }
        }

        var scratch = new long[used];
        var starts = new int[maxColors];
        var ends = new int[maxColors];
        int boxCount = 1;
        starts[0] = 0;
        ends[0] = used;

        // Median cut: keep splitting the box with the most weight spread over the widest colour range.
        while (boxCount < maxColors)
        {
            int best = -1;
            long bestScore = -1;
            for (int i = 0; i < boxCount; i++)
            {
                if (ends[i] - starts[i] < 2)
                {
                    continue;
                }

                long score = BoxScore(buckets, counts, starts[i], ends[i]);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }

            if (best < 0)
            {
                break;
            }

            int start = starts[best];
            int end = ends[best];
            GetRanges(buckets, start, end, out int minR, out int maxR, out int minG, out int maxG, out int minB, out int maxB);
            int rangeR = maxR - minR;
            int rangeG = maxG - minG;
            int rangeB = maxB - minB;
            int channel = rangeB >= rangeR && rangeB >= rangeG ? 2 : rangeG >= rangeR ? 1 : 0;

            // Sort by the widest channel, packing the bucket's own key behind it so ties stay in a fixed order.
            for (int i = start; i < end; i++)
            {
                int k = buckets[i];
                int key = channel switch
                {
                    0 => ((k >> 10) << 10) | (k & 0x3FF),
                    1 => (((k >> 5) & 31) << 10) | ((k >> 10) << 5) | (k & 31),
                    _ => ((k & 31) << 10) | (k >> 5),
                };
                scratch[i] = ((long)key << 32) | (uint)k;
            }

            Array.Sort(scratch, start, end - start);
            for (int i = start; i < end; i++)
            {
                buckets[i] = (int)(scratch[i] & 0xFFFFFFFFL);
            }

            long population = 0;
            for (int i = start; i < end; i++)
            {
                population += counts[buckets[i]];
            }

            // Cut where half the pixels lie: at least one bucket stays on each side.
            long half = population / 2;
            long accumulated = 0;
            int split = end - 1;
            for (int i = start; i < end - 1; i++)
            {
                accumulated += counts[buckets[i]];
                if (accumulated > half)
                {
                    split = i + 1;
                    break;
                }
            }

            if (split <= start)
            {
                split = start + 1;
            }

            if (split >= end)
            {
                split = end - 1;
            }

            starts[best] = start;
            ends[best] = split;
            starts[boxCount] = split;
            ends[boxCount] = end;
            boxCount++;
        }

        // Each box becomes the population-weighted average of the exact colours it holds.
        var entries = new (ColorBgra Colour, long Count)[boxCount];
        for (int i = 0; i < boxCount; i++)
        {
            long n = 0;
            long r = 0;
            long g = 0;
            long b = 0;
            for (int j = starts[i]; j < ends[i]; j++)
            {
                int k = buckets[j];
                long c = counts[k];
                n += c;
                r += sumR[k];
                g += sumG[k];
                b += sumB[k];
            }

            var colour = ColorBgra.FromArgb(
                255,
                ByteMath.Clamp((int)((r + (n / 2)) / n)),
                ByteMath.Clamp((int)((g + (n / 2)) / n)),
                ByteMath.Clamp((int)((b + (n / 2)) / n)));
            entries[i] = (colour, n);
        }

        Array.Sort(entries, static (a, b) =>
        {
            int byCount = b.Count.CompareTo(a.Count);
            if (byCount != 0)
            {
                return byCount;
            }

            int byR = a.Colour.R.CompareTo(b.Colour.R);
            if (byR != 0)
            {
                return byR;
            }

            int byG = a.Colour.G.CompareTo(b.Colour.G);
            return byG != 0 ? byG : a.Colour.B.CompareTo(b.Colour.B);
        });

        var palette = new ColorBgra[entries.Length];
        for (int i = 0; i < entries.Length; i++)
        {
            palette[i] = entries[i].Colour;
        }

        return palette;
    }

    /// <summary>
    /// Maps every pixel of <paramref name="source"/> to an index in <paramref name="palette"/>.
    /// Pixels below <paramref name="alphaThreshold"/> take <paramref name="transparentIndex"/>
    /// (or 0 when that is negative), and no opaque pixel is ever given that index.
    /// With <paramref name="dither"/> the rounding error is pushed onto neighbouring pixels
    /// (Floyd-Steinberg) so gradients do not band.
    /// </summary>
    public static byte[] MapToIndices(
        Surface source,
        ColorBgra[] palette,
        bool dither = false,
        byte alphaThreshold = 128,
        int transparentIndex = -1)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(palette);
        if (palette.Length == 0)
        {
            throw new ArgumentException("A palette needs at least one colour.", nameof(palette));
        }

        if (transparentIndex >= palette.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(transparentIndex),
                "The transparent index must name an entry of the palette, or be negative.");
        }

        int width = source.Width;
        int height = source.Height;
        var indices = new byte[width * height];
        var nearest = new short[BucketCount];
        Array.Fill(nearest, (short)-1);

        // Errors are held in sixteenths so the diffusion is exact integer arithmetic.
        var carryR = new int[width + 2];
        var carryG = new int[width + 2];
        var carryB = new int[width + 2];
        var nextR = new int[width + 2];
        var nextG = new int[width + 2];
        var nextB = new int[width + 2];

        ReadOnlySpan<ColorBgra> pixels = source.ReadOnlySpan;
        for (int y = 0; y < height; y++)
        {
            if (dither)
            {
                Array.Clear(nextR);
                Array.Clear(nextG);
                Array.Clear(nextB);
            }

            int rowStart = y * width;
            for (int x = 0; x < width; x++)
            {
                ColorBgra c = pixels[rowStart + x];
                if (c.A < alphaThreshold)
                {
                    indices[rowStart + x] = (byte)(transparentIndex >= 0 ? transparentIndex : 0);
                    continue;
                }

                int r = c.R;
                int g = c.G;
                int b = c.B;
                if (dither)
                {
                    r = Math.Clamp(r + (carryR[x + 1] / 16), 0, 255);
                    g = Math.Clamp(g + (carryG[x + 1] / 16), 0, 255);
                    b = Math.Clamp(b + (carryB[x + 1] / 16), 0, 255);
                }

                int index = Nearest(r, g, b);
                indices[rowStart + x] = (byte)index;

                if (!dither)
                {
                    continue;
                }

                ColorBgra chosen = palette[index];
                int er = r - chosen.R;
                int eg = g - chosen.G;
                int eb = b - chosen.B;

                carryR[x + 2] += er * 7;
                carryG[x + 2] += eg * 7;
                carryB[x + 2] += eb * 7;
                nextR[x] += er * 3;
                nextG[x] += eg * 3;
                nextB[x] += eb * 3;
                nextR[x + 1] += er * 5;
                nextG[x + 1] += eg * 5;
                nextB[x + 1] += eb * 5;
                nextR[x + 2] += er;
                nextG[x + 2] += eg;
                nextB[x + 2] += eb;
            }

            if (dither)
            {
                (carryR, nextR) = (nextR, carryR);
                (carryG, nextG) = (nextG, carryG);
                (carryB, nextB) = (nextB, carryB);
            }
        }

        return indices;

        int Nearest(int r, int g, int b)
        {
            int key = BucketKey(r, g, b);
            short cached = nearest[key];
            if (cached >= 0)
            {
                return cached;
            }

            long bestDistance = long.MaxValue;
            int bestIndex = -1;
            for (int i = 0; i < palette.Length; i++)
            {
                if (i == transparentIndex)
                {
                    continue;
                }

                ColorBgra p = palette[i];
                long dr = r - p.R;
                long dg = g - p.G;
                long db = b - p.B;
                long distance = (dr * dr) + (dg * dg) + (db * db);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = i;
                }
            }

            if (bestIndex < 0)
            {
                bestIndex = transparentIndex == 0 && palette.Length > 1 ? 1 : 0;
            }

            nearest[key] = (short)bestIndex;
            return bestIndex;
        }
    }

    private static int BucketKey(int r, int g, int b) =>
        ((r >> BucketShift) << (BucketBits * 2)) | ((g >> BucketShift) << BucketBits) | (b >> BucketShift);

    private static long BoxScore(int[] buckets, int[] counts, int start, int end)
    {
        GetRanges(buckets, start, end, out int minR, out int maxR, out int minG, out int maxG, out int minB, out int maxB);
        long population = 0;
        for (int i = start; i < end; i++)
        {
            population += counts[buckets[i]];
        }

        long range = (maxR - minR) + (maxG - minG) + (maxB - minB);
        return population * range;
    }

    private static void GetRanges(
        int[] buckets,
        int start,
        int end,
        out int minR,
        out int maxR,
        out int minG,
        out int maxG,
        out int minB,
        out int maxB)
    {
        minR = minG = minB = BucketLevels - 1;
        maxR = maxG = maxB = 0;
        for (int i = start; i < end; i++)
        {
            int k = buckets[i];
            int r = k >> (BucketBits * 2);
            int g = (k >> BucketBits) & (BucketLevels - 1);
            int b = k & (BucketLevels - 1);
            if (r < minR)
            {
                minR = r;
            }

            if (r > maxR)
            {
                maxR = r;
            }

            if (g < minG)
            {
                minG = g;
            }

            if (g > maxG)
            {
                maxG = g;
            }

            if (b < minB)
            {
                minB = b;
            }

            if (b > maxB)
            {
                maxB = b;
            }
        }
    }
}
