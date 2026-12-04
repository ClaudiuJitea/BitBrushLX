using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.ColorAccent;

public sealed class ColorAccentPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.coloraccent";
    public string Name => "Color Accent";
    public string Version => "1.0.0";
    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new ColorAccentEffect() };
}

public sealed class ColorAccentEffect : EffectBase
{
    public ColorAccentEffect()
    {
        Add(EffectProperty.Color("Color", "Color", new ColorBgra(0, 0, 255, 255)));
        Add(EffectProperty.Double("Tolerance", "Tolerance", 10, 0, 100, 1));
    }

    public override string Id => "pluginsbitbrushlx.coloraccent.accent";
    public override string Name => "Color Accent";
    public override string Category => "Color";
    public override bool IsAdjustment => true;
    public override string Description =>
        "Keeps pixels near the chosen hue and converts the rest to grayscale, with a soft tolerance band.";

    public override void Render(EffectRenderRequest request)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        EffectConfig config = request.Config;

        ColorBgra accent = config.GetColor("Color");
        double tolerance = config.GetDouble("Tolerance");
        float accentHue = Hue(accent.B, accent.G, accent.R);
        float maximumDistance = (float)tolerance * 0.03f;

        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;

        if (maximumDistance > 0f)
        {
            Parallel.For(0, dst.Length, new ParallelOptions { CancellationToken = request.CancellationToken }, i =>
            {
                ColorBgra pixel = src[i];
                float difference = MathF.Abs(accentHue - Hue(pixel.B, pixel.G, pixel.R));
                if (difference > 3f) difference = 6f - difference;

                int intensity = PortMath.IntensityByte(pixel);
                if (difference >= maximumDistance)
                {
                    dst[i] = new ColorBgra((byte)intensity, (byte)intensity, (byte)intensity, pixel.A);
                }
                else
                {
                    float t = difference / maximumDistance;
                    t *= t;
                    dst[i] = new ColorBgra(
                        PortMath.ToByte(pixel.B + (intensity - pixel.B) * t),
                        PortMath.ToByte(pixel.G + (intensity - pixel.G) * t),
                        PortMath.ToByte(pixel.R + (intensity - pixel.R) * t),
                        pixel.A);
                }
            });
        }
        else
        {
            Parallel.For(0, dst.Length, new ParallelOptions { CancellationToken = request.CancellationToken }, i =>
            {
                ColorBgra pixel = src[i];
                if (accentHue != Hue(pixel.B, pixel.G, pixel.R))
                {
                    int intensity = PortMath.IntensityByte(pixel);
                    dst[i] = new ColorBgra((byte)intensity, (byte)intensity, (byte)intensity, pixel.A);
                }
                else
                {
                    dst[i] = pixel;
                }
            });
        }

        request.Progress?.Report(1);
    }

    /// <summary>Hue in the original's 0..6 scale (Adjustments.Hue).</summary>
    private static float Hue(byte b, byte g, byte r)
    {
        byte max;
        byte min;
        if (b > g)
        {
            max = b;
            min = g;
        }
        else
        {
            max = g;
            min = b;
        }

        if (r > max)
        {
            return (float)(g - b) / (float)(r - min);
        }

        if (r < min)
        {
            min = r;
        }
        else if (max == min)
        {
            return 0f;
        }

        if (max == g)
        {
            return (float)(b - r) / (float)(max - min) + 2f;
        }

        return (float)(r - g) / (float)(max - min) - 2f;
    }
}
