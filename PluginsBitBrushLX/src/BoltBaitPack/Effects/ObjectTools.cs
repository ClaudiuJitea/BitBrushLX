using BitBrush.Core;
using BitBrush.Imaging;
using PluginsBitBrushLX.BoltBaitPack.Support;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Effects;

internal static class AlphaTools
{
    /// <summary>
    /// The shape the selection effects act on: the document selection when there is one, otherwise the layer's
    /// alpha (an unselected canvas means "the whole layer", whose visible pixels are the shape).
    /// </summary>
    public static byte[] SelectionShape(EffectRenderRequest r)
    {
        var sel = r.Context.Selection;
        if (sel is { IsEmpty: false } && sel.Width == r.Source.Width && sel.Height == r.Source.Height)
            return (byte[])sel.Coverage.Clone();
        return Alpha(r.Source);
    }

    /// <summary>Blurs a 0–255 shape mask (as alpha), like <see cref="Blur(Surface, int, CancellationToken)"/>.</summary>
    public static byte[] Blur(byte[] shape, int width, int height, int radius, CancellationToken ct)
    {
        if (radius <= 0) return (byte[])shape.Clone();
        using var layer = new Surface(width, height);
        for (int i = 0; i < layer.PixelCount; i++) layer.Pixels[i] = new ColorBgra(255, 255, 255, shape[i]);
        using var blurred = new Surface(width, height);
        Compat.GaussianBlur(layer, blurred, layer.Bounds, radius, ct);
        return Alpha(blurred);
    }

    public static byte[] Alpha(Surface s)
    {
        var a = new byte[s.PixelCount];
        for (int i = 0; i < a.Length; i++) a[i] = s.Pixels[i].A;
        return a;
    }

    public static byte[] Blur(Surface s, int radius, CancellationToken ct)
    {
        if (radius <= 0) return Alpha(s);
        using var layer = new Surface(s.Width, s.Height);
        for (int i = 0; i < layer.PixelCount; i++)
        {
            byte a = s.Pixels[i].A;
            layer.Pixels[i] = new ColorBgra(255, 255, 255, a);
        }
        using var blurred = new Surface(s.Width, s.Height);
        Compat.GaussianBlur(layer, blurred, s.Bounds, radius, ct);
        return Alpha(blurred);
    }

    public static byte[] Widen(Surface s, int radius, CancellationToken ct)
        => DiskKernel.WidenAlpha(s, radius, ct);

    public static void CompositeOutline(Surface src, Surface dst, byte[] outlineAlpha, ColorBgra color)
    {
        for (int i = 0; i < dst.PixelCount; i++)
        {
            var c = src.Pixels[i];
            byte a = outlineAlpha[i];
            var outline = color.WithAlpha((byte)(a * (255 - c.A) / 255));
            dst.Pixels[i] = Compat.BlendOp(Compat.BlendMode.Normal, outline, c);
        }
    }

    public static void InnerShadow(Surface src, Surface dst, int length, double angle, double strength, ColorBgra color, bool keepOriginal, byte[]? shape = null)
    {
        int w = src.Width, h = src.Height;
        var alpha = shape ?? Alpha(src);
        var inverted = new byte[alpha.Length];
        for (int i = 0; i < alpha.Length; i++) inverted[i] = (byte)(255 - alpha[i]);
        double rad = angle * Math.PI / 180;
        int ox = (int)Math.Round(Math.Cos(rad) * length), oy = (int)Math.Round(-Math.Sin(rad) * length);
        var shifted = new byte[alpha.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int sx = Math.Clamp(x - ox, 0, w - 1), sy = Math.Clamp(y - oy, 0, h - 1);
                shifted[y * w + x] = inverted[sy * w + sx];
            }
        using var mask = new Surface(w, h);
        for (int i = 0; i < mask.PixelCount; i++) mask.Pixels[i] = new ColorBgra(255, 255, 255, shifted[i]);
        using var blurred = new Surface(w, h);
        Compat.GaussianBlur(mask, blurred, src.Bounds, 1, default);
        for (int i = 0; i < dst.PixelCount; i++)
        {
            var c = src.Pixels[i];
            int shadowA = blurred.Pixels[i].A * alpha[i] / 255;
            shadowA = (int)(shadowA * strength);
            var shadow = color.WithAlpha((byte)Math.Clamp(shadowA, 0, 255));
            dst.Pixels[i] = keepOriginal
                ? Compat.BlendOp(Compat.BlendMode.Normal, c, shadow)
                : shadow;
        }
    }

    /// <summary>Separable box blur of a value grid, in place, clamped at the edges.</summary>
    private static void BoxBlur(double[] v, int w, int h, int radius)
    {
        var tmp = new double[v.Length];
        int n = 2 * radius + 1;
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double sum = 0;
                for (int d = -radius; d <= radius; d++) sum += v[y * w + Math.Clamp(x + d, 0, w - 1)];
                tmp[y * w + x] = sum / n;
            }
        });
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double sum = 0;
                for (int d = -radius; d <= radius; d++) sum += tmp[Math.Clamp(y + d, 0, h - 1) * w + x];
                v[y * w + x] = sum / n;
            }
        });
    }

    public static void Bevel(Surface src, Surface dst, int depth, double angle, double strength, bool hardEdges, bool keepOriginal, ColorBgra light, ColorBgra dark, byte[]? shape = null, bool maintainAlpha = true)
    {
        int w = src.Width, h = src.Height;
        var alpha = shape ?? Alpha(src);
        depth = Math.Max(1, depth);
        // Height map over a band `depth` pixels wide inside the edge: a straight chisel for hard edges, a rounded
        // cushion otherwise. The light falls on its slope, so Depth is the bevel's width.
        var dist = ShapeDistance.Build(alpha, w, h);
        var height = new double[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (!dist.Inside[i]) continue;
                double t = Math.Min(1.0, (dist.Distance(x, y) - 0.5) / depth);
                height[i] = hardEdges ? t : 1 - (1 - t) * (1 - t);
            }
        // The nearest-edge distance moves in whole-pixel steps, which would show as streaks in the slope; two
        // light box blurs smooth the height map without rounding the bevel noticeably.
        int smooth = Math.Max(1, depth / 8);
        BoxBlur(height, w, h, smooth);
        BoxBlur(height, w, h, smooth);
        double rad = angle * Math.PI / 180;
        double lx = Math.Cos(rad), ly = -Math.Sin(rad);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                var c = src.Pixels[i];
                int a = alpha[i];
                if (a == 0 || (maintainAlpha && c.A == 0)) { dst.Pixels[i] = c; continue; }
                double gx = (height[y * w + Math.Min(w - 1, x + 1)] - height[y * w + Math.Max(0, x - 1)]) / 2;
                double gy = (height[Math.Min(h - 1, y + 1) * w + x] - height[Math.Max(0, y - 1) * w + x]) / 2;
                double dot = gx * lx + gy * ly;
                double amount = Math.Clamp(Math.Abs(dot) * depth * strength, 0, 1);
                if (amount < 0.02) { dst.Pixels[i] = c; continue; }
                var tint = dot >= 0 ? light : dark;
                var bevel = ColorBgra.Lerp(c, tint, amount);
                // Maintain alpha keeps the layer's transparency; without it the bevel also covers transparent
                // pixels inside the shape, up to the shape's own coverage.
                bevel = bevel.WithAlpha(maintainAlpha ? c.A : (byte)Math.Max(c.A, a));
                dst.Pixels[i] = keepOriginal ? Compat.BlendOp(Compat.BlendMode.Normal, c, bevel) : bevel;
            }
    }
}

public sealed class OutlineObjectEffect : BoltEffect
{
    public OutlineObjectEffect()
    {
        Add(EffectProperty.Int("Length", "Width", 10, 1, 100));
        Add(EffectProperty.PaletteColorProperty("Color", "Colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.Bool("AntiAlias", "Anti-alias", true));
        Add(EffectProperty.Int("BlurRadius", "Blur radius", 0, 0, 100));
    }
    public override string Id => "pluginsbitbrushlx.boltbait.outlineobject";
    public override string Name => "Outline Object";
    public override string Category => "Object";
    public override string Description => "Widens the layer's alpha silhouette into a solid outline behind the picture.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        var width = r.Config.GetInt("Length");
        var color = r.Config.GetColor("Color").WithAlpha(255);
        var alpha = AlphaTools.Widen(r.Source, width, r.CancellationToken);
        // Aliased: the widened silhouette is cut at half coverage, so the outline has a hard pixel edge.
        if (!r.Config.GetBool("AntiAlias"))
            for (int i = 0; i < alpha.Length; i++) alpha[i] = alpha[i] >= 128 ? (byte)255 : (byte)0;
        if (r.Config.GetInt("BlurRadius") > 0)
        {
            using var a = new Surface(r.Source.Width, r.Source.Height);
            for (int i = 0; i < a.PixelCount; i++) a.Pixels[i] = new ColorBgra(255, 255, 255, alpha[i]);
            using var b = new Surface(r.Source.Width, r.Source.Height);
            Compat.GaussianBlur(a, b, r.Source.Bounds, r.Config.GetInt("BlurRadius"), r.CancellationToken);
            alpha = AlphaTools.Alpha(b);
        }
        AlphaTools.CompositeOutline(r.Source, r.Destination, alpha, color);
        r.Progress?.Report(1);
    }
}

public sealed class FeatherObjectEffect : BoltEffect
{
    public FeatherObjectEffect() => Add(EffectProperty.Int("Radius", "Radius", 1, 0, 20));
    public override string Id => "pluginsbitbrushlx.boltbait.featherobject";
    public override string Name => "Feather Object";
    public override string Category => "Object";
    public override string Description => "Softens the layer's alpha edge with a Gaussian feather.";
    public override void Render(EffectRenderRequest r)
    {
        var alpha = AlphaTools.Blur(r.Source, r.Config.GetInt("Radius"), r.CancellationToken);
        for (int i = 0; i < r.Destination.PixelCount; i++)
            r.Destination.Pixels[i] = r.Source.Pixels[i].WithAlpha(alpha[i]);
        r.Progress?.Report(1);
    }
}

public sealed class InnerShadowObjectEffect : BoltEffect
{
    public InnerShadowObjectEffect()
    {
        Add(EffectProperty.Angle("Angle", "Angle", -45.0));
        Add(EffectProperty.Int("Length", "Length", 10, 1, 100));
        Add(EffectProperty.Double("Strength", "Strength", 0.75, 0.0, 1.0, 0.01));
        Add(EffectProperty.PaletteColorProperty("Color", "Colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.Bool("KeepOriginal", "Keep original", true));
    }
    public override string Id => "pluginsbitbrushlx.boltbait.innershadowobject";
    public override string Name => "Inner Shadow";
    public override string Category => "Object";
    public override string Description => "Draws a soft shadow inside the layer's alpha silhouette.";
    public override void Render(EffectRenderRequest r)
    {
        AlphaTools.InnerShadow(r.Source, r.Destination, r.Config.GetInt("Length"), r.Config.GetDouble("Angle"), r.Config.GetDouble("Strength"), r.Config.GetColor("Color").WithAlpha(255), r.Config.GetBool("KeepOriginal"));
        r.Progress?.Report(1);
    }
}

public sealed class BevelObjectEffect : BoltEffect
{
    public BevelObjectEffect()
    {
        Add(EffectProperty.Angle("Angle", "Angle", 315.0, 0, 360));
        Add(EffectProperty.Int("Depth", "Depth", 5, 1, 50));
        Add(EffectProperty.Double("Strength", "Strength", 1.0, 0.0, 2.0, 0.01));
        Add(EffectProperty.Bool("HardEdges", "Hard edges", false));
        Add(EffectProperty.Bool("DropShadow", "Drop shadow", false));
        Add(EffectProperty.Bool("KeepOriginal", "Keep original", true));
        Add(EffectProperty.PaletteColorProperty("LightColor", "Light colour", PaletteColor.Secondary).AsColorWheel());
        Add(EffectProperty.PaletteColorProperty("DarkColor", "Dark colour", PaletteColor.Primary).AsColorWheel());
    }
    public override string Id => "pluginsbitbrushlx.boltbait.bevelobject";
    public override string Name => "Bevel Object";
    public override string Category => "Object";
    public override string Description => "Bevels the layer's alpha silhouette with a directional light and optional drop shadow.";
    public override void Render(EffectRenderRequest r)
    {
        AlphaTools.Bevel(r.Source, r.Destination, r.Config.GetInt("Depth"), r.Config.GetDouble("Angle"), r.Config.GetDouble("Strength"), r.Config.GetBool("HardEdges"), r.Config.GetBool("KeepOriginal"), r.Config.GetColor("LightColor").WithAlpha(255), r.Config.GetColor("DarkColor").WithAlpha(255));
        if (r.Config.GetBool("DropShadow"))
        {
            using var shadow = r.Source.Clone();
            var alpha = AlphaTools.Blur(r.Source, 3, r.CancellationToken);
            for (int i = 0; i < shadow.PixelCount; i++) shadow.Pixels[i] = new ColorBgra(0, 0, 0, (byte)(alpha[i] * 0.65));
            for (int y = r.Source.Height - 1; y >= 3; y--)
                for (int x = r.Source.Width - 1; x >= 3; x--)
                    shadow[x, y] = shadow[x - 3, y - 3];
            for (int i = 0; i < r.Destination.PixelCount; i++)
                r.Destination.Pixels[i] = Compat.BlendOp(Compat.BlendMode.Normal, shadow.Pixels[i], r.Destination.Pixels[i]);
        }
        r.Progress?.Report(1);
    }
}

// Selection variants use the same maths as the object effects, applied to the document selection's shape
// (falling back to the layer's alpha when nothing is selected).
public sealed class BevelSelectionEffect : BoltEffect
{
    public BevelSelectionEffect()
    {
        Add(EffectProperty.Angle("Angle", "Angle", 315.0, 0, 360));
        Add(EffectProperty.Int("Depth", "Depth", 5, 1, 50));
        Add(EffectProperty.Double("Strength", "Strength", 1.0, 0.0, 2.0, 0.01));
        Add(EffectProperty.Bool("HardEdges", "Hard edges", false));
        Add(EffectProperty.Bool("KeepOriginal", "Keep original", true));
        Add(EffectProperty.Bool("MaintainAlpha", "Maintain alpha", true));
        Add(EffectProperty.PaletteColorProperty("LightColor", "Light colour", PaletteColor.Secondary).AsColorWheel());
        Add(EffectProperty.PaletteColorProperty("DarkColor", "Dark colour", PaletteColor.Primary).AsColorWheel());
    }
    public override string Id => "pluginsbitbrushlx.boltbait.bevelselection";
    public override string Name => "Bevel Selection";
    public override string Category => "Object";
    public override string Description => "Bevels the selected silhouette with a directional light.";
    public override void Render(EffectRenderRequest r)
    {
        AlphaTools.Bevel(r.Source, r.Destination, r.Config.GetInt("Depth"), r.Config.GetDouble("Angle"), r.Config.GetDouble("Strength"), r.Config.GetBool("HardEdges"), r.Config.GetBool("KeepOriginal"), r.Config.GetColor("LightColor").WithAlpha(255), r.Config.GetColor("DarkColor").WithAlpha(255), AlphaTools.SelectionShape(r), r.Config.GetBool("MaintainAlpha"));
        r.Progress?.Report(1);
    }
}

public sealed class BlurSelectionEffect : BoltEffect
{
    /// <summary>
    /// Fades the layer towards the edge of the selection: its alpha is multiplied by the blurred selection, so the
    /// selected area ends in a soft edge. Without a selection the layer's own alpha edge is softened.
    /// </summary>
    internal static void FeatherToShape(EffectRenderRequest r, int radius)
    {
        var sel = r.Context.Selection;
        bool selected = sel is { IsEmpty: false } && sel.Width == r.Source.Width && sel.Height == r.Source.Height;
        if (!selected)
        {
            var alpha = AlphaTools.Blur(r.Source, radius, r.CancellationToken);
            for (int i = 0; i < r.Destination.PixelCount; i++) r.Destination.Pixels[i] = r.Source.Pixels[i].WithAlpha(alpha[i]);
            return;
        }
        // The blurred selection is about half strength on the edge; rescaling it so that half becomes 0 makes the
        // fade end at the selection edge and reach full opacity about `radius` pixels inside it.
        var mask = AlphaTools.Blur(sel!.Coverage, r.Source.Width, r.Source.Height, radius, r.CancellationToken);
        for (int i = 0; i < r.Destination.PixelCount; i++)
        {
            var c = r.Source.Pixels[i];
            int m = radius <= 0 ? sel.Coverage[i] : Math.Clamp(mask[i] * 2 - 255, 0, 255);
            r.Destination.Pixels[i] = c.WithAlpha((byte)(c.A * m / 255));
        }
    }

    public override string Id => "pluginsbitbrushlx.boltbait.blurselection";
    public override string Name => "Blur Selection Edge";
    public override string Category => "Object";
    public override string Description => "Softens the selection edge with a two-pixel blur.";
    public override void Render(EffectRenderRequest r)
    {
        FeatherToShape(r, 2);
        r.Progress?.Report(1);
    }
}

public sealed class FeatherSelectionEffect : BoltEffect
{
    private static void FeatherToShape(EffectRenderRequest r, int radius) => BlurSelectionEffect.FeatherToShape(r, radius);
    public FeatherSelectionEffect() => Add(EffectProperty.Int("Radius", "Radius", 1, 0, 20));
    public override string Id => "pluginsbitbrushlx.boltbait.featherselection";
    public override string Name => "Feather Selection";
    public override string Category => "Object";
    public override string Description => "Feathers the selected silhouette by a chosen radius.";
    public override void Render(EffectRenderRequest r)
    {
        FeatherToShape(r, r.Config.GetInt("Radius"));
        r.Progress?.Report(1);
    }
}

public sealed class InnerShadowSelectionEffect : BoltEffect
{
    public InnerShadowSelectionEffect()
    {
        Add(EffectProperty.Angle("Angle", "Angle", -45.0));
        Add(EffectProperty.Int("Length", "Length", 10, 1, 100));
        Add(EffectProperty.Double("Strength", "Strength", 0.75, 0.0, 1.0, 0.01));
        Add(EffectProperty.PaletteColorProperty("Color", "Colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.Bool("KeepOriginal", "Keep original", true));
    }
    public override string Id => "pluginsbitbrushlx.boltbait.innershadowselection";
    public override string Name => "Inner Shadow";
    public override string Category => "Object";
    public override string Description => "Draws a soft shadow just inside the selected silhouette.";
    public override void Render(EffectRenderRequest r)
    {
        AlphaTools.InnerShadow(r.Source, r.Destination, r.Config.GetInt("Length"), r.Config.GetDouble("Angle"), r.Config.GetDouble("Strength"), r.Config.GetColor("Color").WithAlpha(255), r.Config.GetBool("KeepOriginal"), AlphaTools.SelectionShape(r));
        r.Progress?.Report(1);
    }
}

public sealed class OutlineSelectionEffect : BoltEffect, IDrawsOutsideSelection
{
    public OutlineSelectionEffect()
    {
        Add(EffectProperty.Int("Width", "Width", 5, 1, 100));
        Add(EffectProperty.PaletteColorProperty("Color", "Colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.Enum("Location", "Location", 0, "On", "Outside", "Inside"));
        Add(EffectProperty.Enum("Join", "Join", 0, "Miter", "Bevel", "Round"));
        Add(EffectProperty.Enum("Dash", "Dash style", 0, "Solid", "Dash", "Dot", "Dash dot", "Dash dot dot"));
        Add(EffectProperty.Bool("AntiAlias", "Anti-alias", true));
    }
    public override string Id => "pluginsbitbrushlx.boltbait.outlineselection";
    public override string Name => "Outline Selection";
    public override string Category => "Object";
    public override string Description => "Strokes the edge of the selection (or of the layer's visible pixels when nothing is selected), on, outside or inside it, with joins and dash styles.";
    public override void Render(EffectRenderRequest r)
    {
        int w = r.Source.Width, h = r.Source.Height;
        int width = Math.Max(1, r.Config.GetInt("Width"));
        var color = r.Config.GetColor("Color").WithAlpha(255);
        int location = r.Config.GetInt("Location"); // 0 on, 1 outside, 2 inside
        int join = r.Config.GetInt("Join");         // 0 miter, 1 bevel, 2 round
        bool antiAlias = r.Config.GetBool("AntiAlias");
        var dist = ShapeDistance.Build(AlphaTools.SelectionShape(r), w, h, r.CancellationToken);

        // How far the stroke reaches on each side of the edge, in pixels counted from the edge.
        double reachOut = location switch { 1 => width, 2 => 0, _ => Math.Floor(width / 2.0) };
        double reachIn = location switch { 1 => 0, 2 => width, _ => Math.Ceiling(width / 2.0) };
        var dash = DashPattern(r.Config.GetInt("Dash"), width);
        double[]? arc = dash is null ? null : EdgeArcLength(dist, w, h);
        int cornerRun = Math.Max(2, width / 2);

        Parallel.For(0, h, new ParallelOptions { CancellationToken = r.CancellationToken }, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                var c = r.Source.Pixels[i];
                bool inside = dist.Inside[i];
                double reach = inside ? reachIn : reachOut;
                double cov = 0;
                if (reach > 0 && dist.SiteX[i] != int.MinValue)
                {
                    int sx = dist.SiteX[i], sy = dist.SiteY[i];
                    double dx = Math.Abs(sx - x), dy = Math.Abs(sy - y);
                    double d = Math.Sqrt(dx * dx + dy * dy);
                    // Joins only change the outer corners: a pixel whose nearest edge pixel is a convex corner of
                    // two straight runs is measured with the square (miter) or octagonal (bevel) distance.
                    if (!inside && join != 2 && IsConvexCorner(dist, sx, sy, cornerRun))
                        d = join == 0 ? Math.Max(dx, dy) : Math.Max(Math.Max(dx, dy), (dx + dy) / Math.Sqrt(2));
                    cov = Math.Clamp(reach + 0.5 - d, 0, 1);
                    if (!antiAlias) cov = cov >= 0.5 ? 1 : 0;
                    if (cov > 0 && dash is not null)
                    {
                        // The dash position is the arc length of the nearest edge pixel: for an outside pixel that
                        // is its nearest inside pixel; for an inside one, the edge pixel next to its nearest outside pixel.
                        double s = inside ? NearestArc(arc!, dist, x, y, w, h) : Math.Max(0, arc![sy * w + sx]);
                        if (!InDash(dash, s)) cov = 0;
                    }
                }
                r.Destination.Pixels[i] = cov <= 0 ? c : Compat.BlendOp(Compat.BlendMode.Normal, c, color.WithAlpha((byte)Math.Round(255 * cov)));
            }
        });
        r.Progress?.Report(1);
    }

    /// <summary>On/off run lengths for a dash style, in pixels scaled by the stroke width; null for solid.</summary>
    private static double[]? DashPattern(int style, int width)
    {
        double u = Math.Max(2, width);
        return style switch
        {
            1 => new[] { 3 * u, u },
            2 => new[] { u, u },
            3 => new[] { 3 * u, u, u, u },
            4 => new[] { 3 * u, u, u, u, u, u },
            _ => null,
        };
    }

    private static bool InDash(double[] pattern, double s)
    {
        double period = pattern.Sum();
        double m = s % period;
        for (int k = 0; k < pattern.Length; k++)
        {
            if (m < pattern[k]) return k % 2 == 0;
            m -= pattern[k];
        }
        return false;
    }

    /// <summary>
    /// Arc length along the shape's edge for every edge pixel (inside pixels touching the outside or the canvas
    /// border), walked outwards from one start pixel per edge loop; other pixels get -1.
    /// </summary>
    private static double[] EdgeArcLength(ShapeDistance dist, int w, int h)
    {
        var arc = new double[w * h];
        Array.Fill(arc, -1.0);
        bool IsEdge(int x, int y)
        {
            if ((uint)x >= (uint)w || (uint)y >= (uint)h || !dist.Inside[y * w + x]) return false;
            return x == 0 || y == 0 || x == w - 1 || y == h - 1
                || !dist.Inside[y * w + x - 1] || !dist.Inside[y * w + x + 1] || !dist.Inside[(y - 1) * w + x] || !dist.Inside[(y + 1) * w + x];
        }
        var queue = new PriorityQueue<int, double>();
        for (int start = 0; start < arc.Length; start++)
        {
            if (arc[start] >= 0 || !IsEdge(start % w, start / w)) continue;
            arc[start] = 0;
            queue.Enqueue(start, 0);
            while (queue.TryDequeue(out int i, out double s))
            {
                if (s > arc[i]) continue;
                int x = i % w, y = i / w;
                for (int oy = -1; oy <= 1; oy++)
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        if (ox == 0 && oy == 0 || !IsEdge(x + ox, y + oy)) continue;
                        int j = (y + oy) * w + x + ox;
                        double ns = s + (ox != 0 && oy != 0 ? Math.Sqrt(2) : 1);
                        if (arc[j] >= 0 && arc[j] <= ns) continue;
                        arc[j] = ns;
                        queue.Enqueue(j, ns);
                    }
            }
        }
        return arc;
    }

    /// <summary>The arc length of the edge pixel closest to an inside pixel, found next to its nearest outside pixel.</summary>
    private static double NearestArc(double[] arc, ShapeDistance dist, int x, int y, int w, int h)
    {
        int sx = dist.SiteX[y * w + x], sy = dist.SiteY[y * w + x];
        double best = -1, bestD = double.MaxValue;
        for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                int ex = sx + ox, ey = sy + oy;
                if ((uint)ex >= (uint)w || (uint)ey >= (uint)h) continue;
                double a = arc[ey * w + ex];
                if (a < 0) continue;
                double d = (ex - x) * (ex - x) + (ey - y) * (ey - y);
                if (d < bestD) { bestD = d; best = a; }
            }
        return Math.Max(0, best);
    }

    /// <summary>Whether inside pixel (x, y) is the corner where two straight edges at least <paramref name="run"/> long meet.</summary>
    private static bool IsConvexCorner(ShapeDistance dist, int x, int y, int run)
    {
        int w = dist.Width, h = dist.Height;
        bool In(int px, int py) => (uint)px < (uint)w && (uint)py < (uint)h && dist.Inside[py * w + px];
        if (!In(x, y)) return false;
        foreach (int hx in new[] { -1, 1 })
            foreach (int vy in new[] { -1, 1 })
            {
                if (In(x + hx, y) || In(x, y + vy)) continue; // outside on one horizontal and one vertical side
                bool straight = true;
                for (int k = 1; k <= run && straight; k++)
                {
                    straight = In(x - hx * k, y) && !In(x - hx * k, y + vy)   // edge running away horizontally
                            && In(x, y - vy * k) && !In(x + hx, y - vy * k);  // edge running away vertically
                }
                if (straight) return true;
            }
        return false;
    }
}
