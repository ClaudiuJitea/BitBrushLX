using System.Numerics;
using System.Runtime.CompilerServices;

namespace BitBrush.Core;

/// <summary>
/// Anti-aliased selection coverage mask (one byte per pixel, 0 = outside, 255 = fully inside).
/// </summary>
public sealed class SelectionMask
{
    private readonly byte[] _coverage;

    public SelectionMask(int width, int height, byte[]? coverage = null)
    {
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
        _coverage = coverage ?? new byte[Width * Height];
        if (_coverage.Length != Width * Height) throw new ArgumentException("Coverage length mismatch.");
    }

    public static SelectionMask Empty => new(0, 0);
    public static SelectionMask EmptyFor(int width, int height) => new(width, height);

    public int Width { get; }
    public int Height { get; }
    public byte[] Coverage => _coverage;
    public bool IsEmpty => _coverage.Length == 0 || GetBounds().IsEmpty;

    // Bounds and outline are scanned lazily and cached: the canvas, the status bar and every brush dab ask for
    // them on each pointer move, and a full-mask scan per ask was the main source of stroke stutter. The cache
    // is dropped by the indexer setter; Coverage is only ever read by callers.
    private RectI? _boundsCache;
    private IReadOnlyList<(int X1, int Y1, int X2, int Y2)>? _runsCache;

    public byte this[int x, int y]
    {
        get => (uint)x >= (uint)Width || (uint)y >= (uint)Height ? (byte)0 : _coverage[y * Width + x];
        set
        {
            if ((uint)x < (uint)Width && (uint)y < (uint)Height)
            {
                _coverage[y * Width + x] = value;
                _boundsCache = null;
                _runsCache = null;
            }
        }
    }

    /// <summary>Drop cached bounds/outline after writing to <see cref="Coverage"/> directly.</summary>
    public void InvalidateCaches()
    {
        _boundsCache = null;
        _runsCache = null;
    }

    public RectI GetBounds() => _boundsCache ??= ScanBounds();

    private RectI ScanBounds()
    {
        if (_coverage.Length == 0) return RectI.Empty;
        int first = _coverage.AsSpan().IndexOfAnyExcept((byte)0);
        if (first < 0) return RectI.Empty;
        int last = _coverage.AsSpan().LastIndexOfAnyExcept((byte)0);
        int minY = first / Width, maxY = last / Width;
        int minX = Width, maxX = -1;
        for (int y = minY; y <= maxY; y++)
        {
            var row = _coverage.AsSpan(y * Width, Width);
            int l = row.IndexOfAnyExcept((byte)0);
            if (l < 0) continue;
            int r = row.LastIndexOfAnyExcept((byte)0);
            if (l < minX) minX = l;
            if (r > maxX) maxX = r;
        }
        return RectI.FromLtrb(minX, minY, maxX + 1, maxY + 1);
    }

    public SelectionMask Clone() => new(Width, Height, (byte[])_coverage.Clone());

    public SelectionMask Invert()
    {
        var result = new byte[_coverage.Length];
        for (int i = 0; i < result.Length; i++) result[i] = (byte)(255 - _coverage[i]);
        return new SelectionMask(Width, Height, result);
    }

    /// <summary>Extend the selection outwards by <paramref name="pixels"/> with rounded corners.</summary>
    public SelectionMask Grow(double pixels)
    {
        if (pixels <= 0 || IsEmpty) return Clone();
        var area = GetBounds().Inflate((int)Math.Ceiling(pixels) + 1).Clamp(Width, Height);
        var distance = Distance(area, toSelected: true);
        var result = (byte[])_coverage.Clone();
        Parallel.For(area.Y, area.Bottom, y =>
        {
            for (int x = area.X; x < area.Right; x++)
            {
                // Between pixel centers: the neighbor of a selected pixel is 1 away and belongs to a growth of 1.
                double d = Math.Sqrt(distance[(y - area.Y) * area.Width + x - area.X]);
                int cov = (int)Math.Round(Math.Clamp(pixels + 1 - d, 0, 1) * 255);
                int i = y * Width + x;
                if (cov > result[i]) result[i] = (byte)cov;
            }
        });
        return new SelectionMask(Width, Height, result);
    }

    /// <summary>Pull the selection's edge inwards by <paramref name="pixels"/>; the image border does not count as an edge.</summary>
    public SelectionMask Shrink(double pixels)
    {
        if (pixels <= 0 || IsEmpty) return Clone();
        var area = GetBounds().Inflate(1).Clamp(Width, Height);
        var distance = Distance(area, toSelected: false);
        var result = (byte[])_coverage.Clone();
        Parallel.For(area.Y, area.Bottom, y =>
        {
            for (int x = area.X; x < area.Right; x++)
            {
                double d = Math.Sqrt(distance[(y - area.Y) * area.Width + x - area.X]);
                int cov = (int)Math.Round(Math.Clamp(d - pixels, 0, 1) * 255);
                int i = y * Width + x;
                if (cov < result[i]) result[i] = (byte)cov;
            }
        });
        return new SelectionMask(Width, Height, result);
    }

    /// <summary>A band of the given width centred on the selection's edge.</summary>
    public SelectionMask Border(double width)
    {
        double half = Math.Max(0.5, width / 2);
        return Grow(half).Combine(Shrink(half), SelectionCombineMode.Exclude);
    }

    /// <summary>
    /// Soften the edge over about <paramref name="radius"/> pixels (three box blurs, close to a Gaussian). Pixels past
    /// the image border repeat the border, so a selection that touches it stays solid there.
    /// </summary>
    public SelectionMask Feather(double radius)
    {
        if (radius <= 0 || IsEmpty) return Clone();
        int r = Math.Max(1, (int)Math.Round(radius / 2));
        var area = GetBounds().Inflate(r * 3 + 1).Clamp(Width, Height);
        int w = area.Width, h = area.Height;
        var a = new float[w * h];
        var b = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) a[y * w + x] = _coverage[(area.Y + y) * Width + area.X + x];
        for (int pass = 0; pass < 3; pass++)
        {
            Parallel.For(0, h, y => BoxBlurLine(a, b, y * w, 1, w, r));
            Parallel.For(0, w, x => BoxBlurLine(b, a, x, w, h, r));
        }
        var result = new byte[_coverage.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) result[(area.Y + y) * Width + area.X + x] = (byte)Math.Clamp((int)MathF.Round(a[y * w + x]), 0, 255);
        return new SelectionMask(Width, Height, result);
    }

    private static void BoxBlurLine(float[] src, float[] dst, int start, int stride, int count, int r)
    {
        double sum = 0;
        for (int k = -r; k <= r; k++) sum += src[start + Math.Clamp(k, 0, count - 1) * stride];
        double scale = 1.0 / (2 * r + 1);
        for (int i = 0; i < count; i++)
        {
            dst[start + i * stride] = (float)(sum * scale);
            sum += src[start + Math.Min(i + r + 1, count - 1) * stride] - src[start + Math.Max(i - r, 0) * stride];
        }
    }

    /// <summary>Squared distance from every pixel of <paramref name="area"/> to its nearest selected or unselected one (exact, linear time).</summary>
    private double[] Distance(RectI area, bool toSelected)
    {
        const double Far = 1e12;
        int w = area.Width, h = area.Height;
        var grid = new double[w * h];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++) grid[y * w + x] = _coverage[(area.Y + y) * Width + area.X + x] >= 128 == toSelected ? 0 : Far;
        });
        Parallel.For(0, w, () => new LineBuffers(Math.Max(w, h)), (x, _, buffers) => { DistanceLine(grid, x, w, h, buffers); return buffers; }, _ => { });
        Parallel.For(0, h, () => new LineBuffers(Math.Max(w, h)), (y, _, buffers) => { DistanceLine(grid, y * w, 1, w, buffers); return buffers; }, _ => { });
        return grid;
    }

    private sealed class LineBuffers(int size)
    {
        public readonly double[] F = new double[size];
        public readonly int[] V = new int[size];
        public readonly double[] Z = new double[size + 1];
    }

    // One pass of the Felzenszwalb-Huttenlocher distance transform: the lower envelope of parabolas along a line.
    private static void DistanceLine(double[] grid, int start, int stride, int n, LineBuffers buffers)
    {
        var (f, v, z) = (buffers.F, buffers.V, buffers.Z);
        for (int i = 0; i < n; i++) f[i] = grid[start + i * stride];
        int k = 0;
        v[0] = 0;
        z[0] = double.NegativeInfinity;
        z[1] = double.PositiveInfinity;
        for (int q = 1; q < n; q++)
        {
            double s;
            while (true)
            {
                int p = v[k];
                s = (f[q] + (double)q * q - (f[p] + (double)p * p)) / (2.0 * (q - p));
                if (s > z[k]) break;
                k--;
            }
            v[++k] = q;
            z[k] = s;
            z[k + 1] = double.PositiveInfinity;
        }
        k = 0;
        for (int q = 0; q < n; q++)
        {
            while (z[k + 1] < q) k++;
            grid[start + q * stride] = (double)(q - v[k]) * (q - v[k]) + f[v[k]];
        }
    }

    /// <summary>The mask mirrored like the image under Flip Horizontal, Flip Vertical or (both) Rotate 180°.</summary>
    public SelectionMask Mirror(bool horizontal, bool vertical)
    {
        var result = new byte[_coverage.Length];
        for (int y = 0; y < Height; y++)
        {
            var row = result.AsSpan((vertical ? Height - 1 - y : y) * Width, Width);
            _coverage.AsSpan(y * Width, Width).CopyTo(row);
            if (horizontal) row.Reverse();
        }
        return new SelectionMask(Width, Height, result);
    }

    /// <summary>The mask turned by 90° together with the image.</summary>
    public SelectionMask Rotate90(bool clockwise)
    {
        var result = new byte[_coverage.Length];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int nx = clockwise ? Height - 1 - y : y, ny = clockwise ? x : Width - 1 - x;
                result[ny * Height + nx] = _coverage[y * Width + x];
            }
        return new SelectionMask(Height, Width, result);
    }

    /// <summary>Select the visible pixels of a layer, partially where they are translucent.</summary>
    public static SelectionMask FromAlpha(Surface surface)
    {
        var result = new byte[surface.PixelCount];
        var pixels = surface.Pixels;
        for (int i = 0; i < result.Length; i++) result[i] = pixels[i].A;
        return new SelectionMask(surface.Width, surface.Height, result);
    }

    public SelectionMask Combine(SelectionMask other, SelectionCombineMode mode)
    {
        if (other.Width != Width || other.Height != Height) throw new ArgumentException("Selection size mismatch.");
        if (mode == SelectionCombineMode.Replace) return other.Clone();
        var result = new byte[_coverage.Length];
        for (int i = 0; i < result.Length; i++)
        {
            int a = _coverage[i];
            int b = other._coverage[i];
            result[i] = mode switch
            {
                SelectionCombineMode.Union => (byte)Math.Max(a, b),
                SelectionCombineMode.Intersect => (byte)Math.Min(a, b),
                SelectionCombineMode.Exclude => (byte)Math.Max(0, a - b),
                SelectionCombineMode.Xor => (byte)Math.Abs(a - b),
                _ => (byte)b,
            };
        }
        return new SelectionMask(Width, Height, result);
    }

    /// <summary>Return a copy of this mask translated by (<paramref name="dx"/>, <paramref name="dy"/>) pixels.</summary>
    public SelectionMask Translate(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return Clone();
        var moved = new SelectionMask(Width, Height);
        var b = GetBounds();
        if (b.IsEmpty) return moved;

        int srcX0 = Math.Max(b.X, -dx);
        int srcX1 = Math.Min(b.Right, Width - dx);
        int copyW = srcX1 - srcX0;
        if (copyW <= 0) return moved;

        int dstX0 = srcX0 + dx;
        for (int sy = b.Y; sy < b.Bottom; sy++)
        {
            int ty = sy + dy;
            if ((uint)ty >= (uint)Height) continue;
            Array.Copy(_coverage, sy * Width + srcX0, moved._coverage, ty * Width + dstX0, copyW);
        }
        var shifted = new RectI(b.X + dx, b.Y + dy, b.Width, b.Height);
        if (shifted.Intersect(RectI.Bounds(Width, Height)) == shifted)
        {
            // Nothing was clipped, so the outline is the same shape shifted: carry the caches over instead of
            // rescanning a full mask on every Move Selection pointer event.
            moved._boundsCache = shifted;
            if (_runsCache is { } runs)
            {
                var list = new (int, int, int, int)[runs.Count];
                for (int i = 0; i < list.Length; i++)
                {
                    var (x1, y1, x2, y2) = runs[i];
                    list[i] = (x1 + dx, y1 + dy, x2 + dx, y2 + dy);
                }
                moved._runsCache = list;
            }
        }
        return moved;
    }

    /// <summary>
    /// Outline as maximal horizontal and vertical runs (collinear unit edges merged), cached per mask. This is
    /// what the canvas strokes for marching ants; a large selection yields a few hundred runs instead of tens of
    /// thousands of unit segments.
    /// </summary>
    public IReadOnlyList<(int X1, int Y1, int X2, int Y2)> OutlineRuns() => _runsCache ??= BuildRuns();

    private IReadOnlyList<(int X1, int Y1, int X2, int Y2)> BuildRuns()
    {
        var b = GetBounds();
        if (b.IsEmpty) return Array.Empty<(int, int, int, int)>();
        var runs = new List<(int, int, int, int)>();
        for (int y = b.Y; y <= b.Bottom; y++)
        {
            int start = -1;
            int startKind = 0;
            for (int x = b.X; x <= b.Right; x++)
            {
                int kind = 0;
                if (x < b.Right)
                {
                    bool above = y > 0 && _coverage[(y - 1) * Width + x] >= 128;
                    bool below = y < Height && _coverage[y * Width + x] >= 128;
                    kind = above == below ? 0 : (below ? 1 : 2);
                }
                if (kind != startKind)
                {
                    if (startKind != 0) runs.Add((start, y, x, y));
                    start = x;
                    startKind = kind;
                }
            }
        }
        for (int x = b.X; x <= b.Right; x++)
        {
            int start = -1;
            int startKind = 0;
            for (int y = b.Y; y <= b.Bottom; y++)
            {
                int kind = 0;
                if (y < b.Bottom)
                {
                    bool left = x > 0 && _coverage[y * Width + x - 1] >= 128;
                    bool right = x < Width && _coverage[y * Width + x] >= 128;
                    kind = left == right ? 0 : (right ? 1 : 2);
                }
                if (kind != startKind)
                {
                    if (startKind != 0) runs.Add((x, start, x, y));
                    start = y;
                    startKind = kind;
                }
            }
        }
        return runs;
    }

    /// <summary>
    /// Text form of the selection outline used by Copy Selection Outline / Paste Selection: a "bounds" header
    /// followed by one "x1,y1 x2,y2" unit edge per line. Coverage is thresholded at 50 %.
    /// </summary>
    public string ToOutlineText()
    {
        var sb = new System.Text.StringBuilder();
        var b = GetBounds();
        sb.Append(System.FormattableString.Invariant($"bounds {b.X},{b.Y} {b.Width}x{b.Height}")).Append('\n');
        foreach (var (x1, y1, x2, y2) in OutlineSegments())
        {
            sb.Append(System.FormattableString.Invariant($"{x1},{y1} {x2},{y2}")).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// Rebuild a mask from <see cref="ToOutlineText"/> output. The vertical edges on each pixel row toggle
    /// inside/outside (even-odd), which reproduces the thresholded selection exactly. Returns false when the
    /// text is not an outline.
    /// </summary>
    public static bool TryParseOutlineText(string? text, int width, int height, out SelectionMask mask)
    {
        mask = EmptyFor(width, height);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0 || !lines[0].StartsWith("bounds ", StringComparison.Ordinal)) return false;
        var rows = new Dictionary<int, List<int>>();
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        for (int i = 1; i < lines.Length; i++)
        {
            var parts = lines[i].Split(' ', ',');
            if (parts.Length != 4
                || !int.TryParse(parts[0], System.Globalization.NumberStyles.Integer, ci, out int x1)
                || !int.TryParse(parts[1], System.Globalization.NumberStyles.Integer, ci, out int y1)
                || !int.TryParse(parts[2], System.Globalization.NumberStyles.Integer, ci, out int x2)
                || !int.TryParse(parts[3], System.Globalization.NumberStyles.Integer, ci, out int y2))
            {
                return false;
            }
            if (x1 != x2) continue; // horizontal edges carry no extra information for an even-odd row fill
            for (int y = Math.Min(y1, y2); y < Math.Max(y1, y2); y++)
            {
                if (!rows.TryGetValue(y, out var xs)) rows[y] = xs = new List<int>();
                xs.Add(x1);
            }
        }
        foreach (var (y, xs) in rows)
        {
            if ((uint)y >= (uint)height) continue;
            xs.Sort();
            for (int k = 0; k + 1 < xs.Count; k += 2)
            {
                int a = Math.Clamp(xs[k], 0, width), b = Math.Clamp(xs[k + 1], 0, width);
                if (b > a) mask._coverage.AsSpan(y * width + a, b - a).Fill(255);
            }
        }
        return true;
    }

    /// <summary>Nonzero outline segments in pixel-grid coordinates, for marching ants.</summary>
    public IReadOnlyList<(int X1, int Y1, int X2, int Y2)> OutlineSegments()
    {
        var b = GetBounds();
        if (b.IsEmpty) return Array.Empty<(int, int, int, int)>();

        var segments = new List<(int, int, int, int)>();
        for (int y = b.Y; y <= b.Bottom; y++)
        {
            for (int x = b.X; x < b.Right; x++)
            {
                bool above = y > 0 && this[x, y - 1] >= 128;
                bool below = y < Height && this[x, y] >= 128;
                if (above != below) segments.Add((x, y, x + 1, y));
            }
        }
        for (int x = b.X; x <= b.Right; x++)
        {
            for (int y = b.Y; y < b.Bottom; y++)
            {
                bool left = x > 0 && this[x - 1, y] >= 128;
                bool right = x < Width && this[x, y] >= 128;
                if (left != right) segments.Add((x, y, x, y + 1));
            }
        }
        return segments;
    }

    private const int Subsamples = 4;

    public static SelectionMask FromRectangle(int width, int height, RectI rect, SelectionRenderingQuality quality)
    {
        var mask = new SelectionMask(width, height);
        rect = rect.Intersect(RectI.Bounds(width, height));
        if (rect.IsEmpty) return mask;
        if (quality == SelectionRenderingQuality.Aliased)
        {
            for (int y = rect.Y; y < rect.Bottom; y++)
                Array.Fill(mask._coverage, (byte)255, y * width + rect.X, rect.Width);
            return mask;
        }
        // Analytic coverage of an axis-aligned rectangle in [0,1] pixel space.
        for (int y = rect.Y; y < rect.Bottom; y++)
        {
            double cy = Math.Min(1, Math.Min(y + 1, rect.Bottom) - Math.Max(y, rect.Y));
            for (int x = rect.X; x < rect.Right; x++)
            {
                double cx = Math.Min(1, Math.Min(x + 1, rect.Right) - Math.Max(x, rect.X));
                mask._coverage[y * width + x] = ByteMath.Clamp((int)Math.Round(cx * cy * 255));
            }
        }
        return mask;
    }

    public static SelectionMask FromEllipse(int width, int height, double cx, double cy, double rx, double ry, SelectionRenderingQuality quality)
    {
        var mask = new SelectionMask(width, height);
        if (rx <= 0 || ry <= 0) return mask;
        int minX = Math.Max(0, (int)Math.Floor(cx - rx));
        int maxX = Math.Min(width, (int)Math.Ceiling(cx + rx) + 1);
        int minY = Math.Max(0, (int)Math.Floor(cy - ry));
        int maxY = Math.Min(height, (int)Math.Ceiling(cy + ry) + 1);
        int n = quality == SelectionRenderingQuality.Aliased ? 1 : Subsamples;
        for (int y = minY; y < maxY; y++)
        {
            for (int x = minX; x < maxX; x++)
            {
                if (n == 1)
                {
                    double dx = (x + 0.5 - cx) / rx;
                    double dy = (y + 0.5 - cy) / ry;
                    mask._coverage[y * width + x] = (byte)(dx * dx + dy * dy <= 1 ? 255 : 0);
                }
                else
                {
                    int inside = 0;
                    for (int sy = 0; sy < n; sy++)
                    {
                        for (int sx = 0; sx < n; sx++)
                        {
                            double dx = (x + (sx + 0.5) / n - cx) / rx;
                            double dy = (y + (sy + 0.5) / n - cy) / ry;
                            if (dx * dx + dy * dy <= 1) inside++;
                        }
                    }
                    mask._coverage[y * width + x] = (byte)Math.Round(inside * 255.0 / (n * n));
                }
            }
        }
        return mask;
    }

    public static SelectionMask FromPolygon(int width, int height, IReadOnlyList<Vector2> points, SelectionRenderingQuality quality)
    {
        var mask = new SelectionMask(width, height);
        if (points.Count < 3) return mask;
        float minYf = float.MaxValue, maxYf = float.MinValue, minXf = float.MaxValue, maxXf = float.MinValue;
        foreach (var p in points)
        {
            minXf = Math.Min(minXf, p.X); maxXf = Math.Max(maxXf, p.X);
            minYf = Math.Min(minYf, p.Y); maxYf = Math.Max(maxYf, p.Y);
        }
        int minX = Math.Max(0, (int)Math.Floor(minXf));
        int maxX = Math.Min(width, (int)Math.Ceiling(maxXf) + 1);
        int minY = Math.Max(0, (int)Math.Floor(minYf));
        int maxY = Math.Min(height, (int)Math.Ceiling(maxYf) + 1);
        int n = quality == SelectionRenderingQuality.Aliased ? 1 : Subsamples;
        if (maxX <= minX || maxY <= minY) return mask;

        // Scanline even-odd fill. For each subsample row the edge crossings are computed once (with exactly the
        // float expression PointInPolygon uses) and the samples are swept left to right, so the result is
        // identical to testing every sample against every edge, at O(samples + edges) per row instead of
        // O(samples × edges). The shape tool rasterises on every pointer move, which made the old way stutter.
        int span = maxX - minX;
        var counts = new int[span];
        var xs = new List<float>(16);
        int count = points.Count;
        for (int y = minY; y < maxY; y++)
        {
            Array.Clear(counts);
            for (int sy = 0; sy < n; sy++)
            {
                float py = (float)(y + (sy + 0.5) / n);
                xs.Clear();
                for (int i = 0, j = count - 1; i < count; j = i++)
                {
                    var pi = points[i];
                    var pj = points[j];
                    if ((pi.Y > py) != (pj.Y > py)) xs.Add((pj.X - pi.X) * (py - pi.Y) / (pj.Y - pi.Y) + pi.X);
                }
                if (xs.Count == 0) continue;
                xs.Sort();
                int total = xs.Count;
                int k = 0; // crossings with value <= px
                for (int x = minX; x < maxX; x++)
                {
                    for (int sx = 0; sx < n; sx++)
                    {
                        float px = (float)(x + (sx + 0.5) / n);
                        while (k < total && xs[k] <= px) k++;
                        if (((total - k) & 1) == 1) counts[x - minX]++;
                    }
                }
            }
            int row = y * width;
            for (int i = 0; i < span; i++)
            {
                if (counts[i] > 0) mask._coverage[row + minX + i] = (byte)Math.Round(counts[i] * 255.0 / (n * n));
            }
        }
        return mask;
    }

    public static SelectionMask FromPolygon(int width, int height, IReadOnlyList<(double X, double Y)> points, SelectionRenderingQuality quality)
        => FromPolygon(width, height, points.Select(p => new Vector2((float)p.X, (float)p.Y)).ToList(), quality);

    /// <summary>
    /// Magic-wand selection. Tolerance is 0..100 mapped to a Euclidean distance in premultiplied or straight
    /// BGRA space.
    /// </summary>
    public static SelectionMask FromFlood(Surface surface, int seedX, int seedY, int tolerance, FloodMode floodMode,
        ToleranceAlphaMode alphaMode = ToleranceAlphaMode.Premultiplied, SelectionRenderingQuality quality = SelectionRenderingQuality.HighQualityAntialiased,
        Func<int, int, bool>? include = null)
        => FromFloodCore(surface, seedX, seedY, tolerance, floodMode, alphaMode, null, include, out _);

    /// <summary>Flood-fill selection with an optional mask constraint, returning the tight modified bounds.</summary>
    public static SelectionMask FromFlood(Surface surface, int seedX, int seedY, int tolerance, FloodMode floodMode,
        ToleranceAlphaMode alphaMode, SelectionRenderingQuality quality, SelectionMask? constraint, out RectI bounds)
        => FromFloodCore(surface, seedX, seedY, tolerance, floodMode, alphaMode, constraint, null, out bounds);

    private static SelectionMask FromFloodCore(
        Surface surface,
        int seedX,
        int seedY,
        int tolerance,
        FloodMode floodMode,
        ToleranceAlphaMode alphaMode,
        SelectionMask? constraint,
        Func<int, int, bool>? include,
        out RectI bounds)
    {
        int w = surface.Width;
        int h = surface.Height;
        var mask = new SelectionMask(w, h);
        bounds = RectI.Empty;
        if ((uint)seedX >= (uint)w || (uint)seedY >= (uint)h) return mask;

        var pixels = surface.Pixels;
        var cov = mask._coverage;
        byte[]? constraintCov = constraint is { Width: var cw, Height: var ch } && cw == w && ch == h
            ? constraint._coverage
            : null;

        int seedIdx = seedY * w + seedX;
        var matcher = new FloodMatcher(pixels[seedIdx], tolerance, alphaMode, constraintCov, include);

        if (floodMode == FloodMode.Global)
        {
            if (include is null && w * h >= 65536)
            {
                int globalMinX = w, globalMinY = h, globalMaxX = -1, globalMaxY = -1;
                object sync = new();
                Parallel.For(0, h,
                    () => (MinX: w, MinY: h, MaxX: -1, MaxY: -1),
                    (y, _, acc) =>
                    {
                        int row = y * w;
                        for (int x = 0; x < w; x++)
                        {
                            int idx = row + x;
                            if (!matcher.MatchesGlobal(pixels, idx, x, y)) continue;
                            cov[idx] = 255;
                            if (x < acc.MinX) acc.MinX = x;
                            if (x > acc.MaxX) acc.MaxX = x;
                            if (y < acc.MinY) acc.MinY = y;
                            if (y > acc.MaxY) acc.MaxY = y;
                        }
                        return acc;
                    },
                    acc =>
                    {
                        if (acc.MaxX < 0) return;
                        lock (sync)
                        {
                            if (acc.MinX < globalMinX) globalMinX = acc.MinX;
                            if (acc.MaxX > globalMaxX) globalMaxX = acc.MaxX;
                            if (acc.MinY < globalMinY) globalMinY = acc.MinY;
                            if (acc.MaxY > globalMaxY) globalMaxY = acc.MaxY;
                        }
                    });
                if (globalMaxX >= 0) bounds = RectI.FromLtrb(globalMinX, globalMinY, globalMaxX + 1, globalMaxY + 1);
                return mask;
            }

            int gMinX = w, gMinY = h, gMaxX = -1, gMaxY = -1;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    int idx = row + x;
                    if (!matcher.MatchesGlobal(pixels, idx, x, y)) continue;
                    cov[idx] = 255;
                    if (x < gMinX) gMinX = x;
                    if (x > gMaxX) gMaxX = x;
                    if (y < gMinY) gMinY = y;
                    if (y > gMaxY) gMaxY = y;
                }
            }
            if (gMaxX >= 0) bounds = RectI.FromLtrb(gMinX, gMinY, gMaxX + 1, gMaxY + 1);
            return mask;
        }

        if (!matcher.CanFill(pixels, cov, seedIdx, seedX, seedY)) return mask;

        var stack = new int[4096];
        int sp = 0;
        stack[sp++] = seedIdx;
        int minX = seedX, maxX = seedX, minY = seedY, maxY = seedY;

        while (sp > 0)
        {
            int cur = stack[--sp];
            if (cov[cur] != 0) continue;
            int y = cur / w;
            int x = cur - y * w;
            int row = y * w;

            int lx = x;
            while (lx > 0 && matcher.CanFill(pixels, cov, row + lx - 1, lx - 1, y)) lx--;

            int rx = x;
            while (rx < w - 1 && matcher.CanFill(pixels, cov, row + rx + 1, rx + 1, y)) rx++;

            cov.AsSpan(row + lx, rx - lx + 1).Fill(255);
            if (lx < minX) minX = lx;
            if (rx > maxX) maxX = rx;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;

            if (y > 0) ScanNeighborRow(pixels, cov, in matcher, row - w, y - 1, lx, rx, ref stack, ref sp);
            if (y < h - 1) ScanNeighborRow(pixels, cov, in matcher, row + w, y + 1, lx, rx, ref stack, ref sp);
        }

        bounds = RectI.FromLtrb(minX, minY, maxX + 1, maxY + 1);
        return mask;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ScanNeighborRow(
        ColorBgra[] pixels,
        byte[] cov,
        in FloodMatcher matcher,
        int rowOffset,
        int y,
        int lx,
        int rx,
        ref int[] stack,
        ref int sp)
    {
        bool inSpan = false;
        for (int xx = lx; xx <= rx; xx++)
        {
            int idx = rowOffset + xx;
            bool ok = matcher.CanFill(pixels, cov, idx, xx, y);
            if (!inSpan && ok)
            {
                if (sp == stack.Length) Array.Resize(ref stack, stack.Length * 2);
                stack[sp++] = idx;
                inSpan = true;
            }
            else if (inSpan && !ok)
            {
                inSpan = false;
            }
        }
    }

    private readonly struct FloodMatcher
    {
        private readonly uint _seedPacked;
        private readonly int _sb;
        private readonly int _sg;
        private readonly int _sr;
        private readonly int _sa;
        private readonly int _tol;
        private readonly int _tolSqSafe;
        private readonly double _threshold;
        private readonly bool _premultiply;
        private readonly byte[]? _constraint;
        private readonly Func<int, int, bool>? _include;

        private const double MaxRgbaDistance = 510.0;

        public FloodMatcher(ColorBgra seed, int tolerance, ToleranceAlphaMode alphaMode, byte[]? constraint, Func<int, int, bool>? include)
        {
            _seedPacked = seed.ToUInt32();
            _premultiply = alphaMode == ToleranceAlphaMode.Premultiplied;
            var seedP = _premultiply ? PremultiplyColor(seed) : seed;
            _sb = seedP.B;
            _sg = seedP.G;
            _sr = seedP.R;
            _sa = seedP.A;
            _tol = Math.Clamp(tolerance, 0, 100);
            // Quadratic response over the full RGBA distance range (√(4·255²) = 510): low settings stay
            // fine-grained and 50% ≈ 128 units, instead of a linear map where 50% matched half the colour space
            // and the wand leaked through anti-aliased edges into unrelated regions.
            double t = _tol / 100.0;
            _threshold = t * t * MaxRgbaDistance;
            double thresholdSq = _threshold * _threshold;
            _tolSqSafe = _tol <= 0 ? 0 : Math.Max(0, (int)Math.Floor(thresholdSq) - 1);
            _constraint = constraint;
            _include = include;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool CanFill(ColorBgra[] pixels, byte[] cov, int idx, int x, int y)
            => cov[idx] == 0 && MatchesGlobal(pixels, idx, x, y);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MatchesGlobal(ColorBgra[] pixels, int idx, int x, int y)
        {
            if (_constraint is not null && _constraint[idx] == 0) return false;
            if (!MatchesColor(pixels[idx])) return false;
            return _include is null || _include(x, y);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool MatchesColor(ColorBgra c)
        {
            if (c.ToUInt32() == _seedPacked) return true;
            var p = _premultiply ? PremultiplyColor(c) : c;
            int db = p.B - _sb, dg = p.G - _sg, dr = p.R - _sr, da = p.A - _sa;
            int d2 = db * db + dg * dg + dr * dr + da * da;
            if (_tol <= 0) return d2 == 0;
            if (d2 <= _tolSqSafe) return true;
            if (d2 > _tolSqSafe + 2) return false;
            return Math.Sqrt(d2) <= _threshold;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ColorBgra PremultiplyColor(ColorBgra c)
        {
            if (c.A == 255) return c;
            if (c.A == 0) return ColorBgra.Zero;
            return new ColorBgra(
                ByteMath.FastScale(c.B, c.A),
                ByteMath.FastScale(c.G, c.A),
                ByteMath.FastScale(c.R, c.A),
                c.A);
        }
    }

    /// <summary>Build a mask from an arbitrary per-pixel predicate (used by tests and colour-range ops).</summary>
    public static SelectionMask FromPredicate(int width, int height, Func<int, int, byte> predicate)
    {
        var mask = new SelectionMask(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                mask._coverage[y * width + x] = predicate(x, y);
        return mask;
    }
}
