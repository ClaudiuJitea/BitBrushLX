using BitBrush.Core;

namespace BitBrush.Tools;

/// <summary>
/// The shape a brush leaves behind, as a square picture of how strongly each point paints. The plain round brush has
/// none: it is computed, with its own hardness, by <see cref="BrushEngine"/>.
/// </summary>
/// <param name="spacing">Distance between two prints as a part of the brush size.</param>
/// <param name="scatter">Every print is turned another way, so that a rough shape does not repeat visibly.</param>
public sealed class BrushTip(string id, string name, int size, byte[] mask, double spacing, bool scatter = false)
{
    public const string Round = "round";

    public string Id { get; } = id;
    public string Name { get; } = name;
    public int Size { get; } = size;
    public byte[] Mask { get; } = mask;
    public double Spacing { get; } = spacing;
    public bool Scatter { get; } = scatter;

    private const int BuiltInSize = 160;

    /// <summary>The tips that come with the app, without the round one.</summary>
    public static IReadOnlyList<BrushTip> BuiltIn { get; } = new[]
    {
        Draw("square", "Square", 0.08, false, (x, y) => Math.Min(Edge(Math.Abs(x), 0.98), Edge(Math.Abs(y), 0.98))),
        Draw("calligraphy", "Calligraphy", 0.03, false, (x, y) =>
        {
            // A flat nib held at 45 degrees.
            double along = (x - y) * Math.Sqrt(0.5), across = (x + y) * Math.Sqrt(0.5);
            return Edge(Math.Sqrt(along * along + across * across * 30), 0.97);
        }),
        Draw("chalk", "Chalk", 0.12, true, (x, y) =>
        {
            double r = Math.Sqrt(x * x + y * y);
            double grain = Noise(x * 16, y * 16, 1) * 0.6 + Noise(x * 37, y * 37, 2) * 0.4;
            return Math.Clamp((grain - 0.28 - 0.42 * r * r) * 4, 0, 1) * Edge(r, 0.95);
        }),
        Dots("splatter", "Splatter", 0.55, 46, 0.015, 0.11, 7),
        Dots("spray", "Spray", 0.35, 220, 0.008, 0.02, 11),
        Draw("bristles", "Bristles", 0.03, false, (x, y) =>
        {
            // A row of separate hairs, held flat.
            if (Math.Abs(y) > 0.13) return 0;
            double hair = x * 9, middle = Math.Round(hair);
            double thick = 0.2 + 0.25 * Noise(middle * 3.7 + 50, 0.5, 3);
            return Math.Clamp((thick - Math.Sqrt((hair - middle) * (hair - middle) + y * y * 20)) * 8, 0, 1) * Edge(Math.Abs(x), 0.97);
        }),
        Draw("star", "Star", 1.1, false, (x, y) =>
        {
            double angle = Math.Atan2(x, -y), r = Math.Sqrt(x * x + y * y), step = Math.PI * 2 / 5;
            double part = Math.Abs(angle - Math.Round(angle / step) * step);
            // Along the edge between an outer point (radius 1) and the inner corner beside it.
            const double Inner = 0.4;
            double px = r * Math.Cos(part), py = r * Math.Sin(part), qx = Inner * Math.Cos(step / 2), qy = Inner * Math.Sin(step / 2);
            double side = (1 - px) * qy - (1 - qx) * py;
            return Math.Clamp(side * 60, 0, 1);
        }),
    };

    /// <summary>
    /// A tip from a picture: what is opaque paints or, when the picture has no transparent parts, what is dark. Empty
    /// margins are left out. Null when nothing would paint.
    /// </summary>
    public static BrushTip? FromImage(string id, string name, Surface image)
    {
        const int MaxSize = 512;
        bool seeThrough = Array.Exists(image.Pixels, c => c.A < 250);
        byte Paints(ColorBgra c) => seeThrough ? c.A : (byte)(255 - Layer.MaskValue(c));
        int left = image.Width, top = image.Height, right = -1, bottom = -1;
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                if (Paints(image[x, y]) < 6) continue;
                (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), y);
            }
        }
        if (right < 0) return null;
        int side = Math.Max(right - left, bottom - top) + 1;
        using var square = new Surface(side, side);
        int dx = (side - (right - left + 1)) / 2 - left, dy = (side - (bottom - top + 1)) / 2 - top;
        for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
                square[x + dx, y + dy] = ColorBgra.White.WithAlpha(Paints(image[x, y]));
        int size = Math.Min(side, MaxSize);
        using var small = size == side ? square.Clone() : Resampler.Resample(square, size, size, ResamplingAlgorithm.AdaptiveBestQuality);
        return new BrushTip(id, name, size, small.Pixels.Select(c => c.A).ToArray(), 0.25);
    }

    /// <summary>A picture of the tip, for storing it and for showing it in a list.</summary>
    public Surface ToSurface(ColorBgra color)
    {
        var picture = new Surface(Size, Size);
        for (int i = 0; i < Mask.Length; i++) picture.Pixels[i] = color.WithAlpha(Mask[i]);
        return picture;
    }

    /// <summary>
    /// The tip at the size it is painted in, turned by <paramref name="angle"/> and seen through the 2×2 part of a
    /// symmetry copy. The result is square, with the middle of the tip in its middle.
    /// </summary>
    internal (float[] Values, int Side) Render(double diameter, double angle, SymmetryCopy copy)
    {
        int side = (int)Math.Ceiling(diameter * Math.Sqrt(2)) + 4;
        var values = new float[side * side];
        var (sin, cos) = Math.SinCos(angle);
        double scale = Size / diameter, middle = side / 2.0;
        int samples = Math.Clamp((int)Math.Ceiling(scale), diameter < 24 ? 3 : 2, 12);
        Parallel.For(0, side, y =>
        {
            for (int x = 0; x < side; x++)
            {
                double sum = 0;
                for (int sy = 0; sy < samples; sy++)
                {
                    for (int sx = 0; sx < samples; sx++)
                    {
                        double px = x + (sx + 0.5) / samples - middle, py = y + (sy + 0.5) / samples - middle;
                        // Back through the copy (its inverse is its transpose), then through the turn.
                        double cx = copy.M11 * px + copy.M21 * py, cy = copy.M12 * px + copy.M22 * py;
                        double u = (cx * cos + cy * sin) * scale + Size / 2.0, v = (-cx * sin + cy * cos) * scale + Size / 2.0;
                        int ix = (int)Math.Floor(u), iy = (int)Math.Floor(v);
                        if ((uint)ix < (uint)Size && (uint)iy < (uint)Size) sum += Mask[iy * Size + ix];
                    }
                }
                values[y * side + x] = (float)(sum / (samples * samples * 255.0));
            }
        });
        return (values, side);
    }

    private static double Edge(double distance, double limit) => Math.Clamp((limit - distance) * BuiltInSize / 2 + 0.5, 0, 1);

    /// <summary>A built-in tip from a function of the position, both coordinates from -1 to 1.</summary>
    private static BrushTip Draw(string id, string name, double spacing, bool scatter, Func<double, double, double> strength)
    {
        var mask = new byte[BuiltInSize * BuiltInSize];
        for (int y = 0; y < BuiltInSize; y++)
            for (int x = 0; x < BuiltInSize; x++)
                mask[y * BuiltInSize + x] = (byte)Math.Round(255 * strength((x + 0.5) * 2 / BuiltInSize - 1, (y + 0.5) * 2 / BuiltInSize - 1));
        return new BrushTip(id, name, BuiltInSize, mask, spacing, scatter);
    }

    private static BrushTip Dots(string id, string name, double spacing, int count, double smallest, double largest, int seed)
    {
        var random = new Random(seed);
        var dots = Enumerable.Range(0, count).Select(_ =>
        {
            double r = smallest + (largest - smallest) * Math.Pow(random.NextDouble(), 3);
            double distance = Math.Sqrt(random.NextDouble()) * (0.96 - r), angle = random.NextDouble() * Math.PI * 2;
            return (X: distance * Math.Cos(angle), Y: distance * Math.Sin(angle), R: r);
        }).ToArray();
        return Draw(id, name, spacing, true, (x, y) => dots.Max(d => Edge(Math.Sqrt((x - d.X) * (x - d.X) + (y - d.Y) * (y - d.Y)), d.R)));
    }

    /// <summary>Smooth random values from 0 to 1.</summary>
    private static double Noise(double x, double y, int seed)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        double fx = x - x0, fy = y - y0;
        double At(int ix, int iy)
        {
            uint h = (uint)(ix * 374761393 + iy * 668265263 + seed * 974711);
            h = (h ^ h >> 13) * 1274126177;
            return ((h ^ h >> 16) & 0xFFFF) / 65535.0;
        }
        (fx, fy) = (fx * fx * (3 - 2 * fx), fy * fy * (3 - 2 * fy));
        return (At(x0, y0) * (1 - fx) + At(x0 + 1, y0) * fx) * (1 - fy) + (At(x0, y0 + 1) * (1 - fx) + At(x0 + 1, y0 + 1) * fx) * fy;
    }
}

/// <summary>Prints of one tip along a stroke, at even distances however the pointer moves come in.</summary>
internal sealed class TipStroke(BrushTip tip, ToolOptions options, IReadOnlyList<SymmetryCopy> copies)
{
    private const int Turns = 12; // different angles for scattered prints; more would not be noticed
    private readonly Dictionary<(int Size, int Turn, int Copy), (float[] Values, int Side)> _rendered = new();
    private readonly Random _random = new(1);
    private double _until; // distance to go to the next print

    /// <summary>Where the next prints go on the way between two points.</summary>
    public List<(double X, double Y, int Turn)> Advance(double x0, double y0, double x1, double y1, double pressure, bool includeStart)
    {
        var prints = new List<(double, double, int)>();
        double distance = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        double step = Math.Max(0.5, Diameter(pressure) * (options.BrushSpacing > 0 ? options.BrushSpacing / 100.0 : tip.Spacing));
        int NextTurn() => tip.Scatter ? _random.Next(Turns) : 0;
        if (includeStart) _until = 0;
        double at = _until;
        for (; at <= distance; at += step)
        {
            double t = distance < 1e-9 ? 0 : at / distance;
            prints.Add((x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, NextTurn()));
        }
        _until = at - distance;
        return prints;
    }

    private double Diameter(double pressure) => Math.Max(1, options.BrushWidth * Math.Clamp(pressure, 0.05, 1.0));

    public (float[] Values, int Side) Picture(double pressure, int turn, int copy)
    {
        // Steps of a quarter pixel, coarser for large brushes: pressure changes with every move.
        double diameter = Diameter(pressure), grid = diameter > 64 ? 2 : 4;
        var key = ((int)Math.Round(diameter * grid) * 8 + (int)grid, turn, copy);
        if (!_rendered.TryGetValue(key, out var picture))
        {
            double angle = options.BrushAngle * Math.PI / 180 + turn * 2 * Math.PI / Turns;
            _rendered[key] = picture = tip.Render(Math.Round(diameter * grid) / grid, angle, copies[copy]);
        }
        return picture;
    }
}
