using BitBrush.Core;
using BitBrush.Imaging;
using PluginsBitBrushLX.BoltBaitPack.Support;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Effects;

public sealed class GaussianBlurPlusEffect : BoltEffect
{
    private static readonly string[] BlendNames = { "Normal", "Multiply", "Additive", "Color Burn", "Color Dodge", "Reflect", "Glow", "Overlay", "Difference", "Negation", "Lighten", "Darken", "Screen", "Xor" };

    public GaussianBlurPlusEffect()
    {
        Add(EffectProperty.Int("Radius", "Radius", 2, 0, 100, "px"));
        Add(EffectProperty.Bool("Red", "Red", true));
        Add(EffectProperty.Bool("Green", "Green", true));
        Add(EffectProperty.Bool("Blue", "Blue", true));
        Add(EffectProperty.Bool("Alpha", "Alpha", true));
        Add(EffectProperty.Bool("MostOpaqueAlpha", "Use most opaque alpha", false));
        Add(EffectProperty.Enum("Blend", "Blending mode", 0, BlendNames));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.gaussianblurplus";
    public override string Name => "Gaussian Blur+";
    public override string Category => "Blurs";
    public override string Description => "Blurs only the channels you choose, with an optional classic blend mode.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        int radius = r.Config.GetInt("Radius");
        using var blurred = new Surface(r.Source.Width, r.Source.Height);
        // The classic triangular-kernel Gaussian the original called, transcribed in shared/Compat.
        Compat.GaussianBlur(r.Source, blurred, roi, radius, r.CancellationToken);
        bool red = r.Config.GetBool("Red"), green = r.Config.GetBool("Green"), blue = r.Config.GetBool("Blue"), alpha = r.Config.GetBool("Alpha");
        bool maxAlpha = r.Config.GetBool("MostOpaqueAlpha");
        var mode = (Compat.BlendMode)Math.Clamp(r.Config.GetInt("Blend"), 0, BlendNames.Length - 1);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var s = r.Source[x, y];
                var b = blurred[x, y];
                var result = new ColorBgra(
                    blue ? b.B : s.B,
                    green ? b.G : s.G,
                    red ? b.R : s.R,
                    alpha ? b.A : s.A);
                if (maxAlpha) result = result.WithAlpha(Math.Max(result.A, s.A));
                r.Destination[x, y] = Compat.BlendOp(mode, s, result);
            }
        r.Progress?.Report(1);
    }
}

public sealed class SharpenClassicEffect : BoltEffect
{
    public SharpenClassicEffect() => Add(EffectProperty.Int("Amount", "Amount", 2, 1, 20));
    public override string Id => "pluginsbitbrushlx.boltbait.sharpenclassic";
    public override string Name => "Sharpen Classic";
    public override string Category => "Photo";
    public override string Description => "The classic 3×3 sharpen convolution, with an amount from 1 to 20.";
    public override void Render(EffectRenderRequest r)
    {
        Classic.Sharpen(r.Source, r.Destination, Roi(r), r.Config.GetInt("Amount"), r.CancellationToken);
        r.Progress?.Report(1);
    }
}

public sealed class EdgeDetectClassicEffect : BoltEffect
{
    public EdgeDetectClassicEffect() => Add(EffectProperty.Angle("Angle", "Angle", 45.0));
    public override string Id => "pluginsbitbrushlx.boltbait.edgedetectclassic";
    public override string Name => "Edge Detect Classic";
    public override string Category => "Stylize";
    public override string Description => "Highlights edges in the direction of the chosen angle.";
    public override void Render(EffectRenderRequest r)
    {
        Classic.EdgeDetect(r.Source, r.Destination, Roi(r), r.Config.GetDouble("Angle"), r.CancellationToken);
        r.Progress?.Report(1);
    }
}

public sealed class DreamEffect : BoltEffect
{
    public DreamEffect()
    {
        Add(EffectProperty.Int("Radius", "Radius", 10, 0, 200));
        Add(EffectProperty.Bool("Vignette", "Add vignette", true));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.dream";
    public override string Name => "Dream";
    public override string Category => "Artistic";
    public override string Description => "A soft glow made by blurring the picture and blending it back, with an optional dark vignette.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        int radius = r.Config.GetInt("Radius");
        using var blurred = new Surface(r.Source.Width, r.Source.Height);
        Compat.GaussianBlur(r.Source, blurred, r.Source.Bounds, Math.Max(1, (int)(radius * 2.0 / 3.0)), r.CancellationToken);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
                r.Destination[x, y] = Compat.BlendOp(Compat.BlendMode.Screen, r.Source[x, y], blurred[x, y]);
        if (r.Config.GetBool("Vignette"))
        {
            using var vignette = new Surface(r.Source.Width, r.Source.Height);
            Classic.Vignette(r.Destination, vignette, roi, r.Roi.Intersect(r.Source.Bounds), ColorBgra.Black, 0.8, 0.3, r.CancellationToken);
            vignette.BlitTo(r.Destination, 0, 0);
        }
        r.Progress?.Report(1);
    }
}

public sealed class VignettePlusEffect : BoltEffect
{
    public VignettePlusEffect()
    {
        Add(EffectProperty.PaletteColorProperty("Color", "Vignette colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.Double("Radius", "Transition size", 0.5, 0.0, 1.0, 0.01));
        Add(EffectProperty.Double("Strength", "Strength", 0.5, 0.0, 1.0, 0.01));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.vignetteplus";
    public override string Name => "Vignette+";
    public override string Category => "Photo";
    public override string Description => "Fades the edges of the layer or selection towards a chosen colour.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        Classic.Vignette(r.Source, r.Destination, roi, r.Roi.Intersect(r.Source.Bounds), r.Config.GetColor("Color").WithAlpha(255), r.Config.GetDouble("Radius"), r.Config.GetDouble("Strength"), r.CancellationToken);
        r.Progress?.Report(1);
    }
}
