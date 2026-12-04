using BitBrush.Core;

namespace BitBrush.Imaging;

/// <summary>
/// Adjustments. The transfer functions are the published classic formulas.
/// </summary>
public sealed class InvertColorsEffect : EffectBase
{
    public InvertColorsEffect()
    {
        Add(EffectProperty.Int("Amount", "Amount", 100, 0, 100, "%"));
        Add(EffectProperty.Bool("InvertRed", "Invert Red", true));
        Add(EffectProperty.Bool("InvertGreen", "Invert Green", true));
        Add(EffectProperty.Bool("InvertBlue", "Invert Blue", true));
    }

    public override string Id => "invert-colors";
    public override string Name => "Invert Colors";
    public override string Category => "Adjustments";
    public override string Description => "Inverts selected RGB color channels with adjustable intensity.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        double amount = r.Config.GetInt("Amount") / 100.0;
        bool invR = r.Config.GetBool("InvertRed");
        bool invG = r.Config.GetBool("InvertGreen");
        bool invB = r.Config.GetBool("InvertBlue");
        if (amount >= 1.0 && invR && invG && invB)
        {
            MapPixels(r, (c, _, _) => new ColorBgra((byte)(255 - c.B), (byte)(255 - c.G), (byte)(255 - c.R), c.A));
            return;
        }
        MapPixels(r, (c, _, _) => new ColorBgra(
            invB ? ByteMath.Clamp(c.B + (255 - 2 * c.B) * amount) : c.B,
            invG ? ByteMath.Clamp(c.G + (255 - 2 * c.G) * amount) : c.G,
            invR ? ByteMath.Clamp(c.R + (255 - 2 * c.R) * amount) : c.R,
            c.A));
    }
}

public sealed class InvertAlphaEffect : EffectBase
{
    public InvertAlphaEffect()
    {
        Add(EffectProperty.Int("Amount", "Amount", 100, 0, 100, "%"));
        Add(EffectProperty.Bool("PreserveZeroAlpha", "Preserve zero-alpha pixels", false));
    }

    public override string Id => "invert-alpha";
    public override string Name => "Invert Alpha";
    public override string Category => "Adjustments";
    public override string Description => "Inverts the alpha transparency channel.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        double amount = r.Config.GetInt("Amount") / 100.0;
        bool preserveZero = r.Config.GetBool("PreserveZeroAlpha");
        if (amount >= 1.0 && !preserveZero)
        {
            MapPixels(r, (c, _, _) => c.WithAlpha((byte)(255 - c.A)));
            return;
        }
        MapPixels(r, (c, _, _) =>
        {
            if (preserveZero && c.A == 0) return c;
            byte a = ByteMath.Clamp(c.A + (255 - 2 * c.A) * amount);
            return c.WithAlpha(a);
        });
    }
}

public sealed class BlackAndWhiteEffect : EffectBase
{
    public BlackAndWhiteEffect()
    {
        Add(EffectProperty.Int("Intensity", "Intensity", 100, 0, 100, "%"));
        Add(EffectProperty.Int("RedWeight", "Red weight", 100, 0, 200, "%"));
        Add(EffectProperty.Int("GreenWeight", "Green weight", 100, 0, 200, "%"));
        Add(EffectProperty.Int("BlueWeight", "Blue weight", 100, 0, 200, "%"));
    }

    public override string Id => "black-and-white";
    public override string Name => "Black and White";
    public override string Category => "Adjustments";
    public override string Description => "Converts the image to monochrome using weighted RGB channel mixing.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        int intensityPct = r.Config.GetInt("Intensity");
        int rw = r.Config.GetInt("RedWeight");
        int gw = r.Config.GetInt("GreenWeight");
        int bw = r.Config.GetInt("BlueWeight");
        if (intensityPct == 100 && rw == 100 && gw == 100 && bw == 100)
        {
            MapPixels(r, (c, _, _) =>
            {
                byte v = EffectMath.ToByte(EffectMath.Luminance(c) * 255);
                return new ColorBgra(v, v, v, c.A);
            });
            return;
        }
        double wr = 0.2126 * (rw / 100.0);
        double wg = 0.7152 * (gw / 100.0);
        double wb = 0.0722 * (bw / 100.0);
        double sum = wr + wg + wb;
        double amount = intensityPct / 100.0;
        MapPixels(r, (c, _, _) =>
        {
            double lum = sum > 1e-6 ? (wr * c.R + wg * c.G + wb * c.B) / (sum * 255.0) : EffectMath.Luminance(c);
            byte gray = EffectMath.ToByte(lum * 255);
            if (amount >= 1.0) return new ColorBgra(gray, gray, gray, c.A);
            return new ColorBgra(
                ByteMath.Clamp(c.B + (gray - c.B) * amount),
                ByteMath.Clamp(c.G + (gray - c.G) * amount),
                ByteMath.Clamp(c.R + (gray - c.R) * amount),
                c.A);
        });
    }
}

public sealed class SepiaEffect : EffectBase
{
    public SepiaEffect() => Add(EffectProperty.Int("Intensity", "Intensity", 50, 0, 100));
    public override string Id => "sepia";
    public override string Name => "Sepia";
    public override string Category => "Adjustments";
    public override string Description => "Tones the picture in warm brown like an old photograph; Intensity blends between the original and full sepia.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        double amount = r.Config.GetInt("Intensity") / 100.0;
        MapPixels(r, (c, _, _) =>
        {
            double y = EffectMath.Luminance(c) * 255;
            double sr = Math.Min(255, y * 1.07 + 24);
            double sg = Math.Min(255, y * 0.94 + 12);
            double sb = Math.Min(255, y * 0.78);
            return ColorBgra.FromNormalized(
                (c.R / 255.0) * (1 - amount) + (sr / 255.0) * amount,
                (c.G / 255.0) * (1 - amount) + (sg / 255.0) * amount,
                (c.B / 255.0) * (1 - amount) + (sb / 255.0) * amount, c.A);
        });
    }
}

public sealed class ExposureEffect : EffectBase
{
    public ExposureEffect() => Add(EffectProperty.Int("Exposure", "Exposure", 0, -200, 200));
    public override string Id => "exposure";
    public override string Name => "Exposure";
    public override string Category => "Adjustments";
    public override string Description => "Brightens or darkens the picture as if the camera exposure had been changed, in stops.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        double factor = Math.Pow(2, r.Config.GetInt("Exposure") / 100.0);
        MapPixels(r, (c, _, _) => new ColorBgra(
            ByteMath.Clamp(c.B * factor), ByteMath.Clamp(c.G * factor), ByteMath.Clamp(c.R * factor), c.A));
    }
}

public sealed class BrightnessContrastEffect : EffectBase
{
    public BrightnessContrastEffect()
    {
        Add(EffectProperty.Int("Brightness", "Brightness", 0, -100, 100));
        Add(EffectProperty.Int("Contrast", "Contrast", 0, -100, 100));
    }

    public override string Id => "brightness-contrast";
    public override string Name => "Brightness / Contrast";
    public override string Category => "Adjustments";
    public override string Description => "Raises or lowers overall brightness and stretches or flattens contrast.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        double brightness = r.Config.GetInt("Brightness") / 100.0;
        double contrast = r.Config.GetInt("Contrast") / 100.0;
        double c = contrast >= 0 ? 1.0 / Math.Max(0.01, 1.0 - contrast) : 1.0 + contrast;
        MapPixels(r, (px, _, _) =>
        {
            double Apply(double v)
            {
                v = v / 255.0 + brightness;
                v = (v - 0.5) * c + 0.5;
                return Math.Clamp(v, 0, 1);
            }
            return ColorBgra.FromNormalized(Apply(px.R), Apply(px.G), Apply(px.B), px.A);
        });
    }
}

public sealed class HueSaturationEffect : EffectBase
{
    public HueSaturationEffect()
    {
        Add(EffectProperty.Int("Hue", "Hue", 0, -180, 180));
        Add(EffectProperty.Int("Saturation", "Saturation", 100, 0, 200));
        Add(EffectProperty.Int("Lightness", "Lightness", 0, -100, 100));
    }

    public override string Id => "hue-saturation";
    public override string Name => "Hue / Saturation";
    public override string Category => "Adjustments";
    public override string Description => "Rotates all hues, and raises or lowers colour saturation and lightness.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        double hue = r.Config.GetInt("Hue") / 360.0;
        double sat = r.Config.GetInt("Saturation") / 100.0;
        double light = r.Config.GetInt("Lightness") / 100.0;
        MapPixels(r, (c, _, _) =>
        {
            var hsl = EffectMath.ToHsl(c);
            double h = hsl.H + hue;
            double s = hsl.S * sat;
            double l = light >= 0 ? hsl.L + (1 - hsl.L) * light : hsl.L * (1 + light);
            return EffectMath.FromHsl(new HslColor(h, Math.Clamp(s, 0, 1), Math.Clamp(l, 0, 1)), c.A);
        });
    }
}

public sealed class PosterizeEffect : EffectBase
{
    public PosterizeEffect()
    {
        Add(EffectProperty.Int("RedLevels", "Red", 16, 2, 64));
        Add(EffectProperty.Bool("RedEnable", "Red enabled", true));
        Add(EffectProperty.Int("GreenLevels", "Green", 16, 2, 64));
        Add(EffectProperty.Bool("GreenEnable", "Green enabled", true));
        Add(EffectProperty.Int("BlueLevels", "Blue", 16, 2, 64));
        Add(EffectProperty.Bool("BlueEnable", "Blue enabled", true));
        Add(EffectProperty.Int("AlphaLevels", "Alpha", 16, 2, 64));
        Add(EffectProperty.Bool("AlphaEnable", "Alpha enabled", true));
        Add(EffectProperty.Bool("LinkLevels", "Linked", true));
    }

    public override string Id => "posterize";
    public override string Name => "Posterize";
    public override string Category => "Adjustments";
    public override string Description => "Reduces each colour channel to a set number of levels for a flat, poster-like look; channels can be linked or set separately.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        int levels = r.Config.GetInt("RedLevels");
        bool link = r.Config.GetBool("LinkLevels");
        int rl = link ? levels : r.Config.GetInt("RedLevels");
        int gl = link ? levels : r.Config.GetInt("GreenLevels");
        int bl = link ? levels : r.Config.GetInt("BlueLevels");
        int al = link ? levels : r.Config.GetInt("AlphaLevels");
        bool re = r.Config.GetBool("RedEnable"), ge = r.Config.GetBool("GreenEnable"), be = r.Config.GetBool("BlueEnable"), ae = r.Config.GetBool("AlphaEnable");
        MapPixels(r, (c, _, _) =>
        {
            static byte Quantize(byte v, int n) => (byte)(Math.Round(v * (n - 1) / 255.0) * 255.0 / (n - 1));
            return new ColorBgra(
                be ? Quantize(c.B, Math.Max(2, bl)) : c.B,
                ge ? Quantize(c.G, Math.Max(2, gl)) : c.G,
                re ? Quantize(c.R, Math.Max(2, rl)) : c.R,
                ae ? Quantize(c.A, Math.Max(2, al)) : c.A);
        });
    }
}

public sealed class AutoLevelEffect : EffectBase
{
    public AutoLevelEffect()
    {
        Add(EffectProperty.Double("ClipPercent", "Clip percentile", 0.5, 0.0, 5.0, 0.1, "%"));
        Add(EffectProperty.Int("Strength", "Strength", 100, 0, 100, "%"));
        Add(EffectProperty.Enum("Mode", "Balance mode", 0, "Per Channel", "Luminance"));
    }

    public override string Id => "auto-level";
    public override string Name => "Auto-Level";
    public override string Category => "Adjustments";
    public override string Description => "Automatically stretches tonal range based on histogram clipping percentiles.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        double clipFraction = r.Config.GetDouble("ClipPercent") / 100.0;
        double strength = r.Config.GetInt("Strength") / 100.0;
        int mode = r.Config.GetInt("Mode");

        var histR = new int[256];
        var histG = new int[256];
        var histB = new int[256];
        var histL = new int[256];
        // Measure only the area being adjusted (the selection bounds), so levelling a region uses its own range.
        var roi = r.Roi.IsEmpty ? r.Source.Bounds : r.Roi.Intersect(r.Source.Bounds);
        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = r.Source[x, y];
                if (c.A == 0) continue;
                histR[c.R]++; histG[c.G]++; histB[c.B]++;
                histL[EffectMath.ToByte(EffectMath.Luminance(c) * 255)]++;
            }
        }
        (int lo, int hi) Range(int[] hist)
        {
            long total = hist.Sum();
            if (total == 0) return (0, 255);
            long cut = Math.Max(0, (long)(total * clipFraction));
            int lo = 0, hi = 255, acc = 0;
            while (lo < 255 && acc + hist[lo] < cut) { acc += hist[lo]; lo++; }
            acc = 0;
            while (hi > 0 && acc + hist[hi] < cut) { acc += hist[hi]; hi--; }
            return hi <= lo ? (0, 255) : (lo, hi);
        }
        if (mode == 1)
        {
            var rl = Range(histL);
            double span = Math.Max(1, rl.hi - rl.lo);
            MapPixels(r, (c, _, _) =>
            {
                byte nb = ByteMath.Clamp((c.B - rl.lo) * 255.0 / span);
                byte ng = ByteMath.Clamp((c.G - rl.lo) * 255.0 / span);
                byte nr = ByteMath.Clamp((c.R - rl.lo) * 255.0 / span);
                if (strength >= 1.0) return new ColorBgra(nb, ng, nr, c.A);
                return new ColorBgra(
                    ByteMath.Clamp(c.B + (nb - c.B) * strength),
                    ByteMath.Clamp(c.G + (ng - c.G) * strength),
                    ByteMath.Clamp(c.R + (nr - c.R) * strength),
                    c.A);
            });
            return;
        }
        var rr = Range(histR); var rg = Range(histG); var rb = Range(histB);
        MapPixels(r, (c, _, _) =>
        {
            byte nb = ByteMath.Clamp((c.B - rb.lo) * 255.0 / Math.Max(1, rb.hi - rb.lo));
            byte ng = ByteMath.Clamp((c.G - rg.lo) * 255.0 / Math.Max(1, rg.hi - rg.lo));
            byte nr = ByteMath.Clamp((c.R - rr.lo) * 255.0 / Math.Max(1, rr.hi - rr.lo));
            if (strength >= 1.0) return new ColorBgra(nb, ng, nr, c.A);
            return new ColorBgra(
                ByteMath.Clamp(c.B + (nb - c.B) * strength),
                ByteMath.Clamp(c.G + (ng - c.G) * strength),
                ByteMath.Clamp(c.R + (nr - c.R) * strength),
                c.A);
        });
    }
}

/// <summary>
/// Levels as in Paint.NET: per-channel input black and white points, output black and white points and a
/// midtone gamma. The points are colours (one byte per channel, alpha unused) and the gamma is one value
/// per channel, so each of red, green and blue can be levelled on its own.
/// </summary>
public sealed class LevelsEffect : EffectBase
{
    public LevelsEffect()
    {
        Add(EffectProperty.Color("InputBlack", "Input black", ColorBgra.Black));
        Add(EffectProperty.Color("InputWhite", "Input white", ColorBgra.White));
        Add(EffectProperty.Color("OutputBlack", "Output black", ColorBgra.Black));
        Add(EffectProperty.Color("OutputWhite", "Output white", ColorBgra.White));
        Add(EffectProperty.Double("GammaRed", "Red gamma", 1.0, 0.1, 10.0, 0.01));
        Add(EffectProperty.Double("GammaGreen", "Green gamma", 1.0, 0.1, 10.0, 0.01));
        Add(EffectProperty.Double("GammaBlue", "Blue gamma", 1.0, 0.1, 10.0, 0.01));
    }

    public override string Id => "levels";
    public override string Name => "Levels";
    public override string Category => "Adjustments";
    public override string Description => "Remaps the tonal range: sets the input black and white points, the midtone gamma and the output range, for all channels or one at a time.";
    public override bool IsAdjustment => true;

    /// <summary>Channel order used by the Levels tables and gamma names: red, green, blue.</summary>
    public static readonly string[] GammaNames = { "GammaRed", "GammaGreen", "GammaBlue" };

    /// <summary>A channel of a colour by Levels index (0 red, 1 green, 2 blue).</summary>
    public static byte Channel(ColorBgra c, int channel) => channel switch { 0 => c.R, 1 => c.G, _ => c.B };

    /// <summary>The colour with one channel (0 red, 1 green, 2 blue) replaced.</summary>
    public static ColorBgra WithChannel(ColorBgra c, int channel, byte value) => channel switch
    {
        0 => new ColorBgra(c.B, c.G, value, c.A),
        1 => new ColorBgra(c.B, value, c.R, c.A),
        _ => new ColorBgra(value, c.G, c.R, c.A),
    };

    /// <summary>The transfer table of one channel.</summary>
    public static byte[] Table(int inBlack, int inWhite, double gamma, int outBlack, int outWhite)
    {
        var lut = new byte[256];
        for (int i = 0; i < 256; i++) lut[i] = ByteMath.Clamp(Apply(i, inBlack, inWhite, gamma, outBlack, outWhite));
        return lut;
    }

    /// <summary>One level through the mapping, unrounded.</summary>
    public static double Apply(double level, int inBlack, int inWhite, double gamma, int outBlack, int outWhite)
    {
        double v = (level - inBlack) / (double)Math.Max(1, inWhite - inBlack);
        v = Math.Clamp(v, 0, 1);
        v = Math.Pow(v, 1.0 / Math.Max(0.01, gamma));
        return outBlack + v * (outWhite - outBlack);
    }

    /// <summary>Red, green and blue tables for a config.</summary>
    public static byte[][] Tables(EffectConfig config)
    {
        var inB = config.GetColor("InputBlack"); var inW = config.GetColor("InputWhite");
        var outB = config.GetColor("OutputBlack"); var outW = config.GetColor("OutputWhite");
        return Enumerable.Range(0, 3).Select(ch => Table(Channel(inB, ch), Channel(inW, ch), config.GetDouble(GammaNames[ch]),
            Channel(outB, ch), Channel(outW, ch))).ToArray();
    }

    public override void Render(EffectRenderRequest r)
    {
        var t = Tables(r.Config);
        MapPixels(r, (c, _, _) => new ColorBgra(t[2][c.B], t[1][c.G], t[0][c.R], c.A));
    }
}

/// <summary>
/// Curves as in Paint.NET: a Luminosity curve, or separate red, green and blue curves, each through any
/// number of control points joined by a spline.
/// </summary>
public sealed class CurvesEffect : EffectBase
{
    public const int ModeLuminosity = 0;
    public const int ModeRgb = 1;

    public CurvesEffect()
    {
        Add(EffectProperty.CurveSet("Curves", "Curves",
            new EffectCurveSet(ModeLuminosity, CurveMath.Spline, 0, 0, new[] { EffectCurveSet.Identity() }),
            Spec));
    }

    private static ColorBgra Rgb(byte r, byte g, byte b) => new(b, g, r, 255);

    /// <summary>The two transfer maps of Paint.NET's Curves; no presets, draw modes or advanced channels.</summary>
    public static readonly EffectCurveSetSpec Spec = new(
        new[]
        {
            new EffectCurveMode("Luminosity", new[] { new EffectCurveChannel("Luminosity", Rgb(0, 0, 0)) }),
            new EffectCurveMode("RGB", new[]
            {
                new EffectCurveChannel("Red", Rgb(255, 0, 0)),
                new EffectCurveChannel("Green", Rgb(0, 128, 0)),
                new EffectCurveChannel("Blue", Rgb(0, 0, 255)),
            }),
        },
        Array.Empty<string>(),
        Array.Empty<string>(),
        Array.Empty<EffectNamedCurveSet>());

    public override string Id => "curves";
    public override string Name => "Curves";
    public override string Category => "Adjustments";
    public override string Description => "Reshapes the tone curve of the luminosity, or of red, green and blue separately, through points you place on the graph.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        var set = r.Config.GetCurveSet("Curves");
        IReadOnlyList<CurvePoint> Curve(int i) => i < set.Curves.Count ? set.Curves[i] : EffectCurveSet.Identity();
        if (set.Mode == ModeRgb)
        {
            var tr = CurveMath.BuildTable(Curve(0), CurveMath.Spline);
            var tg = CurveMath.BuildTable(Curve(1), CurveMath.Spline);
            var tb = CurveMath.BuildTable(Curve(2), CurveMath.Spline);
            MapPixels(r, (c, _, _) => new ColorBgra(tb[c.B], tg[c.G], tr[c.R], c.A));
            return;
        }
        // Luminosity: shift red, green and blue by how much the curve moves the pixel's intensity.
        var t = CurveMath.BuildTable(Curve(0), CurveMath.Spline);
        MapPixels(r, (c, _, _) =>
        {
            int i = (7471 * c.B + 38470 * c.G + 19595 * c.R) >> 16;
            int d = t[i] - i;
            return new ColorBgra(ByteMath.Clamp(c.B + d), ByteMath.Clamp(c.G + d), ByteMath.Clamp(c.R + d), c.A);
        });
    }
}

public sealed class TemperatureAndTintEffect : EffectBase
{
    public TemperatureAndTintEffect()
    {
        Add(EffectProperty.Int("Temperature", "Temperature", 0, -100, 100));
        Add(EffectProperty.Int("Tint", "Tint", 0, -100, 100));
    }

    public override string Id => "temperature-tint";
    public override string Name => "Temperature / Tint";
    public override string Category => "Adjustments";
    public override string Description => "Warms or cools the picture (temperature) and shifts it towards green or magenta (tint).";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        double temp = r.Config.GetInt("Temperature") / 100.0;
        double tint = r.Config.GetInt("Tint") / 100.0;
        MapPixels(r, (c, _, _) => new ColorBgra(
            ByteMath.Clamp(c.B * (1 - temp * 0.3)),
            ByteMath.Clamp(c.G * (1 + tint * 0.25)),
            ByteMath.Clamp(c.R * (1 + temp * 0.3)),
            c.A));
    }
}

public sealed class HighlightsAndShadowsEffect : EffectBase
{
    public HighlightsAndShadowsEffect()
    {
        Add(EffectProperty.Int("Highlights", "Highlights", 0, -100, 100));
        Add(EffectProperty.Int("Shadows", "Shadows", 0, -100, 100));
        Add(EffectProperty.Int("Clarity", "Clarity", 0, -100, 100));
        Add(EffectProperty.Double("Radius", "Radius", 1.25, 0.0, 10.0, 0.05));
    }

    public override string Id => "highlights-shadows";
    public override string Name => "Highlights / Shadows";
    public override string Category => "Adjustments";
    public override string Description => "Recovers detail in bright and dark areas separately, with optional clarity for local contrast.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        var blurred = new Surface(r.Source.Width, r.Source.Height);
        EffectMath.GaussianBlur(r.Source, blurred, r.Config.GetDouble("Radius") * 8, r.CancellationToken);
        double hi = r.Config.GetInt("Highlights") / 100.0;
        double sh = r.Config.GetInt("Shadows") / 100.0;
        double clarity = r.Config.GetInt("Clarity") / 100.0;
        MapPixels(r, (c, x, y) =>
        {
            double l = EffectMath.Luminance(c);
            double blurredL = EffectMath.Luminance(blurred[x, y]);
            // Masks come from the neighbourhood (blurred) luminance, so whole shadow/highlight regions move
            // together instead of every pixel independently; Radius sets the size of that neighbourhood.
            double shadowMask = Math.Pow(1 - blurredL, 2);
            double highlightMask = Math.Pow(blurredL, 2);
            double delta = sh * shadowMask * 0.6 - hi * highlightMask * 0.6;
            delta += clarity * (l - blurredL) * 0.5;
            return new ColorBgra(
                ByteMath.Clamp((c.B / 255.0 + delta) * 255), ByteMath.Clamp((c.G / 255.0 + delta) * 255),
                ByteMath.Clamp((c.R / 255.0 + delta) * 255), c.A);
        });
    }
}

public sealed class RedEyeRemoveEffect : EffectBase
{
    public RedEyeRemoveEffect() => Add(EffectProperty.Int("Strength", "Strength", 3, 1, 5));
    public override string Id => "red-eye";
    public override string Name => "Red Eye Removal";
    public override string Category => "Adjustments";
    public override string Description => "Removes red-eye by desaturating strongly red pixels; use it on a selection around the eyes.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        // Only genuinely red, saturated pixels are treated (eye glints), not orange/brown/skin tones; the red
        // channel is pulled down to the green/blue level so the pupil turns a natural dark grey. Strength widens
        // the accepted hue window and deepens the correction. Use it with a selection around the eyes.
        int strength = r.Config.GetInt("Strength");
        double hueWindow = (6 + strength * 3) / 360.0;
        double amount = 0.6 + strength * 0.08;
        MapPixels(r, (c, _, _) =>
        {
            var hsl = EffectMath.ToHsl(c);
            double h = hsl.H - Math.Floor(hsl.H);
            double hueDist = Math.Min(h, 1 - h);
            if (hueDist > hueWindow || hsl.S < 0.45 || hsl.L < 0.08 || hsl.L > 0.85 || c.R <= Math.Max(c.G, c.B) * 1.6) return c;
            // Feather at the edge of the hue window so the correction does not leave hard rims.
            double w = Math.Clamp((hueWindow - hueDist) / (hueWindow * 0.4), 0, 1) * Math.Clamp((hsl.S - 0.45) / 0.15, 0, 1);
            double target = (c.G + c.B) / 2.0;
            return new ColorBgra(c.B, c.G, ByteMath.Clamp(c.R + (target - c.R) * amount * w), c.A);
        });
    }
}
