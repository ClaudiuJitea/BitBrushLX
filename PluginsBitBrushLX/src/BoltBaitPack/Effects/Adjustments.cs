using BitBrush.Core;
using BitBrush.Imaging;
using PluginsBitBrushLX.BoltBaitPack.Support;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Effects;

public sealed class ColorBalanceEffect : BoltEffect
{
    public ColorBalanceEffect()
    {
        Add(EffectProperty.Int("CyanRed", "Cyan / Red", 0, -100, 100));
        Add(EffectProperty.Int("MagentaGreen", "Magenta / Green", 0, -100, 100));
        Add(EffectProperty.Int("YellowBlue", "Yellow / Blue", 0, -100, 100));
        Add(EffectProperty.Int("Brightness", "Brightness", 0, -100, 100));
        Add(EffectProperty.Int("Contrast", "Contrast", 0, -100, 100));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.colorbalance";
    public override string Name => "Color Balance";
    public override string Category => "Adjustments";
    public override bool IsAdjustment => true;
    public override string Description => "Shifts colour balance along the cyan–red, magenta–green and yellow–blue axes, then brightness and contrast.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        int a1 = r.Config.GetInt("CyanRed"), a2 = r.Config.GetInt("MagentaGreen"), a3 = r.Config.GetInt("YellowBlue");
        int brightness = r.Config.GetInt("Brightness"), contrast = r.Config.GetInt("Contrast");
        using var baseSurface = new Surface(r.Source.Width, r.Source.Height);
        Compat.BrightnessContrast(r.Source, baseSurface, roi, brightness, contrast);
        float x1 = a1 / 255f, x2 = a2 / 255f, x3 = a3 / 255f;
        float h1 = x1 / 2, h2 = x2 / 2, h3 = x3 / 2;
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = baseSurface[x, y];
                float rr = c.R / 255f + x1 - h2 - h3;
                float gg = c.G / 255f - h1 + x2 - h3;
                float bb = c.B / 255f - h1 - h2 + x3;
                r.Destination[x, y] = new ColorBgra(
                    (byte)Math.Clamp((int)Math.Round(bb * 255), 0, 255),
                    (byte)Math.Clamp((int)Math.Round(gg * 255), 0, 255),
                    (byte)Math.Clamp((int)Math.Round(rr * 255), 0, 255),
                    c.A);
            }
        r.Progress?.Report(1);
    }
}

public sealed class CombinedAdjustmentsEffect : BoltEffect
{
    public CombinedAdjustmentsEffect()
    {
        Add(EffectProperty.Enum("Conversion", "Convert to", 0, "None", "Sepia", "Black and white"));
        Add(EffectProperty.Int("Brightness", "Brightness", 0, -100, 100));
        Add(EffectProperty.Int("Contrast", "Contrast", 0, -100, 100));
        Add(EffectProperty.Int("Hue", "Hue", 0, -180, 180));
        Add(EffectProperty.Int("Saturation", "Saturation", 100, 0, 200));
        Add(EffectProperty.Int("Lightness", "Lightness", 0, -100, 100));
        Add(EffectProperty.Double("Temperature", "Temperature", 0.0, -1.0, 1.0, 0.01));
        Add(EffectProperty.Double("Tint", "Tint", 0.0, -1.0, 1.0, 0.01));
        Add(EffectProperty.Bool("Invert", "Invert", false));
        Add(EffectProperty.Bool("Preview", "Preview original", false));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.combinedadjustments";
    public override string Name => "Combined Adjustments";
    public override string Category => "Adjustments";
    public override bool IsAdjustment => true;
    public override string Description => "One pass through conversion, brightness/contrast, hue/saturation/lightness, temperature/tint and invert.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        if (r.Config.GetBool("Preview")) { Copy(r); r.Progress?.Report(1); return; }
        int conversion = r.Config.GetInt("Conversion");
        int brightness = r.Config.GetInt("Brightness"), contrast = r.Config.GetInt("Contrast");
        double hue = r.Config.GetInt("Hue");
        double sat = r.Config.GetInt("Saturation") / 100.0;
        double light = r.Config.GetInt("Lightness") / 100.0;
        double temp = r.Config.GetDouble("Temperature"), tint = r.Config.GetDouble("Tint");
        bool invert = r.Config.GetBool("Invert");

        using var stage = new Surface(r.Source.Width, r.Source.Height);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = r.Source[x, y];
                if (conversion == 1)
                {
                    double rr = Math.Min(255, 0.393 * c.R + 0.769 * c.G + 0.189 * c.B);
                    double gg = Math.Min(255, 0.349 * c.R + 0.686 * c.G + 0.168 * c.B);
                    double bb = Math.Min(255, 0.272 * c.R + 0.534 * c.G + 0.131 * c.B);
                    c = new ColorBgra((byte)bb, (byte)gg, (byte)rr, c.A);
                }
                else if (conversion == 2)
                {
                    byte v = (byte)((c.R * 299 + c.G * 587 + c.B * 114) / 1000);
                    c = new ColorBgra(v, v, v, c.A);
                }
                stage[x, y] = c;
            }
        using var bright = new Surface(r.Source.Width, r.Source.Height);
        Compat.BrightnessContrast(stage, bright, roi, brightness, contrast);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = bright[x, y];
                c = PdnColor.SetHueSaturationLightness(c, hue, sat, light);
                c = PdnColor.TemperatureTint(c, temp, tint);
                if (invert) c = PdnColor.Invert(c);
                r.Destination[x, y] = c;
            }
        r.Progress?.Report(1);
    }
}

public sealed class HueSaturationPlusEffect : BoltEffect
{
    public HueSaturationPlusEffect()
    {
        Add(EffectProperty.Int("FromHue", "From hue", 0, 0, 360));
        Add(EffectProperty.Int("ToHue", "To hue", 360, 0, 360));
        Add(EffectProperty.Bool("AlsoGray", "Also change grays", false));
        Add(EffectProperty.Int("FromSat", "From saturation", 0, 0, 100));
        Add(EffectProperty.Int("ToSat", "To saturation", 100, 0, 100));
        Add(EffectProperty.Int("FromLight", "From lightness", 0, 0, 100));
        Add(EffectProperty.Int("ToLight", "To lightness", 100, 0, 100));
        Add(EffectProperty.Int("Brightness", "Brightness", 0, -100, 100));
        Add(EffectProperty.Int("Contrast", "Contrast", 0, -100, 100));
        Add(EffectProperty.Int("Hue", "Hue shift", 0, -180, 180));
        Add(EffectProperty.Int("Saturation", "Saturation", 100, 0, 200));
        Add(EffectProperty.Int("Temperature", "Temperature", 0, -100, 100));
        Add(EffectProperty.Int("Tint", "Tint", 0, -100, 100));
        Add(EffectProperty.Int("Transparency", "Transparency", 0, -100, 100));
        Add(EffectProperty.Bool("Preview", "Preview original", false));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.huesatplus";
    public override string Name => "Hue / Saturation+";
    public override string Category => "Adjustments";
    public override bool IsAdjustment => true;
    public override string Description => "Adjusts only pixels whose hue, saturation and lightness fall inside a chosen range.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        if (r.Config.GetBool("Preview")) { Copy(r); r.Progress?.Report(1); return; }
        double fromHue = r.Config.GetInt("FromHue") / 360.0, toHue = r.Config.GetInt("ToHue") / 360.0;
        bool alsoGray = r.Config.GetBool("AlsoGray");
        double fromSat = Math.Min(r.Config.GetInt("FromSat"), r.Config.GetInt("ToSat")) / 100.0;
        double toSat = Math.Max(r.Config.GetInt("FromSat"), r.Config.GetInt("ToSat")) / 100.0;
        double fromLight = Math.Min(r.Config.GetInt("FromLight"), r.Config.GetInt("ToLight")) / 100.0;
        double toLight = Math.Max(r.Config.GetInt("FromLight"), r.Config.GetInt("ToLight")) / 100.0;
        int contrast = r.Config.GetInt("Contrast");
        double hue = r.Config.GetInt("Hue");
        double sat = r.Config.GetInt("Saturation") / 100.0;
        double light = r.Config.GetInt("Brightness") / 100.0;
        double temp = r.Config.GetInt("Temperature") / 100.0;
        double tint = r.Config.GetInt("Tint") / 100.0;
        double transparency = r.Config.GetInt("Transparency") / 100.0;

        using var adjusted = new Surface(r.Source.Width, r.Source.Height);
        Compat.BrightnessContrast(r.Source, adjusted, roi, 0, contrast);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var original = r.Source[x, y];
                var c = PdnColor.SetHueSaturationLightness(adjusted[x, y], hue, sat, light);
                c = PdnColor.TemperatureTint(c, temp, tint);
                var (h, s, l) = PdnColor.ToHsl(original);
                bool gray = Math.Abs(original.R - original.G) < 2 && Math.Abs(original.R - original.B) < 2 && Math.Abs(original.G - original.B) < 2;
                bool inRange;
                if (fromHue > toHue) inRange = !(h < fromHue || h > toHue);
                else inRange = h > fromHue && h < toHue;
                if (!gray && (s < fromSat || s > toSat || l < fromLight || l > toLight)) inRange = false;
                if (gray && !alsoGray) inRange = false;
                if (gray && alsoGray) inRange = true;
                var result = inRange ? c : original;
                if (inRange && transparency != 0)
                {
                    double a = result.A / 255.0;
                    a = transparency > 0 ? a + (1.0 - a) * transparency : a + a * transparency;
                    result = result.WithAlpha((byte)Math.Clamp((int)Math.Round(a * 255), 0, 255));
                }
                r.Destination[x, y] = result;
            }
        r.Progress?.Report(1);
    }
}

public sealed class BlackAndWhitePlusEffect : BoltEffect
{
    private static readonly string[] BlendNames = { "None", "Multiply", "Screen", "Darken", "Lighten", "Dissolve", "Color Burn", "Linear Burn", "Darker Color", "Lighter Color", "Color Dodge", "Linear Dodge", "Overlay", "Soft Light", "Hard Light", "Vivid Light", "Linear Light", "Pin Light", "Hard Mix", "Difference", "Exclusion", "Hue", "Saturation", "Color", "Luminosity", "Subtract", "Division" };

    public BlackAndWhitePlusEffect()
    {
        Add(EffectProperty.Enum("Method", "Conversion", 0, "Paint.NET", "Luminosity", "Average", "Lightness", "Maximum", "Minimum"));
        Add(EffectProperty.Int("Brightness", "Brightness", 0, -100, 100));
        Add(EffectProperty.Int("Contrast", "Contrast", 0, -100, 100));
        Add(EffectProperty.Enum("Blend", "Blend with colour", 0, BlendNames));
        Add(EffectProperty.PaletteColorProperty("BlendColor", "Colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.Bool("SwapInputs", "Swap blend inputs", false));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.bandwplus";
    public override string Name => "Black and White+";
    public override string Category => "Adjustments";
    public override bool IsAdjustment => true;
    public override string Description => "Converts to monochrome with six formulas, then optionally blends a tint over the result.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        int method = r.Config.GetInt("Method");
        using var stage = new Surface(r.Source.Width, r.Source.Height);
        Compat.BrightnessContrast(r.Source, stage, roi, r.Config.GetInt("Brightness"), r.Config.GetInt("Contrast"));
        int blend = r.Config.GetInt("Blend") - 1;
        var tint = r.Config.GetColor("BlendColor").WithAlpha(255);
        bool swap = r.Config.GetBool("SwapInputs");
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = stage[x, y];
                double b = c.B, g = c.G, rr = c.R;
                double shade = method switch
                {
                    1 => 0.2126 * rr + 0.7152 * g + 0.0722 * b,
                    2 => (rr + g + b) / 3.0,
                    3 => (Math.Max(rr, Math.Max(g, b)) + Math.Min(rr, Math.Min(g, b))) / 2.0,
                    4 => Math.Max(rr, Math.Max(g, b)),
                    5 => Math.Min(rr, Math.Min(g, b)),
                    _ => 0.299 * rr + 0.587 * g + 0.114 * b,
                };
                var gray = new ColorBgra((byte)shade, (byte)shade, (byte)shade, c.A);
                if (blend >= 0)
                {
                    var bottom = swap ? gray : tint;
                    var top = swap ? tint : gray;
                    gray = BlendSolid(bottom, top, blend);
                }
                gray = gray.WithAlpha(r.Source[x, y].A);
                r.Destination[x, y] = gray;
            }
        r.Progress?.Report(1);
    }

    private static ColorBgra BlendSolid(ColorBgra bottom, ColorBgra top, int mode)
    {
        int b = bottom.B, g = bottom.G, rr = bottom.R, a = bottom.A;
        int tb = top.B, tg = top.G, tr = top.R;
        int Channel(int x, int y) => mode switch
        {
            0 => x * y / 255,
            1 => 255 - ((255 - x) * (255 - y) / 255),
            2 => Math.Min(x, y),
            3 => Math.Max(x, y),
            4 => (x + y) / 2,
            5 => y == 0 ? 0 : Math.Max(0, 255 - (255 - x) * 255 / y),
            6 => Math.Max(0, x + y - 255),
            7 => x < y ? x : y,
            8 => x > y ? x : y,
            9 => y == 255 ? 255 : Math.Min(255, x * 255 / (255 - y)),
            10 => Math.Min(255, x + y),
            11 => x < 128 ? 2 * x * y / 255 : 255 - 2 * (255 - x) * (255 - y) / 255,
            12 => (x * y + x * x * (255 - y) / 255) / 255,
            13 => (x * y + y * y * (255 - x) / 255) / 255,
            14 => y < 128 ? 2 * x * y / 255 : 255 - 2 * (255 - x) * (255 - y) / 255,
            15 => x < 128 ? 2 * x * y / 255 : 255 - 2 * (255 - x) * (255 - y) / 255,
            16 => y < 128 ? 2 * x * y / 255 : 255 - 2 * (255 - x) * (255 - y) / 255,
            17 => y < 128 ? Math.Min(x, 2 * y) : Math.Max(x, 2 * y - 255),
            18 => Math.Abs(x - y),
            19 => x + y - 2 * x * y / 255,
            20 => x,
            21 => x,
            22 => x,
            23 => x,
            24 => Math.Max(0, x - y),
            25 => y == 0 ? 255 : Math.Min(255, x * 255 / y),
            _ => y,
        };
        return new ColorBgra((byte)Channel(b, tb), (byte)Channel(g, tg), (byte)Channel(rr, tr), (byte)a);
    }
}

public sealed class TransparencyEffect : BoltEffect
{
    public TransparencyEffect()
    {
        Add(EffectProperty.Int("AlphaAdjustment", "Alpha adjustment", 0, -100, 100));
        Add(EffectProperty.Bool("Ignore", "Ignore fully transparent pixels", false));
        Add(EffectProperty.Bool("Replace", "Fill transparent pixels with secondary colour", false));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.transparency";
    public override string Name => "Transparency";
    public override string Category => "Adjustments";
    public override bool IsAdjustment => true;
    public override string Description => "Raises or lowers alpha, optionally leaving empty pixels alone or filling them with the secondary colour.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        int adjustment = r.Config.GetInt("AlphaAdjustment");
        bool ignore = r.Config.GetBool("Ignore");
        bool replace = r.Config.GetBool("Replace");
        var fill = EffectEnvironment.SecondaryColor.WithAlpha(255);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = r.Source[x, y];
                if (ignore && c.A == 0) { r.Destination[x, y] = c; continue; }
                if (replace && c.A == 0) c = fill;
                double a = c.A;
                if (adjustment > 0) a += (255.0 - a) * (adjustment / 100.0);
                else a += a * (adjustment / 100.0);
                r.Destination[x, y] = c.WithAlpha((byte)Math.Clamp((int)Math.Round(a), 0, 255));
            }
        r.Progress?.Report(1);
    }
}

public sealed class PhotoAdjustmentsEffect : BoltEffect
{
    public PhotoAdjustmentsEffect()
    {
        Add(EffectProperty.Int("ShadowRecovery", "Shadow recovery", 100, 0, 200));
        Add(EffectProperty.Int("Brightness", "Brightness", 0, -100, 100));
        Add(EffectProperty.Int("Contrast", "Contrast", 0, -100, 100));
        Add(EffectProperty.Int("Temperature", "Temperature", 0, -100, 100));
        Add(EffectProperty.Int("Tint", "Tint", 0, -100, 100));
        Add(EffectProperty.Int("Saturation", "Saturation", 0, -100, 100));
        Add(EffectProperty.Int("DynamicRange", "Dynamic range", 0, 0, 100));
        Add(EffectProperty.Bool("PreviewOriginal", "Preview original", false));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.photoadjustments";
    public override string Name => "Combined Photo Effects";
    public override string Category => "Photo";
    public override string Description => "Shadow recovery and a film-style tone curve, followed by brightness, contrast, temperature, tint, saturation and dynamic range.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        if (r.Config.GetBool("PreviewOriginal")) { Copy(r); r.Progress?.Report(1); return; }
        int shadow = r.Config.GetInt("ShadowRecovery");
        int brightness = r.Config.GetInt("Brightness");
        int contrast = r.Config.GetInt("Contrast");
        double temp = r.Config.GetInt("Temperature") / 100.0;
        double tint = r.Config.GetInt("Tint") / 100.0;
        double sat = (100 + r.Config.GetInt("Saturation")) / 100.0;
        int dyn = r.Config.GetInt("DynamicRange");

        using var blur = new Surface(r.Source.Width, r.Source.Height);
        Compat.GaussianBlur(r.Source, blur, r.Source.Bounds, 12, r.CancellationToken);
        using var tone = new Surface(r.Source.Width, r.Source.Height);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var s = r.Source[x, y];
                var m = blur[x, y];
                double num4 = (m.R + m.G + m.B) / 3.0;
                double num5 = s.R, num6 = s.G, num7 = s.B;
                double num24 = (num5 + num6 + num7) / 3.0;
                double num25 = (num4 - num24) * 50.0 / 100.0;
                double num26 = num24 + num25;
                double num34 = (m.R + m.G + m.B) / 3.0;
                // Shadow recovery lifts only dark pixels in dark surroundings: the lift grows as the pixel gets
                // darker (num38/num39) and is weighted by how dark the blurred neighbourhood is (0..1). With
                // recovery at 0 the gain is exactly 1, so the remaining adjustments see the untouched picture.
                double num38 = Math.Max(0, 50.0 / (num26 + 10.0) - 0.3 * (1.0 + (100.0 - 0.0) * 2.0 / 100.0));
                double num39 = Math.Min((75.0 / 10.0 + 1.0) / 3.0, num38);
                double darkness = 1.0 - num34 / 255.0;
                double num41 = 1.0 + num39 * darkness * (shadow / 100.0);
                double r1 = num5 + num24 * (num41 - 1.0);
                double r2 = num5 * num41 - r1;
                double rr = r1 + r2;
                double g1 = num6 + num24 * (num41 - 1.0);
                double g2 = num6 * num41 - g1;
                double gg = g1 + g2;
                double b1 = num7 + num24 * (num41 - 1.0);
                double b2 = num7 * num41 - b1;
                double bb = b1 + b2;
                tone[x, y] = new ColorBgra(
                    (byte)Math.Clamp((int)Math.Round(bb), 0, 255),
                    (byte)Math.Clamp((int)Math.Round(gg), 0, 255),
                    (byte)Math.Clamp((int)Math.Round(rr), 0, 255),
                    s.A);
            }
        using var adjusted = new Surface(r.Source.Width, r.Source.Height);
        Compat.BrightnessContrast(tone, adjusted, roi, brightness, contrast);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = adjusted[x, y];
                c = PdnColor.TemperatureTint(c, temp, tint);
                c = PdnColor.SetHueSaturationLightness(c, 0, sat, 0);
                if (dyn > 0)
                {
                    double t = dyn / 100.0;
                    var hi = PdnColor.SetHueSaturationLightness(c, 0, 1.0 + t, 0);
                    c = ColorBgra.Lerp(c, hi, t);
                }
                r.Destination[x, y] = c;
            }
        r.Progress?.Report(1);
    }
}
