using BitBrush.Core;

namespace BitBrush.Imaging;

public sealed class PixelateEffect : EffectBase
{
    public PixelateEffect()
    {
        Add(EffectProperty.Int("CellSize", "Cell size", 2, 1, 256, "pixels"));
        Add(EffectProperty.Point("Anchor", "Anchor", 0, 0, PointSpace.Free));
        Add(EffectProperty.Enum("ScaleDownMode", "Scale Down", 0, "Average", "Median", "Dominant"));
        Add(EffectProperty.Enum("ScaleUpMode", "Scale Up", 0, "Nearest", "Bilinear"));
    }

    public override string Id => "pixelate";
    public override string Name => "Pixelate";
    public override string Category => "Stylize";
    public override string Description => "Turns the picture into large square cells.";

    public override void Render(EffectRenderRequest r)
    {
        int cell = Math.Max(1, r.Config.GetInt("CellSize"));
        var p = r.Config.GetPoint("Anchor");
        int w = r.Source.Width, h = r.Source.Height;
        // Anchor shifts the grid by a fraction of a cell.
        int ox = (int)Math.Round((p.X - Math.Floor(p.X)) * cell), oy = (int)Math.Round((p.Y - Math.Floor(p.Y)) * cell);
        int downMode = r.Config.GetInt("ScaleDownMode");
        bool bilinear = r.Config.GetInt("ScaleUpMode") == 1;
        int cols = (w + ox + cell - 1) / cell + 1, rows = (h + oy + cell - 1) / cell + 1;
        var cells = new ColorBgra[cols * rows];
        Parallel.For(0, rows, new ParallelOptions { CancellationToken = r.CancellationToken }, gy =>
        {
            var samples = new List<ColorBgra>(cell * cell);
            for (int gx = 0; gx < cols; gx++)
            {
                int x0 = gx * cell - ox, y0 = gy * cell - oy;
                samples.Clear();
                for (int y = Math.Max(0, y0); y < Math.Min(h, y0 + cell); y++)
                    for (int x = Math.Max(0, x0); x < Math.Min(w, x0 + cell); x++)
                        samples.Add(r.Source[x, y]);
                cells[gy * cols + gx] = samples.Count == 0 ? ColorBgra.Transparent : downMode switch
                {
                    1 => MedianColor(samples),
                    2 => DominantColor(samples),
                    _ => Average(samples),
                };
            }
        });
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                if (!bilinear)
                {
                    r.Destination[x, y] = cells[((y + oy) / cell) * cols + (x + ox) / cell];
                    continue;
                }
                // Interpolate between cell centres.
                double fx = (x + ox + 0.5) / cell - 0.5, fy = (y + oy + 0.5) / cell - 0.5;
                int cx0 = Math.Clamp((int)Math.Floor(fx), 0, cols - 1), cy0 = Math.Clamp((int)Math.Floor(fy), 0, rows - 1);
                int cx1 = Math.Min(cols - 1, cx0 + 1), cy1 = Math.Min(rows - 1, cy0 + 1);
                double tx = Math.Clamp(fx - cx0, 0, 1), ty = Math.Clamp(fy - cy0, 0, 1);
                var top = ColorBgra.Lerp(cells[cy0 * cols + cx0], cells[cy0 * cols + cx1], tx);
                var bottom = ColorBgra.Lerp(cells[cy1 * cols + cx0], cells[cy1 * cols + cx1], tx);
                r.Destination[x, y] = ColorBgra.Lerp(top, bottom, ty);
            }
        });
        r.Progress?.Report(1);
    }

    private static ColorBgra Average(List<ColorBgra> samples)
    {
        double b = 0, g = 0, rr = 0, a = 0;
        foreach (var c in samples) { double aa = c.A / 255.0; b += c.B * aa; g += c.G * aa; rr += c.R * aa; a += aa; }
        int n = samples.Count;
        return EffectMath.ColorFromPremul(b / n, g / n, rr / n, a / n);
    }

    private static ColorBgra MedianColor(List<ColorBgra> samples)
    {
        samples.Sort((p, q) => EffectMath.Luminance(p).CompareTo(EffectMath.Luminance(q)));
        return samples[samples.Count / 2];
    }

    private static ColorBgra DominantColor(List<ColorBgra> samples)
    {
        // Most frequent colour after coarse (4-bit) quantisation; the representative is that bucket's average.
        var buckets = new Dictionary<int, (int N, double B, double G, double R, double A)>();
        foreach (var c in samples)
        {
            int key = (c.R >> 4) << 12 | (c.G >> 4) << 8 | (c.B >> 4) << 4 | (c.A >> 4);
            buckets.TryGetValue(key, out var e);
            double aa = c.A / 255.0;
            buckets[key] = (e.N + 1, e.B + c.B * aa, e.G + c.G * aa, e.R + c.R * aa, e.A + aa);
        }
        var best = buckets.Values.MaxBy(v => v.N);
        return EffectMath.ColorFromPremul(best.B / best.N, best.G / best.N, best.R / best.N, best.A / best.N);
    }
}

public sealed class MosaicEffect : EffectBase
{
    public MosaicEffect()
    {
        Add(EffectProperty.Enum("TileShape", "Tile Shape", 0, "Square", "Hexagon"));
        Add(EffectProperty.Enum("TileColorMode", "Tile Color", 0, "Average", "Random"));
        Add(EffectProperty.Int("TileSize", "Tile Size", 24, 4, 200, "pixels"));
        Add(EffectProperty.Point("Anchor", "Anchor", 0.5, 0.5));
        Add(EffectProperty.Int("GroutWidth", "Grout Width", 4, 0, 50, "pixels"));
        Add(EffectProperty.Color("GroutColor", "Grout Color", new ColorBgra(40, 40, 40, 255)));
        Add(EffectProperty.Int("BevelDepth", "Bevel", 20, 0, 100));
        Add(EffectProperty.Angle("LightAngle", "Light Angle", 135.0, 0, 360));
        Add(EffectProperty.Int("LightnessJitter", "Lightness Jitter", 15, 0, 100));
        Add(EffectProperty.Int("PositionJitter", "Position Jitter", 10, 0, 50));
        Add(EffectProperty.Action("Seed", "Randomize"));
    }

    public override string Id => "mosaic";
    public override string Name => "Mosaic";
    public override string Category => "Stylize";
    public override string Description => "Rebuilds the picture from square or hexagonal tiles separated by grout lines.";

    public override void Render(EffectRenderRequest r)
    {
        int size = Math.Max(4, r.Config.GetInt("TileSize"));
        bool hex = r.Config.GetInt("TileShape") == 1;
        bool randomColor = r.Config.GetInt("TileColorMode") == 1;
        double grout = r.Config.GetInt("GroutWidth");
        var groutColor = r.Config.GetColor("GroutColor");
        double bevel = r.Config.GetInt("BevelDepth") / 100.0;
        double light = r.Config.GetDouble("LightAngle") * Math.PI / 180;
        double lx = Math.Cos(light), ly = -Math.Sin(light);
        double jitter = r.Config.GetInt("LightnessJitter") / 100.0;
        double posJitter = r.Config.GetInt("PositionJitter") / 100.0;
        int seed = r.Config.GetInt("Seed");
        var anchor = r.Config.GetPoint("Anchor");
        int w = r.Source.Width, h = r.Source.Height;
        double ax = anchor.X * w, ay = anchor.Y * h;

        // Tile lookup: which tile a point belongs to, and the point's offset from that tile's centre in units of
        // the tile's half-size (so |u|,|v| reach 1 at the tile edge), plus its distance to the nearest edge.
        (long Key, double U, double V, double EdgeDist) Locate(double x, double y)
        {
            double px = x - ax, py = y - ay;
            if (!hex)
            {
                double gx = Math.Floor(px / size), gy = Math.Floor(py / size);
                double u = (px - (gx + 0.5) * size) / (size / 2.0), v = (py - (gy + 0.5) * size) / (size / 2.0);
                double edge = (1 - Math.Max(Math.Abs(u), Math.Abs(v))) * size / 2.0;
                return (((long)gx << 32) ^ (uint)(int)gy, u, v, edge);
            }
            // Pointy hexagons, circumradius R.
            double R = size / Math.Sqrt(3);
            double qf = (Math.Sqrt(3) / 3 * px - 1.0 / 3 * py) / R, rf = (2.0 / 3 * py) / R;
            double sf = -qf - rf;
            double q = Math.Round(qf), rr = Math.Round(rf), s2 = Math.Round(sf);
            double dq = Math.Abs(q - qf), dr = Math.Abs(rr - rf), ds = Math.Abs(s2 - sf);
            if (dq > dr && dq > ds) q = -rr - s2; else if (dr > ds) rr = -q - s2;
            double cxh = R * Math.Sqrt(3) * (q + rr / 2), cyh = R * 1.5 * rr;
            double ux = (px - cxh) / (size / 2.0), vy = (py - cyh) / (size / 2.0);
            // Distance to the hexagon edge (inradius = size/2) along the worst of the three edge normals.
            double m = 0;
            for (int k = 0; k < 3; k++)
            {
                double ang = Math.PI / 6 + k * Math.PI / 3;
                m = Math.Max(m, Math.Abs(ux * Math.Cos(ang) + vy * Math.Sin(ang)));
            }
            return (((long)q << 32) ^ (uint)(int)rr, ux, vy, (1 - m) * size / 2.0);
        }

        // Average colour of each tile, gathered in one pass.
        var sums = new Dictionary<long, (double B, double G, double R, double A, int N)>();
        for (int y = 0; y < h; y++)
        {
            r.CancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < w; x++)
            {
                var key = Locate(x + 0.5, y + 0.5).Key;
                var c = r.Source[x, y];
                double a = c.A / 255.0;
                sums.TryGetValue(key, out var e);
                sums[key] = (e.B + c.B * a, e.G + c.G * a, e.R + c.R * a, e.A + a, e.N + 1);
            }
        }
        var colors = new Dictionary<long, ColorBgra>(sums.Count);
        foreach (var (key, e) in sums)
        {
            int kx = (int)(key >> 32), ky = (int)(key & 0xffffffff);
            ColorBgra fill = randomColor
                ? new ColorBgra((byte)(PixelNoise.Hash(kx, ky, seed + 7) * 255), (byte)(PixelNoise.Hash(kx, ky, seed + 8) * 255), (byte)(PixelNoise.Hash(kx, ky, seed + 9) * 255), 255)
                : EffectMath.ColorFromPremul(e.B / e.N, e.G / e.N, e.R / e.N, e.A / e.N);
            double lj = 1 + (PixelNoise.Hash(kx, ky, seed + 2) * 2 - 1) * jitter;
            colors[key] = new ColorBgra(ByteMath.Clamp(fill.B * lj), ByteMath.Clamp(fill.G * lj), ByteMath.Clamp(fill.R * lj), fill.A);
        }

        Parallel.For(0, h, new ParallelOptions { CancellationToken = r.CancellationToken }, y =>
        {
            for (int x = 0; x < w; x++)
            {
                var t = Locate(x + 0.5, y + 0.5);
                int kx = (int)(t.Key >> 32), ky = (int)(t.Key & 0xffffffff);
                // Position jitter shrinks/shifts the tile inside its cell, widening the grout on one side.
                double sx = (PixelNoise.Hash(kx, ky, seed) * 2 - 1) * posJitter;
                double sy = (PixelNoise.Hash(kx, ky, seed + 1) * 2 - 1) * posJitter;
                double edge = t.EdgeDist - Math.Abs(sx * t.U + sy * t.V) * size * 0.25;
                double groutCov = Math.Clamp(grout / 2.0 - edge + 0.5, 0, 1);
                var fill = colors[t.Key];
                if (bevel > 0)
                {
                    // Bevelled rim: within the bevel band the surface tilts towards the tile's edge.
                    double band = Math.Max(1, size * 0.25);
                    double rim = Math.Clamp(1 - (edge - grout / 2.0) / band, 0, 1);
                    double len = Math.Max(1e-6, Math.Sqrt(t.U * t.U + t.V * t.V));
                    double shade = rim * bevel * ((t.U / len) * lx + (t.V / len) * ly);
                    fill = shade >= 0
                        ? ColorBgra.Lerp(fill, new ColorBgra(255, 255, 255, fill.A), Math.Min(1, shade * 0.6))
                        : ColorBgra.Lerp(fill, new ColorBgra(0, 0, 0, fill.A), Math.Min(1, -shade * 0.6));
                }
                r.Destination[x, y] = groutCov <= 0 ? fill : ColorBgra.Lerp(fill, groutColor, groutCov);
            }
        });
        r.Progress?.Report(1);
    }
}

public sealed class CrystalizeEffect : EffectBase
{
    public CrystalizeEffect()
    {
        Add(EffectProperty.Int("Size", "Size", 8, 2, 250, "pixels"));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 5));
        Add(EffectProperty.Action("Seed", "Randomize"));
    }

    public override string Id => "crystalize";
    public override string Name => "Crystalize";
    public override string Category => "Stylize";
    public override string Description => "Breaks the picture into irregular crystal-shaped cells of flat colour.";

    public override void Render(EffectRenderRequest r)
    {
        int size = Math.Max(2, r.Config.GetInt("Size"));
        var cells = new VoronoiCells(r.Source.Width, r.Source.Height, size, r.Config.GetInt("Seed"));
        // Quality supersamples each pixel so cell borders are anti-aliased.
        int q = Math.Clamp(r.Config.GetInt("Quality"), 1, 5);
        Parallel.For(0, r.Source.Height, new ParallelOptions { CancellationToken = r.CancellationToken }, y =>
        {
            for (int x = 0; x < r.Source.Width; x++)
            {
                double b = 0, g = 0, rr = 0, a = 0;
                for (int j = 0; j < q; j++)
                    for (int i = 0; i < q; i++)
                    {
                        var (best, _, _) = cells.Nearest(x + (i + 0.5) / q, y + (j + 0.5) / q);
                        var pt = cells.Points[best];
                        var c = r.Source[(int)Math.Clamp(pt.X, 0, r.Source.Width - 1), (int)Math.Clamp(pt.Y, 0, r.Source.Height - 1)];
                        double ca = c.A / 255.0;
                        b += c.B * ca; g += c.G * ca; rr += c.R * ca; a += ca;
                    }
                int n = q * q;
                r.Destination[x, y] = EffectMath.ColorFromPremul(b / n, g / n, rr / n, a / n);
            }
        });
        r.Progress?.Report(1);
    }
}

/// <summary>Jittered-grid Voronoi cells shared by Crystalize and Stained Glass.</summary>
internal sealed class VoronoiCells
{
    private readonly int _size, _cols, _rows;
    public (double X, double Y)[] Points { get; }
    public int Count => Points.Length;

    public VoronoiCells(int width, int height, int size, int seed)
    {
        _size = size;
        _cols = (width + size - 1) / size;
        _rows = (height + size - 1) / size;
        Points = new (double, double)[_cols * _rows];
        for (int cy = 0; cy < _rows; cy++)
            for (int cx = 0; cx < _cols; cx++)
                Points[cy * _cols + cx] = (cx * size + size * (0.5 + (PixelNoise.Hash(cx, cy, seed) - 0.5) * 0.8),
                                           cy * size + size * (0.5 + (PixelNoise.Hash(cx, cy, seed + 1) - 0.5) * 0.8));
    }

    /// <summary>Nearest seed, plus the distances to the nearest and second-nearest seeds.</summary>
    public (int Index, double D1, double D2) Nearest(double x, double y)
    {
        int cx = Math.Clamp((int)(x / _size), 0, _cols - 1), cy = Math.Clamp((int)(y / _size), 0, _rows - 1);
        int best = 0;
        double d1 = double.MaxValue, d2 = double.MaxValue;
        for (int oy = -2; oy <= 2; oy++)
        {
            int gy = cy + oy;
            if ((uint)gy >= (uint)_rows) continue;
            for (int ox = -2; ox <= 2; ox++)
            {
                int gx = cx + ox;
                if ((uint)gx >= (uint)_cols) continue;
                int idx = gy * _cols + gx;
                double dx = Points[idx].X - x, dy = Points[idx].Y - y;
                double d = dx * dx + dy * dy;
                if (d < d1) { d2 = d1; d1 = d; best = idx; }
                else if (d < d2) d2 = d;
            }
        }
        return (best, Math.Sqrt(d1), Math.Sqrt(d2));
    }
}

public sealed class StainedGlassEffect : EffectBase
{
    public StainedGlassEffect()
    {
        Add(EffectProperty.Int("CellSize", "Cell Size", 20, 2, 250, "pixels"));
        Add(EffectProperty.Enum("CellColorMode", "Cell Color", 0, "Average", "Random"));
        Add(EffectProperty.Int("BorderWidth", "Border Width", 15, 0, 100));
        Add(EffectProperty.Int("BevelDepth", "Bevel", 50, 0, 100));
        Add(EffectProperty.Angle("LightAngle", "Light Angle", 135.0, 0, 360));
        Add(EffectProperty.Color("LeadColor", "Lead Color", ColorBgra.Black));
        Add(EffectProperty.Action("Seed", "Randomize"));
    }

    public override string Id => "stained-glass";
    public override string Name => "Stained Glass";
    public override string Category => "Stylize";
    public override string Description => "Breaks the picture into irregular glass cells with dark lead lines and bevelled edges.";

    public override void Render(EffectRenderRequest r)
    {
        int size = Math.Max(2, r.Config.GetInt("CellSize"));
        int seed = r.Config.GetInt("Seed");
        var lead = r.Config.GetColor("LeadColor");
        bool random = r.Config.GetInt("CellColorMode") == 1;
        double leadWidth = r.Config.GetInt("BorderWidth") / 100.0 * size * 0.5;
        double bevel = r.Config.GetInt("BevelDepth") / 100.0;
        double la = r.Config.GetDouble("LightAngle") * Math.PI / 180;
        double lx = Math.Cos(la), ly = -Math.Sin(la);
        int w = r.Source.Width, h = r.Source.Height;
        var cells = new VoronoiCells(w, h, size, seed);

        // Irregular (Voronoi) glass panes: average colour per pane, lead where two panes meet.
        var owner = new int[w * h];
        var sums = new double[cells.Count * 5];
        for (int y = 0; y < h; y++)
        {
            r.CancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < w; x++)
            {
                int idx = cells.Nearest(x + 0.5, y + 0.5).Index;
                owner[y * w + x] = idx;
                var c = r.Source[x, y];
                double a = c.A / 255.0;
                sums[idx * 5] += c.B * a; sums[idx * 5 + 1] += c.G * a; sums[idx * 5 + 2] += c.R * a; sums[idx * 5 + 3] += a; sums[idx * 5 + 4]++;
            }
        }
        var colors = new ColorBgra[cells.Count];
        for (int i = 0; i < colors.Length; i++)
        {
            double n = Math.Max(1, sums[i * 5 + 4]);
            colors[i] = random
                ? new ColorBgra((byte)(PixelNoise.Hash(i, 3, seed) * 255), (byte)(PixelNoise.Hash(i, 5, seed) * 255), (byte)(PixelNoise.Hash(i, 7, seed) * 255), 255)
                : EffectMath.ColorFromPremul(sums[i * 5] / n, sums[i * 5 + 1] / n, sums[i * 5 + 2] / n, sums[i * 5 + 3] / n);
        }
        Parallel.For(0, h, new ParallelOptions { CancellationToken = r.CancellationToken }, y =>
        {
            for (int x = 0; x < w; x++)
            {
                var (idx, d1, d2) = cells.Nearest(x + 0.5, y + 0.5);
                // Distance to the pane border is half the gap between the two nearest seeds' distances.
                double edge = (d2 - d1) * 0.5;
                var fill = colors[idx];
                if (bevel > 0)
                {
                    var pt = cells.Points[idx];
                    double dx = x + 0.5 - pt.X, dy = y + 0.5 - pt.Y;
                    double len = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
                    double rim = Math.Clamp(1 - (edge - leadWidth) / Math.Max(1, size * 0.3), 0, 1);
                    double shade = rim * bevel * (dx / len * lx + dy / len * ly);
                    fill = shade >= 0
                        ? ColorBgra.Lerp(fill, new ColorBgra(255, 255, 255, fill.A), Math.Min(1, shade * 0.5))
                        : ColorBgra.Lerp(fill, new ColorBgra(0, 0, 0, fill.A), Math.Min(1, -shade * 0.5));
                }
                double leadCov = leadWidth <= 0 ? 0 : Math.Clamp(leadWidth - edge + 0.5, 0, 1);
                r.Destination[x, y] = leadCov <= 0 ? fill : ColorBgra.Lerp(fill, lead, leadCov);
            }
        });
        r.Progress?.Report(1);
    }
}

public sealed class PointillismEffect : EffectBase
{
    public PointillismEffect()
    {
        Add(EffectProperty.Int("CellSize", "Cell Size", 12, 3, 64));
        Add(EffectProperty.Int("CellFill", "Cell Fill", 141, 10, 200));
        Add(EffectProperty.Int("ToneResponse", "Tone Response", 100, 0, 100));
        Add(EffectProperty.Int("PlacementJitter", "Placement Jitter", 100, 0, 100));
        Add(EffectProperty.Int("ColorJitter", "Color Jitter", 25, 0, 100));
        Add(EffectProperty.Color("BackgroundColor", "Background", ColorBgra.White));
        Add(EffectProperty.Action("Seed", "Randomize"));
    }

    public override string Id => "pointillism";
    public override string Name => "Pointillism";
    public override string Category => "Artistic";
    public override string Description => "Repaints the picture with dots of colour on a background, like a pointillist painting.";

    public override void Render(EffectRenderRequest r)
    {
        int cell = Math.Max(3, r.Config.GetInt("CellSize"));
        double fill = r.Config.GetInt("CellFill") / 100.0; // percent of the cell, >100 overlaps
        int jitter = r.Config.GetInt("PlacementJitter");
        int colorJitter = r.Config.GetInt("ColorJitter");
        double toneResponse = r.Config.GetInt("ToneResponse") / 100.0;
        int seed = r.Config.GetInt("Seed");
        var bg = r.Config.GetColor("BackgroundColor");
        var dst = r.Destination;
        dst.Fill(dst.Bounds, bg);
        for (int cy = 0; cy < r.Source.Height; cy += cell)
        {
            r.CancellationToken.ThrowIfCancellationRequested();
            for (int cx = 0; cx < r.Source.Width; cx += cell)
            {
                double h1 = PixelNoise.Hash(cx, cy, seed), h2 = PixelNoise.Hash(cx, cy, seed + 1), h3 = PixelNoise.Hash(cx, cy, seed + 2);
                // Dots sit on a jittered grid (cell centre ± up to half a cell at 100 % jitter) so overlapping
                // dots cover the canvas instead of leaving random gaps.
                int px = cx + cell / 2 + (int)((h1 - 0.5) * cell * jitter / 100.0);
                int py = cy + cell / 2 + (int)((h2 - 0.5) * cell * jitter / 100.0);
                var c = r.Source.GetPixel(Math.Clamp(px, 0, r.Source.Width - 1), Math.Clamp(py, 0, r.Source.Height - 1));
                double j = 1 + (h3 * 2 - 1) * colorJitter / 100.0;
                var col = new ColorBgra(ByteMath.Clamp(c.B * j), ByteMath.Clamp(c.G * j), ByteMath.Clamp(c.R * j), 255);
                // Tone response: darker source tones get bigger dots, lighter ones smaller (0 = uniform size).
                double tone = 1 - EffectMath.Luminance(c);
                double radius = cell * fill * 0.5 * (1 - toneResponse * 0.3 * (1 - tone));
                for (int y = (int)(py - radius); y <= py + radius; y++)
                    for (int x = (int)(px - radius); x <= px + radius; x++)
                    {
                        if ((uint)x >= (uint)dst.Width || (uint)y >= (uint)dst.Height) continue;
                        double dx = x - px, dy = y - py;
                        if (dx * dx + dy * dy > radius * radius) continue;
                        dst[x, y] = col;
                    }
            }
        }
        r.Progress?.Report(1);
    }
}

public sealed class OilPaintingEffect : EffectBase
{
    public OilPaintingEffect()
    {
        Add(EffectProperty.Int("BrushSize", "Brush Size", 10, 1, 50));
        Add(EffectProperty.Double("Granularity", "Coarseness", 0.2, 0.01, 1.0, 0.01));
    }

    public override string Id => "oil-painting";
    public override string Name => "Oil Painting";
    public override string Category => "Artistic";
    public override string Description => "Repaints the picture with thick brush strokes of flattened colour.";

    public override void Render(EffectRenderRequest r)
    {
        // Each pixel takes the average colour of the most common intensity level within its brush disc. The level
        // histogram slides along each row (remove the column leaving the disc, add the one entering), so cost is
        // O(brush) per pixel instead of O(brush²) with a fresh histogram per pixel.
        int brush = r.Config.GetInt("BrushSize");
        int levels = Math.Max(3, (int)(255 * r.Config.GetDouble("Granularity")));
        int W = r.Source.Width, H = r.Source.Height;
        var px = r.Source.Pixels;
        var bin = new int[px.Length];
        for (int i = 0; i < px.Length; i++) bin[i] = Math.Min(levels - 1, (int)(EffectMath.Luminance(px[i]) * (levels - 1)));
        var half = new int[2 * brush + 1];
        for (int dy = -brush; dy <= brush; dy++) half[dy + brush] = (int)Math.Floor(Math.Sqrt(brush * (double)brush - dy * dy));
        Parallel.For(0, H, new ParallelOptions { CancellationToken = r.CancellationToken }, y =>
        {
            var count = new int[levels];
            var sb = new double[levels]; var sg = new double[levels]; var sr = new double[levels];
            void Add(int x, int yy, int sign)
            {
                int i = yy * W + x;
                int k = bin[i];
                var c = px[i];
                count[k] += sign; sb[k] += sign * c.B; sg[k] += sign * c.G; sr[k] += sign * c.R;
            }
            for (int dy = -brush; dy <= brush; dy++)
            {
                int yy = Math.Clamp(y + dy, 0, H - 1);
                for (int dx = -half[dy + brush]; dx <= half[dy + brush]; dx++) Add(Math.Clamp(dx, 0, W - 1), yy, 1);
            }
            for (int x = 0; x < W; x++)
            {
                int best = 0;
                for (int k = 1; k < levels; k++) if (count[k] > count[best]) best = k;
                int n = count[best];
                r.Destination[x, y] = n == 0 ? px[y * W + x] : new ColorBgra(
                    (byte)(sb[best] / n), (byte)(sg[best] / n), (byte)(sr[best] / n), px[y * W + x].A);
                if (x + 1 < W)
                {
                    for (int dy = -brush; dy <= brush; dy++)
                    {
                        int yy = Math.Clamp(y + dy, 0, H - 1);
                        int hw = half[dy + brush];
                        Add(Math.Clamp(x - hw, 0, W - 1), yy, -1);
                        Add(Math.Clamp(x + 1 + hw, 0, W - 1), yy, 1);
                    }
                }
            }
        });
        r.Progress?.Report(1);
    }
}

public sealed class HalftoneEffect : EffectBase
{
    public HalftoneEffect()
    {
        Add(EffectProperty.Enum("Pattern", "Pattern", 0, "Dots", "Lines", "Cross"));
        Add(EffectProperty.Double("CellSize", "Cell Size", 8.0, 2.0, 200.0, 0.5));
        Add(EffectProperty.Angle("Angle", "Angle", 0.0, -180, 180));
        Add(EffectProperty.Bool("Monochrome", "Monochrome", false));
        Add(EffectProperty.Int("BlackGeneration", "Black Generation", 75, 0, 100).DisabledIf("Monochrome", true));
        Add(EffectProperty.Int("Softness", "Softness", 0, 0, 100));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
    }

    public override string Id => "halftone";
    public override string Name => "Halftone";
    public override string Category => "Artistic";
    public override string Description => "Reproduces the picture with printing-press dots, lines or crosses on angled CMYK screens.";

    public override void Render(EffectRenderRequest r)
    {
        int pattern = r.Config.GetInt("Pattern");
        double cell = Math.Max(2, r.Config.GetDouble("CellSize"));
        double baseAngle = r.Config.GetDouble("Angle");
        bool mono = r.Config.GetBool("Monochrome");
        double blackGen = r.Config.GetInt("BlackGeneration") / 100.0;
        double soft = Math.Max(0.02, r.Config.GetInt("Softness") / 100.0 * 0.35);
        int q = Math.Clamp(r.Config.GetInt("Quality"), 1, 4);
        // Classic print screen angles for C, M, Y, K, offset by the user angle.
        double[] screenDeg = { 15, 75, 0, 45 };
        var screens = screenDeg.Select(d => (Cos: Math.Cos((d + baseAngle) * Math.PI / 180), Sin: Math.Sin((d + baseAngle) * Math.PI / 180))).ToArray();

        // Ink coverage at a point for an ink amount (0..1) on a given screen.
        double Ink(double x, double y, double amount, int screen)
        {
            if (amount <= 0) return 0;
            var (ca, sa) = screens[screen];
            double rx = (x * ca - y * sa) / cell, ry = (x * sa + y * ca) / cell;
            double fx = rx - Math.Floor(rx) - 0.5, fy = ry - Math.Floor(ry) - 0.5;
            double dist, size;
            switch (pattern)
            {
                case 1: dist = Math.Abs(fy); size = amount * 0.5; break;                        // line thickness ∝ ink
                case 2: dist = Math.Min(Math.Abs(fx), Math.Abs(fy)); size = (1 - Math.Sqrt(1 - amount)) * 0.5; break;
                default: dist = Math.Sqrt(fx * fx + fy * fy); size = Math.Sqrt(amount / Math.PI); break; // dot area ∝ ink
            }
            return 1 - EffectMath.SmoothStep(size - soft, size + soft, dist);
        }

        MapPixels(r, (c, x, y) =>
        {
            double cyan = 0, mag = 0, yel = 0, key = 0;
            int n = q * q;
            // Ink amounts come from the pixel; coverage is supersampled q×q to anti-alias the screen.
            double R = c.R / 255.0, G = c.G / 255.0, B = c.B / 255.0;
            double C0 = 1 - R, M0 = 1 - G, Y0 = 1 - B;
            double K = mono ? 1 - EffectMath.Luminance(c) : Math.Min(C0, Math.Min(M0, Y0)) * blackGen;
            double denom = Math.Max(1e-6, 1 - K);
            double Ci = mono ? 0 : (C0 - K) / denom, Mi = mono ? 0 : (M0 - K) / denom, Yi = mono ? 0 : (Y0 - K) / denom;
            for (int j = 0; j < q; j++)
                for (int i = 0; i < q; i++)
                {
                    double sx = x + (i + 0.5) / q, sy = y + (j + 0.5) / q;
                    key += Ink(sx, sy, K, 3);
                    if (!mono) { cyan += Ink(sx, sy, Ci, 0); mag += Ink(sx, sy, Mi, 1); yel += Ink(sx, sy, Yi, 2); }
                }
            key /= n; cyan /= n; mag /= n; yel /= n;
            // Subtractive mix of the printed inks on white paper.
            double outR = (1 - cyan) * (1 - key), outG = (1 - mag) * (1 - key), outB = (1 - yel) * (1 - key);
            return ColorBgra.FromNormalized(outR, outG, outB, c.A);
        });
    }
}

public sealed class OrderedDitherEffect : EffectBase
{
    private static readonly int[][,] Matrices = { Bayer(1), Bayer(2), Bayer(3) };

    public OrderedDitherEffect()
    {
        Add(EffectProperty.Enum("Matrix", "Matrix", 1, "Bayer 2x2", "Bayer 4x4", "Bayer 8x8"));
        Add(EffectProperty.Action("Seed", "Randomize"));
        Add(EffectProperty.Int("Levels", "Levels", 4, 2, 32));
        Add(EffectProperty.Int("Strength", "Strength", 100, 0, 100));
    }

    public override string Id => "ordered-dither";
    public override string Name => "Ordered Dither";
    public override string Category => "Color";
    public override string Description => "Reduces the colour levels with a regular Bayer dither pattern.";

    public override void Render(EffectRenderRequest r)
    {
        int levels = r.Config.GetInt("Levels");
        double strength = r.Config.GetInt("Strength") / 100.0;
        var m = Matrices[Math.Clamp(r.Config.GetInt("Matrix"), 0, 2)];
        int n = m.GetLength(0), mask = n - 1;
        // Seed shifts the threshold pattern so repeated applications or layers do not line up.
        int seed = r.Config.GetInt("Seed");
        int sx = (int)(PixelNoise.Hash(seed, 1, 99) * n), sy = (int)(PixelNoise.Hash(seed, 2, 99) * n);
        double cells = n * n;
        MapPixels(r, (c, x, y) =>
        {
            double threshold = (m[(y + sy) & mask, (x + sx) & mask] + 0.5) / cells - 0.5;
            byte Q(byte v)
            {
                double t = v / 255.0 * (levels - 1) + threshold * strength;
                return (byte)Math.Round(Math.Clamp(Math.Round(t), 0, levels - 1) * 255.0 / (levels - 1));
            }
            return new ColorBgra(Q(c.B), Q(c.G), Q(c.R), c.A);
        });
    }

    /// <summary>Recursive Bayer index matrix of size 2^order.</summary>
    private static int[,] Bayer(int order)
    {
        var m = new int[,] { { 0 } };
        for (int k = 0; k < order; k++)
        {
            int s = m.GetLength(0);
            var next = new int[s * 2, s * 2];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    int v = m[y, x] * 4;
                    next[y, x] = v;
                    next[y, x + s] = v + 2;
                    next[y + s, x] = v + 3;
                    next[y + s, x + s] = v + 1;
                }
            m = next;
        }
        return m;
    }
}

public sealed class QuantizeEffect : EffectBase
{
    public QuantizeEffect()
    {
        Add(EffectProperty.Enum("Algorithm", "Algorithm", 0, "Median Cut (adaptive)", "Uniform (fixed)"));
        Add(EffectProperty.Int("ColorCount", "Colors", 16, 2, 256));
        Add(EffectProperty.Bool("Dither", "Dither", true));
    }

    public override string Id => "quantize";
    public override string Name => "Quantize / Dither";
    public override string Category => "Color";
    public override string Description => "Reduces the picture to a limited palette of colours, with optional dithering.";

    public override void Render(EffectRenderRequest r)
    {
        int count = r.Config.GetInt("ColorCount");
        bool dither = r.Config.GetBool("Dither");
        // Median cut builds the palette from the image itself (the Core quantiser used for GIF export);
        // uniform is an evenly spaced RGB cube, independent of the image.
        var palette = r.Config.GetInt("Algorithm") == 1 ? UniformPalette(count) : Quantizer.BuildPalette(r.Source, count, alphaThreshold: 1);
        if (palette.Length == 0) palette = new[] { ColorBgra.Black };
        var indices = Quantizer.MapToIndices(r.Source, palette, dither, alphaThreshold: 0);
        var src = r.Source.Pixels;
        var dst = r.Destination.Pixels;
        for (int i = 0; i < dst.Length; i++)
        {
            var p = palette[indices[i]];
            dst[i] = new ColorBgra(p.B, p.G, p.R, src[i].A);
        }
        r.Progress?.Report(1);
    }

    private static ColorBgra[] UniformPalette(int count)
    {
        int levels = Math.Max(2, (int)Math.Floor(Math.Cbrt(count)));
        var list = new List<ColorBgra>();
        for (int rr = 0; rr < levels; rr++)
            for (int g = 0; g < levels; g++)
                for (int b = 0; b < levels; b++)
                    list.Add(new ColorBgra((byte)(b * 255 / (levels - 1)), (byte)(g * 255 / (levels - 1)), (byte)(rr * 255 / (levels - 1)), 255));
        return list.ToArray();
    }
}

public sealed class InkSketchEffect : EffectBase
{
    public InkSketchEffect()
    {
        Add(EffectProperty.Int("InkOutline", "Ink Outline", 50, 0, 99));
        Add(EffectProperty.Int("Coloring", "Coloring", 50, 0, 100));
    }

    public override string Id => "ink-sketch";
    public override string Name => "Ink Sketch";
    public override string Category => "Artistic";
    public override string Description => "Turns the picture into an inked drawing with optional colouring.";

    public override void Render(EffectRenderRequest r)
    {
        double outline = r.Config.GetInt("InkOutline") / 100.0;
        double coloring = r.Config.GetInt("Coloring") / 100.0;
        MapPixels(r, (c, x, y) =>
        {
            var a = r.Source.GetPixel(Math.Clamp(x - 1, 0, r.Source.Width - 1), y);
            var b = r.Source.GetPixel(x, Math.Clamp(y - 1, 0, r.Source.Height - 1));
            double edge = Math.Abs(EffectMath.Luminance(c) - EffectMath.Luminance(a)) + Math.Abs(EffectMath.Luminance(c) - EffectMath.Luminance(b));
            double ink = Math.Clamp(edge * (0.5 + outline * 2), 0, 1);
            var hsl = EffectMath.ToHsl(c);
            var color = EffectMath.FromHsl(new HslColor(hsl.H, hsl.S * (1 - coloring), Math.Clamp(hsl.L + (1 - hsl.L) * coloring * 0.4, 0, 1)), c.A);
            double v = (1 - ink);
            return new ColorBgra((byte)(color.B * v), (byte)(color.G * v), (byte)(color.R * v), color.A);
        });
    }
}

public sealed class PencilSketchEffect : EffectBase
{
    public PencilSketchEffect()
    {
        Add(EffectProperty.Double("PencilTipSize", "Pencil Tip Size", 2.0, 1.0, 20.0, 0.1));
        Add(EffectProperty.Double("ColorRange", "Range", 0.0, -20.0, 20.0, 0.1));
    }

    public override string Id => "pencil-sketch";
    public override string Name => "Pencil Sketch";
    public override string Category => "Artistic";
    public override string Description => "Turns the picture into a grey pencil drawing.";

    public override void Render(EffectRenderRequest r)
    {
        double tip = r.Config.GetDouble("PencilTipSize");
        double range = r.Config.GetDouble("ColorRange");
        var blurred = new Surface(r.Source.Width, r.Source.Height);
        EffectMath.GaussianBlur(r.Source, blurred, tip, r.CancellationToken);
        MapPixels(r, (c, x, y) =>
        {
            double b = EffectMath.Luminance(blurred[x, y]);
            double l = EffectMath.Luminance(c);
            double v = Math.Clamp((l + (l - b) * 6 + range / 20.0), 0, 1);
            byte g = (byte)(Math.Pow(v, 0.8) * 255);
            return new ColorBgra(g, g, g, c.A);
        });
    }
}

public sealed class LinocutEffect : EffectBase
{
    public LinocutEffect()
    {
        Add(EffectProperty.Enum("LineMode", "Line Mode", 0, "Lines", "CrossHatch", "Waves"));
        Add(EffectProperty.Double("LineAngle", "Line Angle", 45.0, 0.0, 360.0, 1));
        Add(EffectProperty.Double("LineSpacing", "Line Spacing", 8.0, 2.0, 64.0, 0.5));
        Add(EffectProperty.Double("Contrast", "Contrast", 1.0, 0.25, 4.0, 0.01));
        Add(EffectProperty.Double("Gamma", "Gamma", 1.0, 0.25, 4.0, 0.01));
        Add(EffectProperty.Int("Roughness", "Roughness", 20, 0, 100));
        Add(EffectProperty.Action("Seed", "Randomize"));
        Add(EffectProperty.Color("InkColor", "Ink", ColorBgra.Black));
        Add(EffectProperty.Color("PaperColor", "Paper", ColorBgra.White));
    }

    public override string Id => "linocut";
    public override string Name => "Linocut";
    public override string Category => "Artistic";
    public override string Description => "Turns the picture into a two-colour carved print of lines, cross-hatching or waves.";

    public override void Render(EffectRenderRequest r)
    {
        // Carved-line rendering: parallel lines whose width grows with darkness (white paper shows through in
        // highlights). Cross-hatch adds a second, perpendicular set in the darker half; Waves bends the lines.
        int mode = r.Config.GetInt("LineMode");
        double angle = r.Config.GetDouble("LineAngle") * Math.PI / 180;
        double spacing = Math.Max(2, r.Config.GetDouble("LineSpacing"));
        double contrast = r.Config.GetDouble("Contrast");
        double gamma = r.Config.GetDouble("Gamma");
        double rough = r.Config.GetInt("Roughness") / 100.0;
        int seed = r.Config.GetInt("Seed");
        var ink = r.Config.GetColor("InkColor");
        var paper = r.Config.GetColor("PaperColor");
        double ca = Math.Cos(angle), sa = Math.Sin(angle);
        // Coverage of a stripe set at coordinate u for a darkness d, anti-aliased over about one pixel.
        double Stripe(double u, double d)
        {
            double phase = u / spacing - Math.Floor(u / spacing);          // 0..1 across one period
            double distPx = Math.Abs(phase - 0.5) * spacing;                // distance from the stripe centre
            double halfWidth = d * spacing * 0.5;
            return Math.Clamp(halfWidth - distPx + 0.5, 0, 1);
        }
        MapPixels(r, (c, x, y) =>
        {
            double l = Math.Pow(EffectMath.Luminance(c), 1 / gamma);
            double n = (PixelNoise.Value(x * 0.15, y * 0.15, seed) - 0.5) * rough * 0.5;
            double v = Math.Clamp((l - 0.5) * contrast + 0.5 + n, 0, 1);
            double dark = 1 - v;
            double u = x * ca + y * sa, w = -x * sa + y * ca;
            double cover = mode switch
            {
                1 => Math.Max(Stripe(u, Math.Min(1, dark * 1.4)), dark > 0.5 ? Stripe(w, (dark - 0.5) * 2) : 0),
                2 => Stripe(u + Math.Sin(w / (spacing * 3)) * spacing * 0.8, dark),
                _ => Stripe(u, dark),
            };
            var col = ColorBgra.Lerp(paper, ink, cover);
            return col.WithAlpha(c.A);
        });
    }
}

public sealed class SoftenPortraitEffect : EffectBase
{
    public SoftenPortraitEffect()
    {
        Add(EffectProperty.Double("Softness", "Softness", 5.0, 0.0, 10.0, 0.1));
        Add(EffectProperty.Int("Lighting", "Lighting", 0, -20, 20));
        Add(EffectProperty.Int("Warmth", "Warmth", 10, 0, 20));
    }

    public override string Id => "soften-portrait";
    public override string Name => "Soften Portrait";
    public override string Category => "Photo";
    public override string Description => "Softens skin and adds warmth and light for flattering portraits.";

    public override void Render(EffectRenderRequest r)
    {
        var soft = new Surface(r.Source.Width, r.Source.Height);
        EffectMath.Bilateral(r.Source, soft, Math.Max(1, (int)r.Config.GetDouble("Softness")), 0.15, r.CancellationToken);
        double light = r.Config.GetInt("Lighting") / 20.0;
        double warm = r.Config.GetInt("Warmth") / 20.0;
        MapPixels(r, (c, x, y) =>
        {
            var s = soft[x, y];
            return new ColorBgra(
                ByteMath.Clamp(s.B * (1 - warm * 0.15) + light * 20),
                ByteMath.Clamp(s.G + light * 20),
                ByteMath.Clamp(s.R * (1 + warm * 0.15) + light * 20), c.A);
        });
    }
}

public sealed class FrostedGlassEffect : EffectBase
{
    public FrostedGlassEffect()
    {
        Add(EffectProperty.Double("MaxScatterRadius", "Maximum Scatter Radius", 3.0, 0.0, 500.0, 0.1, "pixels"));
        Add(EffectProperty.Double("MinScatterRadius", "Minimum Scatter Radius", 0.0, 0.0, 500.0, 0.1, "pixels"));
        Add(EffectProperty.Double("DiffusionExponent", "Diffusion", 1.0, 0.01, 3.0, 0.01));
        Add(EffectProperty.Int("Smoothness", "Smoothness", 2, 1, 8));
        Add(EffectProperty.Action("Seed", "Randomize"));
    }

    public override string Id => "frosted-glass";
    public override string Name => "Frosted Glass";
    public override string Category => "Stylize";
    public override string Description => "Scatters pixels randomly, as if seen through frosted glass.";

    public override void Render(EffectRenderRequest r)
    {
        double maxR = r.Config.GetDouble("MaxScatterRadius");
        double minR = Math.Min(r.Config.GetDouble("MinScatterRadius"), maxR);
        double exponent = r.Config.GetDouble("DiffusionExponent");
        int samples = Math.Clamp(r.Config.GetInt("Smoothness") * 4, 4, 32);
        int seed = r.Config.GetInt("Seed");
        Parallel.For(0, r.Source.Height, new ParallelOptions { CancellationToken = r.CancellationToken }, y =>
        {
            for (int x = 0; x < r.Source.Width; x++)
            {
                double b = 0, g = 0, rr = 0, a = 0, wsum = 0;
                for (int i = 0; i < samples; i++)
                {
                    double h1 = PixelNoise.Hash(x, y, seed + i);
                    double h2 = PixelNoise.Hash(x, y, seed + i + 101);
                    double theta = h1 * Math.PI * 2;
                    double radius = minR + Math.Pow(h2, exponent) * (maxR - minR);
                    int sx = (int)Math.Round(x + Math.Cos(theta) * radius);
                    int sy = (int)Math.Round(y + Math.Sin(theta) * radius);
                    var c = r.Source[Math.Clamp(sx, 0, r.Source.Width - 1), Math.Clamp(sy, 0, r.Source.Height - 1)];
                    double aa = c.A / 255.0;
                    b += c.B * aa; g += c.G * aa; rr += c.R * aa; a += aa; wsum += 1;
                }
                r.Destination[x, y] = EffectMath.ColorFromPremul(b / wsum, g / wsum, rr / wsum, a / wsum);
            }
        });
        r.Progress?.Report(1);
    }
}
