using BitBrush.Core;
using BitBrush.Imaging;
using PluginsBitBrushLX.BoltBaitPack.Support;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Effects;

internal static class AlphaTools
{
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

    public static void InnerShadow(Surface src, Surface dst, int length, double angle, double strength, ColorBgra color, bool keepOriginal)
    {
        int w = src.Width, h = src.Height;
        var alpha = Alpha(src);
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
            int shadowA = blurred.Pixels[i].A * c.A / 255;
            shadowA = (int)(shadowA * strength);
            var shadow = color.WithAlpha((byte)Math.Clamp(shadowA, 0, 255));
            dst.Pixels[i] = keepOriginal
                ? Compat.BlendOp(Compat.BlendMode.Normal, c, shadow)
                : shadow;
        }
    }

    public static void Bevel(Surface src, Surface dst, int depth, double angle, double strength, bool hardEdges, bool keepOriginal, ColorBgra light, ColorBgra dark)
    {
        int w = src.Width, h = src.Height;
        var alpha = Alpha(src);
        double rad = angle * Math.PI / 180;
        double lx = Math.Cos(rad), ly = -Math.Sin(rad);
        double t = hardEdges ? 1.0 : 0.5;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                var c = src.Pixels[i];
                if (c.A == 0) { dst.Pixels[i] = c; continue; }
                int a = alpha[i];
                int ax = x > 0 ? alpha[i - 1] : a, ay = y > 0 ? alpha[i - w] : a;
                int gx = a - ax, gy = a - ay;
                double dot = gx * lx + gy * ly;
                double amount = Math.Clamp(Math.Abs(dot) / 255.0 * depth * strength, 0, 1);
                var tint = dot >= 0 ? light : dark;
                if (amount < t * 0.1) { dst.Pixels[i] = c; continue; }
                var bevel = ColorBgra.Lerp(c, tint, amount);
                bevel = bevel.WithAlpha(c.A);
                dst.Pixels[i] = keepOriginal ? Compat.BlendOp(Compat.BlendMode.Normal, c, bevel) : bevel;
            }
    }
}

public sealed class OutlineObjectEffect : BoltEffect
{
    public OutlineObjectEffect()
    {
        Add(EffectProperty.Int("Length", "Width", 10, 1, 100));
        Add(EffectProperty.PaletteColorProperty("Color", "Colour", PaletteColor.Primary));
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
        Add(EffectProperty.PaletteColorProperty("Color", "Colour", PaletteColor.Primary));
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
        Add(EffectProperty.PaletteColorProperty("LightColor", "Light colour", PaletteColor.Secondary));
        Add(EffectProperty.PaletteColorProperty("DarkColor", "Dark colour", PaletteColor.Primary));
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

// Selection variants use the same silhouette maths; in BitBrushLX the layer alpha is the shape that
// selection tools act on, so they share the object implementations with their own ids and labels.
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
        Add(EffectProperty.PaletteColorProperty("LightColor", "Light colour", PaletteColor.Secondary));
        Add(EffectProperty.PaletteColorProperty("DarkColor", "Dark colour", PaletteColor.Primary));
    }
    public override string Id => "pluginsbitbrushlx.boltbait.bevelselection";
    public override string Name => "Bevel Selection";
    public override string Category => "Object";
    public override string Description => "Bevels the selected silhouette with a directional light.";
    public override void Render(EffectRenderRequest r) { AlphaTools.Bevel(r.Source, r.Destination, r.Config.GetInt("Depth"), r.Config.GetDouble("Angle"), r.Config.GetDouble("Strength"), r.Config.GetBool("HardEdges"), r.Config.GetBool("KeepOriginal"), r.Config.GetColor("LightColor").WithAlpha(255), r.Config.GetColor("DarkColor").WithAlpha(255)); r.Progress?.Report(1); }
}

public sealed class BlurSelectionEffect : BoltEffect
{
    public override string Id => "pluginsbitbrushlx.boltbait.blurselection";
    public override string Name => "Blur Selection Edge";
    public override string Category => "Object";
    public override string Description => "Softens the selection edge with a two-pixel blur.";
    public override void Render(EffectRenderRequest r)
    {
        var alpha = AlphaTools.Blur(r.Source, 2, r.CancellationToken);
        for (int i = 0; i < r.Destination.PixelCount; i++) r.Destination.Pixels[i] = r.Source.Pixels[i].WithAlpha(alpha[i]);
        r.Progress?.Report(1);
    }
}

public sealed class FeatherSelectionEffect : BoltEffect
{
    public FeatherSelectionEffect() => Add(EffectProperty.Int("Radius", "Radius", 1, 0, 20));
    public override string Id => "pluginsbitbrushlx.boltbait.featherselection";
    public override string Name => "Feather Selection";
    public override string Category => "Object";
    public override string Description => "Feathers the selected silhouette by a chosen radius.";
    public override void Render(EffectRenderRequest r)
    {
        var alpha = AlphaTools.Blur(r.Source, r.Config.GetInt("Radius"), r.CancellationToken);
        for (int i = 0; i < r.Destination.PixelCount; i++) r.Destination.Pixels[i] = r.Source.Pixels[i].WithAlpha(alpha[i]);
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
        Add(EffectProperty.PaletteColorProperty("Color", "Colour", PaletteColor.Primary));
        Add(EffectProperty.Bool("KeepOriginal", "Keep original", true));
    }
    public override string Id => "pluginsbitbrushlx.boltbait.innershadowselection";
    public override string Name => "Inner Shadow";
    public override string Category => "Object";
    public override string Description => "Draws a soft shadow just inside the selected silhouette.";
    public override void Render(EffectRenderRequest r) { AlphaTools.InnerShadow(r.Source, r.Destination, r.Config.GetInt("Length"), r.Config.GetDouble("Angle"), r.Config.GetDouble("Strength"), r.Config.GetColor("Color").WithAlpha(255), r.Config.GetBool("KeepOriginal")); r.Progress?.Report(1); }
}

public sealed class OutlineSelectionEffect : BoltEffect
{
    public OutlineSelectionEffect()
    {
        Add(EffectProperty.Int("Width", "Width", 5, 1, 100));
        Add(EffectProperty.PaletteColorProperty("Color", "Colour", PaletteColor.Primary));
        Add(EffectProperty.Enum("Location", "Location", 0, "On", "Outside", "Inside"));
        Add(EffectProperty.Enum("Join", "Join", 0, "Miter", "Bevel", "Round"));
        Add(EffectProperty.Enum("Dash", "Dash style", 0, "Solid", "Dash", "Dot", "Dash dot", "Dash dot dot"));
        Add(EffectProperty.Bool("AntiAlias", "Anti-alias", true));
    }
    public override string Id => "pluginsbitbrushlx.boltbait.outlineselection";
    public override string Name => "Outline Selection";
    public override string Category => "Object";
    public override string Description => "Strokes a solid outline around the selected silhouette.";
    public override void Render(EffectRenderRequest r)
    {
        var alpha = AlphaTools.Widen(r.Source, r.Config.GetInt("Width"), r.CancellationToken);
        AlphaTools.CompositeOutline(r.Source, r.Destination, alpha, r.Config.GetColor("Color").WithAlpha(255));
        r.Progress?.Report(1);
    }
}
