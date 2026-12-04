using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.Monochromes;

public sealed class MonochromesPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.monochromes";
    public string Name => "Monochromes";
    public string Version => "1.0.0";
    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[]
    {
        new MonochromeLightEffect(),
        new MonochromePaintEffect(),
        new MonochromeRecolorEffect(),
        new CyanotypeEffect(),
    };
}

public sealed class MonochromeLightEffect : EffectBase
{
    public MonochromeLightEffect()
    {
        Add(EffectProperty.Color("Color", "Color", ColorBgra.White));
    }

    public override string Id => "pluginsbitbrushlx.monochromes.light";
    public override string Name => "Grayscale on Colored Paper";
    public override string Category => "Color";
    public override bool IsAdjustment => true;
    public override string Description => "Maps luminance onto a single colour, as if lit through a coloured filter.";

    public override void Render(EffectRenderRequest request)
    {
        ColorBgra color = request.Config.GetColor("Color");
        MonochromeMath.RenderAdditive(request, color);
    }
}

public sealed class MonochromePaintEffect : EffectBase
{
    public MonochromePaintEffect()
    {
        Add(EffectProperty.Color("Color", "Color", ColorBgra.Black));
    }

    public override string Id => "pluginsbitbrushlx.monochromes.paint";
    public override string Name => "Monochrome Ink on Paper";
    public override string Category => "Color";
    public override bool IsAdjustment => true;
    public override string Description => "Maps luminance onto a single ink colour with subtractive blending.";

    public override void Render(EffectRenderRequest request)
    {
        ColorBgra color = request.Config.GetColor("Color");
        MonochromeMath.RenderSubtractive(request, color);
    }
}

public sealed class CyanotypeEffect : EffectBase
{
    public override string Id => "pluginsbitbrushlx.monochromes.cyanotype";
    public override string Name => "Cyanotype";
    public override string Category => "Color";
    public override bool IsAdjustment => true;
    public override string Description => "Classic blueprint/cyanotype monochrome in deep Prussian blue.";

    public override void Render(EffectRenderRequest request)
    {
        MonochromeMath.RenderSubtractive(request, new ColorBgra(0x87, 0x3C, 0x0D, 0xFF));
    }
}

public sealed class MonochromeRecolorEffect : EffectBase
{
    public MonochromeRecolorEffect()
    {
        Add(EffectProperty.Color("Color", "Color", new ColorBgra(0xB0, 0xE0, 0xFF, 0xFF)));
    }

    public override string Id => "pluginsbitbrushlx.monochromes.recolor";
    public override string Name => "Monochrome Recolor";
    public override string Category => "Color";
    public override bool IsAdjustment => true;
    public override string Description => "Recolours the image through a black-to-colour-to-white ramp derived from the chosen colour.";

    public override void Render(EffectRenderRequest request)
    {
        ColorBgra color = request.Config.GetColor("Color");
        MonochromeMath.RenderRecolor(request, color);
    }
}

internal static class MonochromeMath
{
    private const float WeightB = 0.114f;
    private const float WeightG = 0.587f;
    private const float WeightR = 0.299f;

    public static void RenderAdditive(EffectRenderRequest request, ColorBgra color)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;

        Parallel.For(0, dst.Length, new ParallelOptions { CancellationToken = request.CancellationToken }, i =>
        {
            ColorBgra pixel = src[i];
            float intensity = WeightB * pixel.B + WeightG * pixel.G + WeightR * pixel.R;
            dst[i] = new ColorBgra(
                PortMath.ToByte(color.B * intensity / 255f),
                PortMath.ToByte(color.G * intensity / 255f),
                PortMath.ToByte(color.R * intensity / 255f),
                pixel.A);
        });

        request.Progress?.Report(1);
    }

    public static void RenderSubtractive(EffectRenderRequest request, ColorBgra color)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;

        byte invB = (byte)(255 - color.B);
        byte invG = (byte)(255 - color.G);
        byte invR = (byte)(255 - color.R);

        Parallel.For(0, dst.Length, new ParallelOptions { CancellationToken = request.CancellationToken }, i =>
        {
            ColorBgra pixel = src[i];
            float intensity = WeightB * (255 - pixel.B) + WeightG * (255 - pixel.G) + WeightR * (255 - pixel.R);
            dst[i] = new ColorBgra(
                (byte)(255 - PortMath.ToByte(invB * intensity / 255f)),
                (byte)(255 - PortMath.ToByte(invG * intensity / 255f)),
                (byte)(255 - PortMath.ToByte(invR * intensity / 255f)),
                pixel.A);
        });

        request.Progress?.Report(1);
    }

    public static void RenderRecolor(EffectRenderRequest request, ColorBgra color)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;

        var ramp = new ColorBgra[1024];
        var black = new Vec4(0, 0, 0);
        var white = new Vec4(255, 255, 255);
        var target = new Vec4(color.B, color.G, color.R);
        float position = (float)(PortMath.Intensity(color) * 1023.0);
        int split = Math.Clamp((int)position, 0, 1023);

        for (int i = 0; i < split; i++)
        {
            float t = position <= 0 ? 0 : i / position;
            ramp[i] = Vec4.Lerp(black, target, t).ToColor(255);
        }
        for (int i = split; i < 1024; i++)
        {
            float denominator = 1023f - position;
            float t = denominator <= 0 ? 1 : (i - position) / denominator;
            ramp[i] = Vec4.Lerp(target, white, Math.Clamp(t, 0f, 1f)).ToColor(255);
        }

        // Deviation: the original copies the alpha lane of the colour property into its LUT,
        // which can make the result fully opaque. Alpha is taken from the source pixel here.
        Parallel.For(0, dst.Length, new ParallelOptions { CancellationToken = request.CancellationToken }, i =>
        {
            ColorBgra pixel = src[i];
            int index = (7471 * pixel.B + 38470 * pixel.G + 19595 * pixel.R) >> 14;
            ColorBgra entry = ramp[index & 1023];
            dst[i] = new ColorBgra(entry.B, entry.G, entry.R, pixel.A);
        });

        request.Progress?.Report(1);
    }
}
