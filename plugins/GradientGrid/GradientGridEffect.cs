using System;
using System.Collections.Generic;
using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using BitBrush.Plugins.Ports.Common;

namespace BitBrush.Plugins.Ports.GradientGrid;

/// <summary>
/// Port of the Paint.NET effect "Gradient Grid by pyrochild" (Gradient Grid.dll).
/// Category Render. Tiles the selection with a repeating grid of square gradient cells, each
/// carrying a two-colour gradient in one of seven shapes, with optional reflected ramps,
/// per-colour transparency, gamma-correct blending, a movable offset and drawn grid lines.
/// </summary>
public sealed class GradientGridPlugin : IEffectPlugin
{
    public string Id => "ports.gradientgrid";
    public string Name => "Gradient Grid";
    public string Version => "1.1.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new GradientGridEffect() };
}

public sealed class GradientGridEffect : EffectBase
{
    // The original held the gradient shape as the *name* of an enum (StaticListChoiceProperty
    // holds a string); our Enum property holds the *index*, so the two orders must agree.
    private const int TypeRadial = 0;
    private const int TypeDiagonal1 = 1;
    private const int TypeDiagonal2 = 2;
    private const int TypeConical = 3;
    private const int TypeSquare = 4;
    private const int TypeHorizontal = 5;
    private const int TypeVertical = 6;

    private const string PropSize = "Size";
    private const string PropType = "Type";
    private const string PropRangeStart = "RangeStart";
    private const string PropRangeEnd = "RangeEnd";
    private const string PropReflected = "Reflected";
    private const string PropColor1 = "Color1";
    private const string PropColor2 = "Color2";
    private const string PropAlpha1 = "Alpha1";
    private const string PropAlpha2 = "Alpha2";
    private const string PropGammaAdjust = "GammaAdjust";
    private const string PropOffsetX = "OffsetX";
    private const string PropOffsetY = "OffsetY";
    private const string PropLines = "Lines";
    private const string PropLineColor = "LineColor";

    public GradientGridEffect()
    {
        // Note: the ORDER these properties are created in is this port's choice, not something
        // read from the original. It does follow the original's creation order, so the dialog
        // reads the same way it did in Paint.NET.
        Add(EffectProperty.Int(PropSize, "Size", 100, 2, 1000));

        // Deviation: the original stored the gradient shape as an enum *name* string; this host
        // stores an index. The choices are therefore listed in the original enum's declaration
        // order (Radial, Diagonal1, Diagonal2, Conical, Square, Horizontal, Vertical) and the
        // index is what Render switches on.
        Add(EffectProperty.Enum(PropType, "Gradient type", TypeRadial,
            "Radial", "Diagonal1", "Diagonal2", "Conical", "Square", "Horizontal", "Vertical"));

        // Deviation: the original had ONE two-handle property, "Range", holding a pair of
        // doubles. This host has no pair property, so it becomes two sliders. The values and
        // their 0..1 limits are the original's.
        Add(EffectProperty.Double(PropRangeStart, "Range start", 0.0, 0.0, 1.0));
        Add(EffectProperty.Double(PropRangeEnd, "Range end", 1.0, 0.0, 1.0));

        Add(EffectProperty.Bool(PropReflected, "Reflected", false));

        // As in the original, the colours start as the primary and secondary palette colours.
        Add(EffectProperty.PaletteColorProperty(PropColor1, "Color", PaletteColor.Primary));
        Add(EffectProperty.PaletteColorProperty(PropColor2, "", PaletteColor.Secondary));

        // Deviation: the original had ONE two-handle property, "Alphas", holding the two
        // colours' transparency as a pair. Split into two sliders here.
        Add(EffectProperty.PaletteAlphaFraction(PropAlpha1, "Color alphas (transparency)", PaletteColor.Primary));
        Add(EffectProperty.PaletteAlphaFraction(PropAlpha2, "", PaletteColor.Secondary));

        Add(EffectProperty.Bool(PropGammaAdjust, "Gamma-adjusted color blend", false));

        // Deviation: the original had ONE two-handle property, "Offset", holding a pair of
        // doubles in -1..1. Split into two sliders here.
        Add(EffectProperty.Double(PropOffsetX, "Offset X", 0.0, -1.0, 1.0));
        Add(EffectProperty.Double(PropOffsetY, "Offset Y", 0.0, -1.0, 1.0));

        Add(EffectProperty.Bool(PropLines, "Lines", false));
        Add(EffectProperty.PaletteColorProperty(PropLineColor, "", PaletteColor.Primary));

        // Deviation: the original marked LineColor read-only unless "Lines" was ticked, using
        // the host's ReadOnlyBoundToBooleanRule. This host has no such rule, so the swatch is
        // always editable. The effect ignores it while "Lines" is unticked, so the picture is
        // the same either way.
    }

    public override string Id => "port.gradientgrid";
    public override string Name => "Gradient Grid";
    public override string Category => "Render";
    public override string Description => "Fills the selection with a repeating grid of gradient tiles.";

    public override void Render(EffectRenderRequest r)
    {
        int size = r.Config.GetInt(PropSize);
        int type = r.Config.GetInt(PropType);
        double start = r.Config.GetDouble(PropRangeStart);
        double end = r.Config.GetDouble(PropRangeEnd);
        bool reflected = r.Config.GetBool(PropReflected);
        bool gammaAdjust = r.Config.GetBool(PropGammaAdjust);
        bool lines = r.Config.GetBool(PropLines);
        ColorBgra lineColor = r.Config.GetColor(PropLineColor).WithAlpha(255);

        // Deviation: the original stored a colour as an opaque int and kept transparency in a
        // separate "Alphas" pair, then wrote the alpha straight into its (mutable) colour. This
        // host's ColorBgra cannot be changed once made, so each alpha is folded in with
        // WithAlpha. The (byte) cast truncates, as the original's did.
        ColorBgra color1 = r.Config.GetColor(PropColor1).WithAlpha((byte)(r.Config.GetDouble(PropAlpha1) * 255.0));
        ColorBgra color2 = r.Config.GetColor(PropColor2).WithAlpha((byte)(r.Config.GetDouble(PropAlpha2) * 255.0));

        // The original's own clip: it worked inside the selection's bounding box. r.Roi is that
        // box (or the whole surface when nothing is selected), already clipped to the surface.
        RectI bounds = r.Roi.Intersect(r.Source.Bounds);
        if (bounds.IsEmpty)
        {
            return;
        }

        int half = size / 2;

        // Integer arithmetic first, exactly as the original: (half*size)/2 twice, then the root.
        // For an even Size this equals half * sqrt(2), the distance from a tile's centre to its
        // corner. Size is at least 2, so this is never zero.
        double radius = Math.Sqrt((half * size) / 2 + (half * size) / 2);

        // The original cast the offset to a whole number of pixels once per pixel; hoisting it
        // out of the loop gives the same number because neither Size nor the offset changes.
        int shiftX = (int)(r.Config.GetDouble(PropOffsetX) * size);
        int shiftY = (int)(r.Config.GetDouble(PropOffsetY) * size);

        Surface dst = r.Destination;
        int width = dst.Width;

        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            r.CancellationToken.ThrowIfCancellationRequested();

            int row = y * width;

            for (int x = bounds.X; x < bounds.Right; x++)
            {
                int localX = x % size;
                int localY = y % size;

                ColorBgra value;

                if (lines && (localX == 0 || localY == 0))
                {
                    // Grid lines sit at the un-offset tile origin, so they do not move with the
                    // offset. LineColor comes from an opaque int in the original, so its alpha
                    // is always 255 and the "Alphas" setting never touches it.
                    value = lineColor;
                }
                else
                {
                    // The offset is applied to the tile-local position...
                    int shiftedX = localX - shiftX;
                    int shiftedY = localY - shiftY;

                    // ...and again when measuring from the tile's centre. The original worked the
                    // tile origin out as (coordinate / Size) * Size and subtracted it, rather than
                    // reusing the values above, because those had already been shifted.
                    int tileX = x / size * size;
                    int tileY = y / size * size;
                    int centredX = x - tileX - size / 2 - shiftX;
                    int centredY = y - tileY - size / 2 - shiftY;

                    double ramp;
                    switch (type)
                    {
                        case TypeHorizontal:
                            ramp = (double)shiftedX / size;
                            break;
                        case TypeVertical:
                            ramp = (double)shiftedY / size;
                            break;
                        case TypeDiagonal1:
                            ramp = (double)(shiftedX + shiftedY) / size / 2.0;
                            break;
                        case TypeDiagonal2:
                            ramp = (double)(shiftedX - shiftedY + size) / size / 2.0;
                            break;
                        case TypeConical:
                            // Atan2 of (distance below centre, distance right of centre) over pi
                            // gives 0..1 around the tile. Atan2(0, 0) is 0, so the exact centre
                            // lands on 0 rather than being a special case.
                            ramp = Math.Atan2(Math.Abs(centredY), centredX) / Math.PI;
                            break;
                        case TypeSquare:
                            // Square rings: the larger of the two centre distances sets the outer
                            // edge, the smaller the inner one.
                            ramp = 1.0 - 2.0 * Math.Min(
                                1.0 - (double)Math.Max(shiftedX, shiftedY) / size,
                                (double)Math.Min(shiftedX, shiftedY) / size);
                            break;
                        default:
                            ramp = Math.Sqrt(centredX * centredX + centredY * centredY) / radius;
                            break;
                    }

                    // "Range" squeezes the ramp into a sub-span of the colour blend. Start == End
                    // would divide by zero, so the original switched to a hard step instead; that
                    // branch is kept.
                    ramp = start != end
                        ? (ramp - start) / (end - start)
                        : (ramp < start ? 0.0 : 1.0);

                    if (ramp < 0.0)
                    {
                        ramp = 0.0;
                    }
                    else if (ramp > 1.0)
                    {
                        ramp = 1.0;
                    }

                    // Deviation in spirit only: "Reflected" folds the ramp back on itself so the
                    // gradient runs out and back. Identical arithmetic to the original.
                    if (reflected)
                    {
                        ramp = Math.Abs(-2.0 * ramp + 1.0);
                    }

                    // Paint.NET's ColorBgra.Lerp: clamped and truncated per channel.
                    value = gammaAdjust
                        ? ColorBgraBlender.Blend(color1, color2, ramp)
                        : Pdn.Lerp(color1, color2, ramp);
                }

                // Surface pixels are stored row by row, so this is the pixel at (x, y).
                dst.Pixels[row + x] = value;
            }
        }

        // The original reported no progress; this host expects a final figure.
        r.Progress?.Report(1.0);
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
    /// always returns blue = 0 — a genuine bug in the original. Gradient Grid never calls it.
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
/// Conversions between sRGB-encoded and linear-light values, matching Paint.NET's own.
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

    /// <summary>
    /// A 0..1 value as a byte, rounded rather than truncated. The input is expected to be
    /// already clamped; this does no clamping of its own, exactly as the original.
    /// </summary>
    public static byte ToByte(double v) => (byte)(0.5 + 255.0 * v);
}
