using BitBrush.Core;
using BitBrush.Imaging;

namespace PluginsBitBrushLX.DpyPack.Effects;

internal static class Tone
{
    /// <summary>Classic intensity (0.299 R + 0.587 G + 0.114 B), as the originals read luminosity.</summary>
    public static byte Intensity(ColorBgra c) => (byte)((299 * c.R + 587 * c.G + 114 * c.B) / 1000);

    public static byte Clamp(double v) => v >= 255 ? (byte)255 : v <= 0 ? (byte)0 : (byte)v;
}

/// <summary>
/// Black and Alpha+: turns the image into a solid-colour matte whose alpha follows darkness (or, inverted,
/// lightness), so a black-on-white drawing becomes black lines on transparency. The result is limited
/// by the pixel's own alpha, so transparent areas stay transparent.
/// </summary>
public sealed class BlackAndAlphaEffect : EffectBase
{
    public BlackAndAlphaEffect()
    {
        Add(EffectProperty.Int("R", "Red", 0, 0, 255));
        Add(EffectProperty.Int("G", "Green", 0, 0, 255));
        Add(EffectProperty.Int("B", "Blue", 0, 0, 255));
        Add(EffectProperty.Bool("Invert", "Invert (light areas stay)", false));
    }

    public override string Id => "pluginsbitbrushlx.dpy.blackandalpha";
    public override string Name => "Black and Alpha+";
    public override string Category => "Adjustments";
    public override string Description => "Turns dark areas into a solid colour and light areas into transparency (or the reverse), for lifting line art off its paper.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest request)
    {
        byte r = (byte)request.Config.GetInt("R");
        byte g = (byte)request.Config.GetInt("G");
        byte b = (byte)request.Config.GetInt("B");
        bool invert = request.Config.GetBool("Invert");
        MapPixels(request, (c, _, _) =>
        {
            int level = Tone.Intensity(c);
            int a = invert ? level : 255 - level;
            return new ColorBgra(b, g, r, (byte)((a * c.A + 127) / 255));
        });
    }
}

/// <summary>
/// Color Balance+: cyan/red, magenta/green and yellow/blue shifts aimed at the highlights, midtones or
/// shadows, with dpy's preserve-luminosity curves.
/// </summary>
public sealed class ColorBalancePlusEffect : EffectBase
{
    public ColorBalancePlusEffect()
    {
        Add(EffectProperty.Int("CyanRed", "Cyan / Red", 0, -100, 100));
        Add(EffectProperty.Int("MagentaGreen", "Magenta / Green", 0, -100, 100));
        Add(EffectProperty.Int("YellowBlue", "Yellow / Blue", 0, -100, 100));
        Add(EffectProperty.Enum("Tone", "Tone balance", 1, "Highlights", "Midtones", "Shadows"));
        Add(EffectProperty.Bool("PreserveLuminosity", "Preserve luminosity", true));
    }

    public override string Id => "pluginsbitbrushlx.dpy.colorbalance";
    public override string Name => "Color Balance+";
    public override string Category => "Adjustments";
    public override string Description => "Shifts colours toward red, green or blue (or their opposites) in the highlights, midtones or shadows.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest request)
    {
        double c1 = request.Config.GetInt("CyanRed");
        double c2 = request.Config.GetInt("MagentaGreen");
        double c3 = request.Config.GetInt("YellowBlue");
        int tone = request.Config.GetInt("Tone");
        bool preserve = request.Config.GetBool("PreserveLuminosity");

        // The transfer depends only on the channel value and the settings, so build three 256-entry tables
        // once instead of evaluating the power curves for every pixel.
        var lutR = new byte[256];
        var lutG = new byte[256];
        var lutB = new byte[256];
        for (int v = 0; v < 256; v++)
        {
            var (r, g, b) = Balance(v, v, v, c1, c2, c3, tone, preserve);
            lutR[v] = Tone.Clamp(r);
            lutG[v] = Tone.Clamp(g);
            lutB[v] = Tone.Clamp(b);
        }
        MapPixels(request, (c, _, _) => new ColorBgra(lutB[c.B], lutG[c.G], lutR[c.R], c.A));
    }

    // Every branch of the original changes each channel from that channel's own value, so the result for
    // (r, g, b) is the per-channel result for (r, r, r), (g, g, g) and (b, b, b): hence the lookup tables.
    private static (double R, double G, double B) Balance(double r, double g, double b,
        double a1, double a2, double a3, int tone, bool preserve)
    {
        switch (tone)
        {
            case 0: // highlights
                if (preserve)
                {
                    if (a1 <= a2 && a1 <= a3)
                    {
                        g = 255.0 / (255.0 - a2 + a1) * g;
                        b = 255.0 / (255.0 - a3 + a1) * b;
                    }
                    if (a2 < a1 && a2 <= a3)
                    {
                        r = 255.0 / (255.0 - a1 + a2) * r;
                        b = 255.0 / (255.0 - a3 + a2) * b;
                    }
                    if (a3 < a1 && a3 < a2)
                    {
                        r = 255.0 / (255.0 - a1 + a3) * r;
                        g = 255.0 / (255.0 - a2 + a3) * g;
                    }
                }
                else
                {
                    double y1 = Math.Pow(0.7, a1 / 100.0), y2 = Math.Pow(0.7, a2 / 100.0), y3 = Math.Pow(0.7, a3 / 100.0);
                    r = 255.0 * Math.Pow(Math.Min(1, r / (255.0 - Math.Max(0, a1))), y1);
                    g = 255.0 * Math.Pow(Math.Min(1, g / (255.0 - Math.Max(0, a2))), y2);
                    b = 255.0 * Math.Pow(Math.Min(1, b / (255.0 - Math.Max(0, a3))), y3);
                }
                break;

            case 1: // midtones
                a1 /= 100.0; a2 /= 100.0; a3 /= 100.0;
                if (preserve)
                {
                    if (a1 != 0)
                    {
                        double y1 = Math.Pow(0.6, a1), y2 = Math.Pow(0.6, -a1 / 2.0);
                        r = 255.0 * Math.Pow(r / 255.0, y1);
                        g = 255.0 * Math.Pow(g / 255.0, y2);
                        b = 255.0 * Math.Pow(b / 255.0, y2);
                    }
                    if (a2 != 0)
                    {
                        double y1 = Math.Pow(0.6, -a2 / 2.0), y2 = Math.Pow(0.6, a2);
                        r = 255.0 * Math.Pow(r / 255.0, y1);
                        g = 255.0 * Math.Pow(g / 255.0, y2);
                        b = 255.0 * Math.Pow(b / 255.0, y1);
                    }
                    if (a3 != 0)
                    {
                        double y1 = Math.Pow(0.6, -a3 / 2.0), y3 = Math.Pow(0.6, a3);
                        r = 255.0 * Math.Pow(r / 255.0, y1);
                        g = 255.0 * Math.Pow(g / 255.0, y1);
                        b = 255.0 * Math.Pow(b / 255.0, y3);
                    }
                }
                else
                {
                    r = 255.0 * Math.Pow(r / 255.0, Math.Pow(0.5, a1));
                    g = 255.0 * Math.Pow(g / 255.0, Math.Pow(0.5, a2));
                    b = 255.0 * Math.Pow(b / 255.0, Math.Pow(0.5, a3));
                }
                break;

            default: // shadows
                if (preserve)
                {
                    if (a1 >= a2 && a1 >= a3)
                    {
                        g = 255.0 / (255.0 - a1 + a2) * (g - a1 + a2);
                        b = 255.0 / (255.0 - a1 + a3) * (b - a1 + a3);
                    }
                    if (a2 > a1 && a2 >= a3)
                    {
                        r = 255.0 / (255.0 - a2 + a1) * (r - a2 + a1);
                        b = 255.0 / (255.0 - a2 + a3) * (b - a2 + a3);
                    }
                    if (a3 > a1 && a3 > a2)
                    {
                        r = 255.0 / (255.0 - a3 + a1) * (r - a3 + a1);
                        g = 255.0 / (255.0 - a3 + a2) * (g - a3 + a2);
                    }
                }
                else
                {
                    r = 255.0 * Math.Pow(r / 255.0, Math.Pow(a1 >= 0 ? 0.7 : 3.0, Math.Abs(a1) / 100.0));
                    g = 255.0 * Math.Pow(g / 255.0, Math.Pow(a2 >= 0 ? 0.7 : 3.0, Math.Abs(a2) / 100.0));
                    b = 255.0 * Math.Pow(b / 255.0, Math.Pow(a3 >= 0 ? 0.7 : 3.0, Math.Abs(a3) / 100.0));
                }
                break;
        }
        return (r, g, b);
    }
}

/// <summary>Metallize: maps brightness through a sine wave for a polished-metal look, in grey or colour.</summary>
public sealed class MetallizeEffect : EffectBase
{
    public MetallizeEffect()
    {
        Add(EffectProperty.Angle("Angle", "Angle of start", 0, 0, 360));
        Add(EffectProperty.Enum("Type", "Bands", 2, "1", "3", "5", "6"));
        Add(EffectProperty.Bool("GrayScale", "Gray scale", true));
        Add(EffectProperty.Enum("ColorMode", "Color mode", 0, "Luminosity", "RGB").DisabledIf("GrayScale", true));
    }

    public override string Id => "pluginsbitbrushlx.dpy.metallize";
    public override string Name => "Metallize";
    public override string Category => "Color";
    public override string Description => "Maps brightness through a sine wave for a polished metal look, in grey, on the luminosity or per colour channel.";

    public override void Render(EffectRenderRequest request)
    {
        double angle = request.Config.GetDouble("Angle");
        int type = request.Config.GetInt("Type");
        bool gray = request.Config.GetBool("GrayScale");
        int colorMode = request.Config.GetInt("ColorMode");
        double period = type switch { 0 => 255.0, 1 => 85.0, 2 => 51.0, _ => 42.5 };
        double phase = Math.PI * angle / 180.0 - Math.PI / 2.0;
        var wave = new double[256];
        for (int v = 0; v < 256; v++) wave[v] = 127.5 * Math.Sin(Math.PI / period * v + phase) + 127.5;

        MapPixels(request, (c, _, _) =>
        {
            if (gray)
            {
                byte v = Tone.Clamp(wave[Tone.Intensity(c)]);
                return new ColorBgra(v, v, v, c.A);
            }
            if (colorMode == 0)
            {
                int lum = Tone.Intensity(c);
                double delta = wave[lum] - lum;
                return new ColorBgra(Tone.Clamp(c.B + delta), Tone.Clamp(c.G + delta), Tone.Clamp(c.R + delta), c.A);
            }
            return new ColorBgra(Tone.Clamp(wave[c.B]), Tone.Clamp(wave[c.G]), Tone.Clamp(wave[c.R]), c.A);
        });
    }
}

/// <summary>
/// Multi-Threshold: pixels darker than the threshold (on the luminosity or one channel) become black; the
/// rest become white, or with Multi-Threshold a see-through copy of the original at the chosen opacity.
/// </summary>
public sealed class MultiThresholdEffect : EffectBase
{
    public MultiThresholdEffect()
    {
        Add(EffectProperty.Int("Threshold", "Threshold level", 128, 1, 255));
        Add(EffectProperty.Enum("Channel", "Channel", 0, "Luminosity", "Red", "Green", "Blue"));
        Add(EffectProperty.Bool("Multi", "Multi-Threshold", true));
        Add(EffectProperty.Int("Opacity", "Opacity above the threshold", 0, 0, 255).EnabledIf("Multi", true));
    }

    public override string Id => "pluginsbitbrushlx.dpy.multithreshold";
    public override string Name => "Multi-Threshold";
    public override string Category => "Color";
    public override string Description => "Turns pixels darker than the threshold black and the rest white, or a see-through copy of the original, for stacking threshold layers.";

    public override void Render(EffectRenderRequest request)
    {
        int threshold = request.Config.GetInt("Threshold");
        int channel = request.Config.GetInt("Channel");
        bool multi = request.Config.GetBool("Multi");
        int opacity = request.Config.GetInt("Opacity");
        MapPixels(request, (c, _, _) =>
        {
            int level = channel switch { 1 => c.R, 2 => c.G, 3 => c.B, _ => Tone.Intensity(c) };
            ColorBgra result;
            if (level < threshold) result = new ColorBgra(0, 0, 0, 255);
            else if (!multi) result = new ColorBgra(255, 255, 255, 255);
            else result = new ColorBgra(c.B, c.G, c.R, (byte)opacity);
            // Transparent areas of the layer stay transparent.
            return result.WithAlpha((byte)((result.A * c.A + 127) / 255));
        });
    }
}
