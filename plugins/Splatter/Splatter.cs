// Splatter — BitBrushLX port of pyrochild's "Splatter" tool for Paint.NET (reverse-engineered with ilspycmd).
//
// Splatter is an interactive tool: dragging with the left button throws paint at the picture. The port is a
// host-driven interactive effect; this file is SplatterRenderer, with GDI+'s drawing calls reproduced by a small
// stroker below.
//
//   * Mouse down (left): start = end = pointer.
//   * Every mouse move (with or without a button): the swing point is computed from the previous segment,
//     start + (end − start)·(1 + Swing); then start = end, end = pointer. With the left button down:
//       size = 0.5 · (Size / |end − start|) + 0.5 · size (kept between strokes; 0 when infinite);
//       a cardinal curve (GDI+ DrawCurve, tension 0.5) through start, swing point, end, drawn with pen width size;
//       floor(5·rnd⁴) splats: short lines at start + |end − start|·(rnd² − 1) on each axis, ±0.5 px long, of
//       width (size + Splat size·rnd)·(0.5 + rnd), drawn only when Splat size > 0.
//   * Smoothing gives the pens round caps and joins; Anti-alias picks GDI+'s anti-aliased or aliased drawing.
//
// The dialog's bars show Swing / 2 and Splat size / 100, as in the original; defaults Size 75, Swing 0.5,
// Splat size 15, Smoothing and Anti-alias on, colour = the primary colour (with its alpha).

using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using BitBrush.Plugins.Ports.Common;

namespace BitBrush.Plugins.Ports.Splatter;

public sealed class SplatterPlugin : IEffectPlugin
{
    public string Id => "ports.splatter";
    public string Name => "Splatter";
    public string Version => "2.0.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new SplatterEffect() };
}

/// <summary>Interactive paint-splatter brush.</summary>
public sealed class SplatterEffect : EffectBase, IInteractiveEffect
{
    private static readonly int[] BrushSizes =
    {
        2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 20, 25, 30, 35, 40, 45,
        50, 60, 70, 80, 90, 100, 125, 150, 200,
    };

    private static ToolEffectLayout? _layout;

    public SplatterEffect()
    {
        Add(EffectProperty.Int("MaxLineWidth", "Size", 75, 1, 1000, "px"));
        Add(EffectProperty.Double("SwingBar", "Swing", 0.25, 0.0, 1.0, 0.01));
        Add(EffectProperty.Double("SplatBar", "Splat size", 0.15, 0.0, 1.0, 0.01));
        Add(EffectProperty.Bool("Smoothing", "Smoothing", true));
        Add(EffectProperty.Bool("Antialias", "Anti-alias", true));
        Add(EffectProperty.PaletteColorProperty("Color", "Color", PaletteColor.Primary));
    }

    public override string Id => "port.splatter";
    public override string Name => "Splatter";
    public override string Category => "Tools";
    public override string Description => "Drag on the picture to splatter paint; the faster you drag, the thinner the line.";

    public ToolEffectLayout Interaction => _layout ??= new ToolEffectLayout
    {
        Title = "Splatter by pyrochild",
        Modes = new[] { new ToolEffectMode("splatter", "Splatter", IconId: "splatter") },
        Size = new ToolEffectSizeSetting("MaxLineWidth", "Size:", BrushSizes),
        Percentages = new[]
        {
            new ToolEffectPercentSetting("SwingBar", "Swing:"),
            new ToolEffectPercentSetting("SplatBar", "Splat size:"),
        },
        Toggles = new[]
        {
            new ToolEffectToggleSetting("Smoothing", "Smoothing"),
            new ToolEffectToggleSetting("Antialias", "Anti-alias"),
        },
        Colors = new[] { new ToolEffectColorSetting("Color", "Color:") },
        Hint = "Drag on the picture to splatter paint. [ and ] change the size.",
    };

    public IInteractiveEffectSession CreateSession(Surface source) => new SplatterSession(source);

    public override void Render(EffectRenderRequest request) => CopySource(request);
}

internal sealed class SplatterSession : PaintToolSession
{
    private readonly Random _random = new();
    private int _brushWidth = 75;
    private float _swing = 0.5f;
    private int _splatterSize = 15;
    private bool _smoothing = true, _antialias = true;
    private ColorBgra _color = new(0, 0, 0, 255);

    private int _startX, _startY, _endX, _endY;
    private double _size;

    public SplatterSession(Surface source) : base(source) => ModeId = "splatter";

    public override void Configure(EffectConfig config)
    {
        _brushWidth = config.GetInt("MaxLineWidth");
        _swing = (float)config.GetDouble("SwingBar") * 2f;
        _splatterSize = (int)((float)config.GetDouble("SplatBar") * 100f);
        _smoothing = config.GetBool("Smoothing");
        _antialias = config.GetBool("Antialias");
        _color = config.GetColor("Color");
    }

    protected override RectI OnDown(int x, int y, bool alternate)
    {
        _startX = _endX = x;
        _startY = _endY = y;
        return RectI.Empty;
    }

    protected override RectI OnHover(int x, int y)
    {
        Shift(x, y);
        return RectI.Empty;
    }

    private (int X, int Y) Shift(int x, int y)
    {
        int px = (int)((_endX - _startX) * (1f + _swing)) + _startX;
        int py = (int)((_endY - _startY) * (1f + _swing)) + _startY;
        _startX = _endX;
        _startY = _endY;
        _endX = x;
        _endY = y;
        return (px, py);
    }

    protected override RectI OnMove(int x, int y)
    {
        var (sx, sy) = Shift(x, y);
        double distance = Math.Sqrt(Math.Pow(_endX - _startX, 2.0) + Math.Pow(_endY - _startY, 2.0));
        _size = 0.5 * (_brushWidth / distance) + 0.5 * _size;
        if (double.IsInfinity(_size)) _size = 0.0;
        return Splat(_startX, _startY, _endX, _endY, sx, sy, _size);
    }

    private RectI Splat(int x1, int y1, int x2, int y2, int x3, int y3, double d)
    {
        var dirty = RectI.Empty;
        if (_brushWidth > 0 && !double.IsNaN(d))
        {
            dirty = Stroke(CardinalCurve(new[] { (x1 * 1.0, y1 * 1.0), (x3, y3), (x2, y2) }), d);
        }
        double num = Math.Sqrt(Math.Pow(x2 - x1, 2.0) + Math.Pow(y2 - y1, 2.0));
        for (int i = 0; i < Math.Floor(5.0 * Math.Pow(_random.NextDouble(), 4.0)); i++)
        {
            double ox = num * (Math.Pow(_random.NextDouble(), 2.0) - 1.0);
            double oy = num * (Math.Pow(_random.NextDouble(), 2.0) - 1.0);
            double ex = _random.NextDouble() - 0.5;
            double ey = _random.NextDouble() - 0.5;
            double width = (d + _splatterSize * _random.NextDouble()) * (0.5 + _random.NextDouble());
            if (_splatterSize > 0)
            {
                float ax = (float)(x1 + ox), ay = (float)(y1 + oy);
                dirty = dirty.Union(Stroke(new List<(double, double)> { (ax, ay), ((float)(x1 + ox + ex), (float)(y1 + oy + ey)) }, width));
            }
        }
        return dirty;
    }

    /// <summary>GDI+ DrawCurve (open cardinal spline, tension 0.5) flattened to a polyline.</summary>
    private static List<(double X, double Y)> CardinalCurve((double X, double Y)[] p)
    {
        var result = new List<(double, double)> { p[0] };
        const double t = 0.5 / 3.0;
        for (int i = 0; i < p.Length - 1; i++)
        {
            var prev = p[Math.Max(i - 1, 0)];
            var next = p[Math.Min(i + 2, p.Length - 1)];
            var a = p[i];
            var b = p[i + 1];
            var c1 = (a.X + t * (b.X - prev.X), a.Y + t * (b.Y - prev.Y));
            var c2 = (b.X - t * (next.X - a.X), b.Y - t * (next.Y - a.Y));
            double length = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            int steps = Math.Clamp((int)Math.Ceiling(length / 2.0), 4, 256);
            for (int s = 1; s <= steps; s++)
            {
                double u = s / (double)steps, v = 1 - u;
                double x = v * v * v * a.X + 3 * v * v * u * c1.Item1 + 3 * v * u * u * c2.Item1 + u * u * u * b.X;
                double y = v * v * v * a.Y + 3 * v * v * u * c1.Item2 + 3 * v * u * u * c2.Item2 + u * u * u * b.Y;
                result.Add((x, y));
            }
        }
        return result;
    }

    /// <summary>
    /// A GDI+ pen stroke: the union of the segments' capsules (round joins; round caps with Smoothing, flat caps
    /// without), filled once with SourceOver at the stroke's coverage.
    /// </summary>
    private RectI Stroke(List<(double X, double Y)> path, double width)
    {
        if (path.Count < 2 || width <= 0 || double.IsNaN(width) || _color.A == 0) return RectI.Empty;
        double half = Math.Max(width / 2.0, 0.5);
        double minX = path.Min(p => p.X) - half - 1, maxX = path.Max(p => p.X) + half + 1;
        double minY = path.Min(p => p.Y) - half - 1, maxY = path.Max(p => p.Y) + half + 1;
        var area = RectI.FromLtrb((int)Math.Floor(Math.Max(minX, 0)), (int)Math.Floor(Math.Max(minY, 0)),
            (int)Math.Ceiling(Math.Min(maxX, Width)), (int)Math.Ceiling(Math.Min(maxY, Height))).Intersect(Working.Bounds);
        if (area.IsEmpty) return RectI.Empty;

        var cover = new double[area.Width * area.Height];
        int last = path.Count - 2;
        for (int i = 0; i <= last; i++)
        {
            var a = path[i];
            var b = path[i + 1];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len2 = dx * dx + dy * dy;
            double len = Math.Sqrt(len2);
            bool flatStart = !_smoothing && i == 0, flatEnd = !_smoothing && i == last;
            var box = RectI.FromLtrb((int)Math.Floor(Math.Min(a.X, b.X) - half - 1), (int)Math.Floor(Math.Min(a.Y, b.Y) - half - 1),
                (int)Math.Ceiling(Math.Max(a.X, b.X) + half + 1), (int)Math.Ceiling(Math.Max(a.Y, b.Y) + half + 1)).Intersect(area);
            for (int y = box.Y; y < box.Bottom; y++)
            {
                double cy = y + 0.5;
                int row = (y - area.Y) * area.Width - area.X;
                for (int x = box.X; x < box.Right; x++)
                {
                    double cx = x + 0.5;
                    double t = len2 > 0 ? ((cx - a.X) * dx + (cy - a.Y) * dy) / len2 : 0;
                    double along = 1; // coverage across a flat end
                    if (flatStart && t < 0) along = Math.Min(along, Edge(t * len));
                    if (flatEnd && t > 1) along = Math.Min(along, Edge((1 - t) * len));
                    t = Math.Clamp(t, 0, 1);
                    double qx = a.X + t * dx - cx, qy = a.Y + t * dy - cy;
                    double cov = Math.Min(Edge(half - Math.Sqrt(qx * qx + qy * qy)), along);
                    if (cov > cover[row + x]) cover[row + x] = cov;
                }
            }
        }

        var px = Working.Pixels;
        for (int y = area.Y; y < area.Bottom; y++)
        {
            int row = (y - area.Y) * area.Width;
            for (int x = area.X; x < area.Right; x++)
            {
                double coverage = cover[row + x - area.X];
                if (coverage <= 0) continue;
                int index = y * Width + x;
                px[index] = SourceOver(px[index], _color, coverage);
            }
        }
        return area;
    }

    /// <summary>Coverage of a pixel whose centre is <paramref name="inside"/> pixels inside an edge.</summary>
    private double Edge(double inside) => _antialias ? Math.Clamp(inside + 0.5, 0, 1) : inside >= 0 ? 1 : 0;

    /// <summary>GDI+ SourceOver onto a non-premultiplied ARGB bitmap.</summary>
    private static ColorBgra SourceOver(ColorBgra dst, ColorBgra src, double coverage)
    {
        double sa = src.A / 255.0 * coverage;
        double da = dst.A / 255.0;
        double oa = sa + da * (1 - sa);
        if (oa <= 0) return new ColorBgra(0, 0, 0, 0);
        double Mix(byte s, byte d) => (s * sa + d * da * (1 - sa)) / oa;
        return new ColorBgra(
            (byte)Math.Clamp(Math.Round(Mix(src.B, dst.B)), 0, 255),
            (byte)Math.Clamp(Math.Round(Mix(src.G, dst.G)), 0, 255),
            (byte)Math.Clamp(Math.Round(Mix(src.R, dst.R)), 0, 255),
            (byte)Math.Clamp(Math.Round(oa * 255), 0, 255));
    }
}
