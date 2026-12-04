using System;
using System.Collections.Generic;
using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.GradientBars;

/// <summary>
/// "Gradient Bars" effect for BitBrushLX.
/// Category Render. Draws bands of two colours whose width, spacing, skew and angle are
/// user-controlled, with optional anti-aliasing and gamma-correct colour blending.
/// </summary>
public sealed class GradientBarsPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.gradientbars";
    public string Name => "Gradient Bars";
    public string Version => "1.0.0";
    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new GradientBarsEffect() };
}

public sealed class GradientBarsEffect : EffectBase
{
    // The original stored the repeat mode as the *name* of an enum (StaticListChoiceProperty
    // holds a string); our Enum property holds the *index*, so the two orders must agree.
    private const int RepeatNone = 0;
    private const int RepeatRepeat = 1;
    private const int RepeatMirror = 2;

    public GradientBarsEffect()
    {
        // Note: the ORDER these properties are created in is this port's choice, not something
        // read from the original. The original's OnCreatePropertyCollection gave the defaults
        // and ranges reproduced below, but the reference does not record the order they were
        // added in. Order only decides how a saved configuration is laid out and how the
        // property grid is sequenced; Render reads every value by name, so drawing is
        // unaffected whatever order is used.
        //
        // As in the original, the colours start as the current primary and secondary palette colours
        // (used opaque) and the two alpha values start as those colours' alphas.
        Add(EffectProperty.PaletteColorProperty("Color1", "", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.PaletteAlpha("Alpha1", "Alpha", PaletteColor.Primary));
        Add(EffectProperty.PaletteColorProperty("Color2", "", PaletteColor.Secondary).AsColorWheel());
        Add(EffectProperty.PaletteAlpha("Alpha2", "Alpha", PaletteColor.Secondary));
        Add(EffectProperty.Bool("GammaAdjust", "Gamma-adjusted color blend", false));
        Add(EffectProperty.Int("Width", "Width", 1, 1, 100));
        Add(EffectProperty.Int("Spacing", "Spacing", 0, 0, 100));
        // The original shows the angle chooser without a caption.
        Add(EffectProperty.Angle("Angle", "", 90.0, 0.0, 360.0));
        Add(EffectProperty.Double("Skew", "Skew", 0.0, -45.0, 45.0, 0.5, "degrees"));
        Add(EffectProperty.Double("Scale", "Scale", 1.0, 0.01, 10.0, 0.1));
        Add(EffectProperty.Double("Alignment", "Alignment", 0.0, 0.0, 1.0, 0.05));
        Add(EffectProperty.Enum("Repetition", "Repetition", RepeatNone, "None", "Repeat", "Mirror"));
        Add(EffectProperty.Bool("AA", "Anti-alias", true));
        Add(EffectProperty.Action("Seed", "Reseed"));
    }

    public override string Id => "pluginsbitbrushlx.gradientbars";
    public override string Name => "Gradient Bars";
    public override string Category => "Render";

    public override string Description =>
        "Draws bands of colour across the selection, with control over width, spacing, angle, skew and repetition.";

    public override void Render(EffectRenderRequest r)
    {
        // The host hands us the selection's bounding box in Roi (or the whole surface when
        // nothing is selected). The original called
        // EnvironmentParameters.GetSelection(Bounds).GetBoundsInt() twice and used that one
        // rectangle for BOTH clipping and as the geometric origin of the bars, so both roles
        // must come from Roi here or the bars shift whenever a selection exists.
        RectI bounds = r.Roi.Intersect(r.Source.Bounds);
        if (bounds.IsEmpty)
        {
            return;
        }

        // ColorBgra is a readonly struct, so its alpha slot cannot be overwritten in place.
        // The host's WithAlpha builds a fresh colour with the alpha baked in, which reproduces
        // the original's separate colour + 0-255 alpha property pair exactly.
        ColorBgra color1 = r.Config.GetColor("Color1").WithAlpha((byte)r.Config.GetInt("Alpha1"));
        ColorBgra color2 = r.Config.GetColor("Color2").WithAlpha((byte)r.Config.GetInt("Alpha2"));

        bool gammaAdjust = r.Config.GetBool("GammaAdjust");
        int width = r.Config.GetInt("Width");
        int spacing = r.Config.GetInt("Spacing");
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180.0;
        double skew = r.Config.GetDouble("Skew") * Math.PI / 180.0;
        double scale = r.Config.GetDouble("Scale");
        double alignment = r.Config.GetDouble("Alignment");
        int repetition = r.Config.GetInt("Repetition");
        bool aa = r.Config.GetBool("AA");
        byte seed = (byte)r.Config.GetInt("Seed");

        // Deviation: the original mixed the user's seed with a per-instance salt taken from
        // DateTime.Now.Ticks (`Seed = (byte)(token.Seed ^ instanceSeed)`), so the same seed
        // produced different bars in different sessions. This port uses no salt, so a given
        // seed always gives the same bars. That makes the effect reproducible; the bar
        // lengths for any non-zero seed are unchanged.
        //
        // Note: new Random(int) still uses the legacy .NET Framework generator in modern
        // .NET (only the parameterless constructor was replaced), so this reproduces the
        // original's sequence. Do not "modernise" this to Random.Shared.
        Random random = new Random(seed);

        int maxDim = Math.Max(bounds.Width, bounds.Height);
        double[] lengthTable = new double[maxDim * 2];
        int barSpan = width + spacing; // >= 1 because Width is at least 1
        for (int i = 0; i < lengthTable.Length; i += barSpan)
        {
            double value = random.NextDouble() * scale;
            for (int j = 0; j < barSpan && j + i < lengthTable.Length; j++)
            {
                if (j < width)
                {
                    lengthTable[i + j] = value;
                }
            }
        }

        // Which quadrant of the circle the angle falls in picks one of four distance formulas.
        int quadrant =
            (angle >= 0.0 && angle < Math.PI / 2.0) ? 1 :
            (angle >= Math.PI / 2.0 && angle < Math.PI) ? 2 :
            (angle >= Math.PI && angle < 4.71238898038469) ? 3 : 4;

        double maxDistance = Math.Min(
            Math.Abs(bounds.Width / Math.Cos(angle)),
            Math.Abs(bounds.Height / Math.Sin(angle)));

        int left = bounds.X;
        int top = bounds.Y;
        int right = bounds.Right;
        int bottom = bounds.Bottom;

        int roiHeight = bounds.Height;
        for (int j = top; j < bottom; j++)
        {
            r.CancellationToken.ThrowIfCancellationRequested();
            if ((j - top) % 8 == 0 && roiHeight > 0)
            {
                r.Progress?.Report((double)(j - top) / roiHeight);
            }

            for (int k = left; k < right; k++)
            {
                // Note: integer arithmetic is done before the widening to double, exactly as
                // in the original. (Height - j + Top) is Bottom - j and (Width - k + Left)
                // is Right - k; the mirrored forms appear in quadrants 3 and 4.
                double distance;
                switch (quadrant)
                {
                    case 1:
                        distance = (double)(bottom - j) * Math.Sin(angle)
                                 + (double)(k - left) * Math.Cos(angle);
                        break;
                    case 2:
                        distance = (double)(bottom - j) * Math.Sin(angle)
                                 - (double)(right - k) * Math.Cos(angle);
                        break;
                    case 3:
                        distance = (double)(top - j) * Math.Sin(angle)
                                 - (double)(right - k) * Math.Cos(angle);
                        break;
                    default:
                        distance = (double)(top - j) * Math.Sin(angle)
                                 + (double)(k - left) * Math.Cos(angle);
                        break;
                }

                // Position across the (skewed) bar axis.
                double barCoord = (double)(k - left) * Math.Sin(angle + skew)
                                + (double)(j - top) * Math.Cos(angle + skew);

                double blend;
                if (aa)
                {
                    double lower = Math.Floor(barCoord);
                    double upper = Math.Ceiling(barCoord);
                    double fraction = barCoord - lower;
                    blend = BlendFactor(lengthTable, maxDistance, distance, (int)lower,
                                        barSpan, alignment, repetition, aa, maxDim)
                          * (1.0 - fraction)
                          + BlendFactor(lengthTable, maxDistance, distance, (int)upper,
                                        barSpan, alignment, repetition, aa, maxDim)
                          * fraction;
                }
                else
                {
                    blend = BlendFactor(lengthTable, maxDistance, distance, (int)(barCoord + 0.5),
                                        barSpan, alignment, repetition, aa, maxDim);
                }

                r.Destination[k, j] = gammaAdjust
                    ? ColorBgraBlender.Blend(color1, color2, blend)
                    : Compat.Lerp(color1, color2, blend);
            }
        }

        r.Progress?.Report(1.0);
    }

    private static double BlendFactor(
        double[] lengthTable,
        double maxDistance,
        double distance,
        int barIndex,
        int barSpan,
        double alignment,
        int repetition,
        bool aa,
        int maxDim)
    {
        // The original wrapped a negative bar index with
        //     barIndex += LengthTable.Length / 2 - LengthTable.Length / 2 % (Width + Spacing);
        // 'LengthTable.Length / 2' is max(W, H), so the addend is the largest multiple of the
        // bar period that is <= max(W, H). Written out plainly here.
        int period = maxDim - (maxDim % barSpan);

        // Deviation: when the bar period is larger than the surface, that multiple is zero
        // and the original's `while` loop spins forever (a real hang: Width and Spacing can
        // each reach 100, so any selection under ~200 px with both maxed out freezes it).
        // This port falls back to wrapping on the whole table instead of hanging.
        if (period <= 0)
        {
            period = lengthTable.Length;
        }

        while (barIndex < 0)
        {
            barIndex += period;
        }

        // Deviation: past the end of the table the original read whatever memory followed it.
        // The anti-aliased ceiling path can land exactly one past the end. Clamping keeps the
        // index defined; the affected pixels are the very last bar at the edge of the image.
        if (barIndex >= lengthTable.Length)
        {
            barIndex = lengthTable.Length - 1;
        }

        double factor = 0.0;
        double barWidthAtThisDistance = maxDistance * lengthTable[barIndex];
        double offset = distance - alignment * (maxDistance - barWidthAtThisDistance);

        if (!(barWidthAtThisDistance > 0.0))
        {
            // Gap pixels land here by design: LengthTable is 0.0 between bars, so num2 is 0.
            // Without anti-aliasing this is a division by zero (±Infinity, or NaN when the
            // offset is also 0). Clamp01() gives that case a defined value; see its notes.
            factor = aa
                ? Clamp01(offset / (barWidthAtThisDistance + 1.0))
                : Clamp01(offset / barWidthAtThisDistance);
        }
        else
        {
            switch (repetition)
            {
                case RepeatRepeat:
                    offset %= barWidthAtThisDistance;
                    if (offset < 0.0)
                    {
                        offset += barWidthAtThisDistance;
                    }
                    factor = offset / barWidthAtThisDistance;
                    if (aa)
                    {
                        double remaining = barWidthAtThisDistance - offset;
                        if (remaining > 0.0 && remaining < 1.0)
                        {
                            factor = remaining;
                        }
                    }
                    break;

                case RepeatMirror:
                    factor = Math.Abs(offset / barWidthAtThisDistance) % 2.0;
                    if (factor > 1.0)
                    {
                        factor = 2.0 - factor;
                    }
                    break;

                default: // RepeatNone
                    factor = Clamp01(offset / barWidthAtThisDistance);
                    break;
            }
        }

        return factor;
    }

    /// <summary>
    /// Clamps <paramref name="value"/> into 0..1.
    /// </summary>
    /// <remarks>
    /// Deviation: the original called the old host's <c>DoubleExtensions.Clamp(v, 0.0, 1.0)</c>,
    /// which this plugin cannot call (it lives in the old host, not in the plugin) and which
    /// in the ordinary <c>v &lt; min ? min : v &gt; max ? max : v</c> form lets NaN through
    /// unchanged. NaN really can reach here: gap pixels divide by a zero bar width, giving
    /// ±Infinity, or NaN when the numerator is also zero. The comparisons below are inverted
    /// so NaN lands on 0 instead of being written into the colour blend as an undefined byte.
    /// Every ordinary value gives exactly the same result as the original.
    /// </remarks>
    private static double Clamp01(double value)
    {
        if (!(value > 0.0))
        {
            return 0.0;
        }

        if (!(value < 1.0))
        {
            return 1.0;
        }

        return value;
    }
}

/// <summary>
/// Blends two colours in linear light. Carried in this plugin because the original's copy of
/// this helper is internal to its own assembly.
/// </summary>
internal static class ColorBgraBlender
{
    /// <summary>
    /// Gamma-correct blend from <paramref name="a"/> (at t = 0) to <paramref name="b"/> (at t = 1).
    /// </summary>
    /// <remarks>
    /// Only this two-colour overload is ported. The original's helper also has a
    /// multi-colour pointer overload that declares a blue accumulator, never uses it and
    /// always returns blue = 0 — a genuine bug in the original. Gradient Bars never calls it.
    /// Alpha is blended straight and is not clamped, as in the original.
    /// </remarks>
    public static ColorBgra Blend(ColorBgra a, ColorBgra b, double t)
    {
        double inverse = 1.0 - t;

        double blue = SrgbGamma.ToLinear(a.B / 255.0) * inverse + SrgbGamma.ToLinear(b.B / 255.0) * t;
        double green = SrgbGamma.ToLinear(a.G / 255.0) * inverse + SrgbGamma.ToLinear(b.G / 255.0) * t;
        double red = SrgbGamma.ToLinear(a.R / 255.0) * inverse + SrgbGamma.ToLinear(b.R / 255.0) * t;
        double alpha = a.A * inverse + b.A * t;

        // ColorBgra's constructor order is (blue, green, red, alpha).
        return new ColorBgra(
            SrgbGamma.ToByte(SrgbGamma.ToSrgbClamped(blue)),
            SrgbGamma.ToByte(SrgbGamma.ToSrgbClamped(green)),
            SrgbGamma.ToByte(SrgbGamma.ToSrgbClamped(red)),
            (byte)(0.5 + alpha));
    }
}

/// <summary>
/// Conversions between sRGB-encoded and linear-light values, matching the classic own.
/// </summary>
internal static class SrgbGamma
{
    public static double ToLinear(double v)
    {
        return v <= 0.04045
            ? v * 0.07739938080495357
            : Math.Pow((v + 0.055) * 0.9478672985781991, 2.4);
    }

    public static double ToSrgb(double v)
    {
        return v <= 0.0031308
            ? 12.92 * v
            : 1.055 * Math.Pow(v, 5.0 / 12.0) - 0.055;
    }

    /// <inheritdoc cref="ToSrgb"/>
    /// <remarks>
    /// Deviation: the original wrote <c>if (v &lt; 0) return 0; if (v &gt; 1) return 1;</c>,
    /// which lets NaN fall through to an undefined byte. The comparisons are inverted here so
    /// NaN lands on 0. Every ordinary value is identical; only the impossible case differs,
    /// and here it is defined.
    /// </remarks>
    public static double ToSrgbClamped(double v)
    {
        if (!(v > 0.0))
        {
            return 0.0;
        }

        if (!(v < 1.0))
        {
            return 1.0;
        }

        return ToSrgb(v);
    }

    public static byte ToByte(double v) => (byte)(0.5 + 255.0 * v);
}
