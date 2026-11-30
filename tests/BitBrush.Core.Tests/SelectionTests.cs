using BitBrush.Core;
using Xunit;

namespace BitBrush.Core.Tests;

public sealed class SelectionTests
{
    [Fact]
    public void Rectangle_UnionAndIntersect()
    {
        var a = SelectionMask.FromRectangle(10, 10, new RectI(0, 0, 5, 5), SelectionRenderingQuality.Aliased);
        var b = SelectionMask.FromRectangle(10, 10, new RectI(3, 3, 5, 5), SelectionRenderingQuality.Aliased);
        var union = a.Combine(b, SelectionCombineMode.Union);
        Assert.Equal(255, union[3, 3]);
        Assert.Equal(255, union[1, 1]);
        Assert.Equal(255, union[7, 7]);
        var intersect = a.Combine(b, SelectionCombineMode.Intersect);
        Assert.Equal(255, intersect[4, 4]);
        Assert.Equal(0, intersect[1, 1]);
        Assert.Equal(0, intersect[8, 8]);
    }

    [Fact]
    public void Invert_FlipsCoverage()
    {
        var a = SelectionMask.FromRectangle(4, 4, new RectI(1, 1, 2, 2), SelectionRenderingQuality.Aliased);
        var inverted = a.Invert();
        Assert.Equal(0, inverted[1, 1]);
        Assert.Equal(255, inverted[0, 0]);
    }

    [Fact]
    public void OutlineSegments_ProduceClosedRectangle()
    {
        var a = SelectionMask.FromRectangle(4, 4, new RectI(1, 1, 2, 2), SelectionRenderingQuality.Aliased);
        var segments = a.OutlineSegments();
        Assert.Equal(8, segments.Count);
    }

    [Fact]
    public void FloodFill_RespectsTolerance()
    {
        using var surface = new Surface(4, 1);
        surface[0, 0] = new ColorBgra(0, 0, 0, 255);
        surface[1, 0] = new ColorBgra(0, 0, 0, 255);
        surface[2, 0] = new ColorBgra(255, 255, 255, 255);
        surface[3, 0] = new ColorBgra(0, 0, 0, 255);
        var local = SelectionMask.FromFlood(surface, 0, 0, 0, FloodMode.Local);
        Assert.Equal(255, local[0, 0]);
        Assert.Equal(255, local[1, 0]);
        Assert.Equal(0, local[2, 0]);
        Assert.Equal(0, local[3, 0]);
        var global = SelectionMask.FromFlood(surface, 0, 0, 0, FloodMode.Global);
        Assert.Equal(255, global[3, 0]);
    }

    [Fact]
    public void FloodFill_DefaultToleranceDoesNotLeakIntoDistantColors()
    {
        // Seed dark brown; a mid brown ~100 units away should join at 50%, a light tan ~250 away should not.
        using var surface = new Surface(3, 1);
        surface[0, 0] = ColorBgra.FromArgb(255, 80, 40, 20);
        surface[1, 0] = ColorBgra.FromArgb(255, 140, 100, 60);
        surface[2, 0] = ColorBgra.FromArgb(255, 220, 175, 130);
        var mask = SelectionMask.FromFlood(surface, 0, 0, 50, FloodMode.Local);
        Assert.Equal(255, mask[0, 0]);
        Assert.Equal(255, mask[1, 0]);
        Assert.Equal(0, mask[2, 0]);

        var full = SelectionMask.FromFlood(surface, 0, 0, 100, FloodMode.Local);
        Assert.Equal(255, full[2, 0]);
    }

    [Fact]
    public void FloodFill_ScanlineHandlesUShapedOverhangsAndBounds()
    {
        using var surface = new Surface(6, 5);
        for (int i = 0; i < surface.Pixels.Length; i++) surface.Pixels[i] = ColorBgra.White;
        // Draw an internal wall blocking col 2 on rows 1..3 so left side only connects via row 0
        surface[2, 1] = ColorBgra.Black;
        surface[2, 2] = ColorBgra.Black;
        surface[2, 3] = ColorBgra.Black;
        // Seal row 4 from col 2..5
        for (int x = 2; x < 6; x++) surface[x, 4] = ColorBgra.Black;
        surface[1, 4] = ColorBgra.Black;
        surface[0, 4] = ColorBgra.Black;

        var constraint = SelectionMask.FromRectangle(6, 5, new RectI(0, 0, 5, 4), SelectionRenderingQuality.Aliased);
        var mask = SelectionMask.FromFlood(surface, 3, 2, 0, FloodMode.Local,
            ToleranceAlphaMode.Premultiplied, SelectionRenderingQuality.Aliased, constraint, out var bounds);

        Assert.Equal(255, mask[0, 3]);
        Assert.Equal(255, mask[4, 3]);
        Assert.Equal(0, mask[5, 0]);
        Assert.Equal(0, mask[2, 2]);
        Assert.Equal(new RectI(0, 0, 5, 4), bounds);
    }

    [Fact]
    public void FloodFill_GlobalParallelLargeSurfaceMatchesColorAndBounds()
    {
        using var surface = new Surface(260, 260);
        for (int i = 0; i < surface.Pixels.Length; i++) surface.Pixels[i] = ColorBgra.Black;
        surface[10, 10] = ColorBgra.White;
        surface[240, 220] = ColorBgra.White;

        var mask = SelectionMask.FromFlood(surface, 10, 10, 0, FloodMode.Global,
            ToleranceAlphaMode.Premultiplied, SelectionRenderingQuality.Aliased, null, out var bounds);

        Assert.Equal(255, mask[10, 10]);
        Assert.Equal(255, mask[240, 220]);
        Assert.Equal(0, mask[0, 0]);
        Assert.Equal(RectI.FromLtrb(10, 10, 241, 221), bounds);
    }

    [Fact]
    public void Resampler_NearestKeepsExactColors()
    {
        using var source = new Surface(2, 2);
        source[0, 0] = new ColorBgra(10, 20, 30, 255);
        source[1, 1] = new ColorBgra(40, 50, 60, 255);
        using var result = Resampler.Resample(source, 4, 4, ResamplingAlgorithm.NearestNeighbor);
        Assert.Equal(source[0, 0], result[0, 0]);
        Assert.Equal(source[1, 1], result[3, 3]);
    }

    [Fact]
    public void Resampler_SuperSamplingPreservesColors()
    {
        var color = new ColorBgra(200, 110, 25, 255);
        using var source = new Surface(4, 4, color);
        using var result = Resampler.Resample(source, 2, 2, ResamplingAlgorithm.SuperSampling);
        Assert.Equal(color, result[0, 0]);
        Assert.Equal(color, result[1, 1]);
    }

    [Fact]
    public void Resampler_EveryAlgorithmPreservesColorsBothWays()
    {
        // The separable filters once kept 0..255 sums but clamped to 0..1, turning every resized image white.
        var color = new ColorBgra(200, 110, 25, 255);
        var translucent = new ColorBgra(40, 90, 160, 128);
        foreach (var algorithm in Enum.GetValues<ResamplingAlgorithm>())
        {
            foreach (var (w, h) in new[] { (37, 23), (300, 210) })
            {
                foreach (var c in new[] { color, translucent })
                {
                    using var source = new Surface(120, 80, c);
                    using var result = Resampler.Resample(source, w, h, algorithm);
                    foreach (var (x, y) in new[] { (0, 0), (w / 2, h / 2), (w - 1, h - 1) })
                    {
                        var p = result[x, y];
                        Assert.True(Math.Abs(p.B - c.B) <= 1 && Math.Abs(p.G - c.G) <= 1 && Math.Abs(p.R - c.R) <= 1 && Math.Abs(p.A - c.A) <= 1,
                            $"{algorithm} {w}x{h}: expected {c}, got {p}");
                    }
                }
            }
        }
    }

    [Fact]
    public void FromPolygon_ScanlineMatchesPerSamplePointInPolygon()
    {
        // The scanline rasteriser must reproduce the per-sample even-odd test bit for bit, including concave
        // and self-intersecting outlines and vertices that sit exactly on sample rows.
        var shapes = new[]
        {
            new[] { new System.Numerics.Vector2(3.2f, 1.1f), new(27.7f, 4.5f), new(15.0f, 25.0f) },
            new[] { new System.Numerics.Vector2(2f, 2f), new(28f, 2f), new(15f, 14f), new(28f, 28f), new(2f, 28f) },
            new[] { new System.Numerics.Vector2(4f, 4f), new(26f, 26f), new(26f, 4f), new(4f, 26f) },
            new[] { new System.Numerics.Vector2(5.125f, 5.375f), new(20.625f, 5.375f), new(20.625f, 17.875f), new(5.125f, 17.875f) },
        };
        foreach (var quality in new[] { SelectionRenderingQuality.Aliased, SelectionRenderingQuality.HighQualityAntialiased })
        {
            foreach (var poly in shapes)
            {
                var mask = SelectionMask.FromPolygon(32, 32, poly, quality);
                int n = quality == SelectionRenderingQuality.Aliased ? 1 : 4;
                for (int y = 0; y < 32; y++)
                {
                    for (int x = 0; x < 32; x++)
                    {
                        int inside = 0;
                        for (int sy = 0; sy < n; sy++)
                            for (int sx = 0; sx < n; sx++)
                                if (Inside(poly, (float)(x + (sx + 0.5) / n), (float)(y + (sy + 0.5) / n))) inside++;
                        Assert.Equal((byte)Math.Round(inside * 255.0 / (n * n)), mask[x, y]);
                    }
                }
            }
        }

        static bool Inside(System.Numerics.Vector2[] p, float x, float y)
        {
            bool inside = false;
            for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
            {
                if ((p[i].Y > y) != (p[j].Y > y) && x < (p[j].X - p[i].X) * (y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X) inside = !inside;
            }
            return inside;
        }
    }

    [Fact]
    public void Bounds_CacheIsInvalidatedByWrites()
    {
        var mask = SelectionMask.EmptyFor(20, 10);
        Assert.True(mask.IsEmpty);
        mask[3, 4] = 200;
        Assert.Equal(new RectI(3, 4, 1, 1), mask.GetBounds());
        mask[17, 8] = 1;
        Assert.Equal(RectI.FromLtrb(3, 4, 18, 9), mask.GetBounds());
        mask[3, 4] = 0;
        mask[17, 8] = 0;
        Assert.True(mask.IsEmpty);
    }

    [Fact]
    public void Translate_CarriesBoundsAndOutlineWhenNothingIsClipped()
    {
        var mask = SelectionMask.FromEllipse(40, 30, 12, 10, 6, 5, SelectionRenderingQuality.HighQualityAntialiased);
        var runs = mask.OutlineRuns();
        var moved = mask.Translate(9, 7);
        var fresh = SelectionMask.FromPredicate(40, 30, (x, y) => mask[x - 9, y - 7]);
        Assert.Equal(fresh.GetBounds(), moved.GetBounds());
        Assert.Equal(fresh.OutlineRuns().OrderBy(r => r).ToArray(), moved.OutlineRuns().OrderBy(r => r).ToArray());
        Assert.Equal(runs.Count, moved.OutlineRuns().Count);

        // Pushed partly off the canvas: the caches must be rebuilt from the clipped pixels.
        var clipped = mask.Translate(30, 0);
        var clippedFresh = SelectionMask.FromPredicate(40, 30, (x, y) => mask[x - 30, y]);
        Assert.Equal(clippedFresh.GetBounds(), clipped.GetBounds());
        Assert.Equal(clippedFresh.OutlineRuns().OrderBy(r => r).ToArray(), clipped.OutlineRuns().OrderBy(r => r).ToArray());
    }

    [Fact]
    public void OutlineRuns_CoverTheSameEdgesAsUnitSegments()
    {
        var mask = SelectionMask.FromEllipse(30, 30, 15, 15, 9, 6, SelectionRenderingQuality.Aliased);
        var units = new HashSet<(int, int, int, int)>(mask.OutlineSegments());
        var expanded = new HashSet<(int, int, int, int)>();
        foreach (var (x1, y1, x2, y2) in mask.OutlineRuns())
        {
            if (y1 == y2) for (int x = x1; x < x2; x++) expanded.Add((x, y1, x + 1, y1));
            else for (int y = y1; y < y2; y++) expanded.Add((x1, y, x1, y + 1));
        }
        Assert.Equal(units, expanded);
        Assert.True(mask.OutlineRuns().Count < units.Count);
    }

    [Fact]
    public void OutlineText_RoundTripsThresholdedSelection()
    {
        var ellipse = SelectionMask.FromEllipse(40, 30, 18, 14, 11, 9, SelectionRenderingQuality.HighQualityAntialiased);
        var donut = ellipse.Combine(SelectionMask.FromRectangle(40, 30, new RectI(15, 12, 6, 4), SelectionRenderingQuality.Aliased), SelectionCombineMode.Exclude);
        Assert.True(SelectionMask.TryParseOutlineText(donut.ToOutlineText(), 40, 30, out var parsed));
        for (int y = 0; y < 30; y++)
            for (int x = 0; x < 40; x++)
                Assert.Equal(donut[x, y] >= 128 ? 255 : 0, parsed[x, y]);
        Assert.False(SelectionMask.TryParseOutlineText("hello", 40, 30, out _));
    }
}
