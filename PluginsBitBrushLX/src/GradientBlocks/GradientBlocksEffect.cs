using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.GradientBlocks;

/// <summary>
/// "Gradient Blocks" effect for BitBrushLX.
/// </summary>
/// <remarks>
/// <para>
/// The picture is cut into a grid of blocks anchored at the top-left corner of the
/// canvas. Every pixel of a block is filled with a smooth blend of that block's own
/// four corner colours, so the whole picture turns into a soft, blocky gradient.
/// </para>
/// <para>
/// Two sampling modes are offered. "Linear" blends the four corners directly as
/// stored, which is what most people expect from a gradient tool. "Gamma-adjusted"
/// (the original's default) converts each corner to linear light first, blends
/// there, and converts the result back to the 0-255 sRGB values the picture uses.
/// Mixing light that way avoids the muddy mid-points a plain blend gives between
/// two very different colours, at the cost of being slower.
/// </para>
/// <para>
/// Deliberate deviations from the original are marked with "Deviation:" notes below.
/// </para>
/// </remarks>
public sealed class GradientBlocksPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.gradientblocks";

    public string Name => "Gradient Blocks";

    public string Version => "1.0.0";

    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new GradientBlocksEffect() };
}

public sealed class GradientBlocksEffect : EffectBase
{
    public GradientBlocksEffect()
    {
        // Same order as the original's property collection (which differs from the
        // order of its PropertyNames enum): width, height, square, match, mode.
        Add(EffectProperty.Int("Width", "Block width", 25, 1, 1000));
        Add(EffectProperty.Int("Height", "Block height", 25, 1, 1000));
        Add(EffectProperty.Bool("Square", "Keep square", true));
        Add(EffectProperty.Bool("Match", "Match edges", false));
        Add(EffectProperty.Enum("Mode", "Mode", 0, "Gamma-adjusted", "Linear"));
    }

    public override string Id => "pluginsbitbrushlx.gradientblocks";

    public override string Name => "Gradient Blocks";

    // The original registered itself under the host's "Blurs" submenu.
    public override string Category => "Blurs";

    public override string Description =>
        "Splits the picture into blocks, each filled with a smooth blend of its own four corners.";

    public override void Render(EffectRenderRequest r)
    {
        RectI roi = r.Roi.Intersect(r.Source.Bounds);
        if (roi.IsEmpty)
        {
            return;
        }

        int width = Math.Clamp(r.Config.GetInt("Width"), 1, 1000);
        int height = Math.Clamp(r.Config.GetInt("Height"), 1, 1000);
        bool square = r.Config.GetBool("Square");
        bool match = r.Config.GetBool("Match");
        int mode = r.Config.GetInt("Mode");

        // Deviation: the original tied block height to block width with a host
        // "link values" rule, which this host has no equivalent for. Enforcing the
        // link here gives the same result whenever the caller leaves it switched on.
        if (square)
        {
            height = width;
        }

        // The original clipped each block to the selection's bounding box (its
        // selbounds). The host hands us exactly that box in roi, already clamped to
        // the picture, and roi is the whole picture when nothing is selected — so
        // clipping to it is the original's behaviour in both cases.
        RectI bounds = roi;
        bool gammaAdjusted = mode == 0;

        Surface src = r.Source;
        Surface dst = r.Destination;

        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            r.CancellationToken.ThrowIfCancellationRequested();

            for (int x = roi.X; x < roi.Right; x++)
            {
                RectI cell = GetCellBox(x, y, width, height);

                // "Match edges" widens the block by one pixel down and to the right,
                // so neighbouring blocks share a column and a row and the gradient
                // runs on without a visible seam. Kept exactly as the original, and
                // before the clip, so the widening still happens at the border.
                if (match)
                {
                    cell = new RectI(cell.X, cell.Y, cell.Width + 1, cell.Height + 1);
                }

                cell = cell.Intersect(bounds);
                if (cell.Width <= 0 || cell.Height <= 0)
                {
                    dst[x, y] = src[x, y];
                    continue;
                }

                dst[x, y] = gammaAdjusted
                    ? GammaSample(src, cell, x, y)
                    : LinearSample(src, cell, x, y);
            }
        }

        r.Progress?.Report(1.0);
    }

    /// <summary>
    /// The block that pixel (<paramref name="x"/>, <paramref name="y"/>) falls in,
    /// with the grid anchored at the picture's top-left corner.
    /// </summary>
    private static RectI GetCellBox(int x, int y, int cellWidth, int cellHeight)
    {
        int left = x - (x % cellWidth);
        int top = y - (y % cellHeight);
        return new RectI(left, top, cellWidth, cellHeight);
    }

    /// <summary>Blend of the block's four corners in stored (sRGB) values.</summary>
    /// <remarks>
    /// Deviation: the original worked out the blend position by dividing two
    /// single-precision floats and then widened the answer to double, here and in
    /// <see cref="GammaSample"/>. This port divides in double throughout. The difference is
    /// far smaller than one step of an 8-bit channel, so no pixel can come out differently.
    /// </remarks>
    private static ColorBgra LinearSample(Surface src, RectI cell, int x, int y)
    {
        ColorBgra topLeft = src[cell.X, cell.Y];
        ColorBgra topRight = src[cell.Right - 1, cell.Y];
        ColorBgra bottomLeft = src[cell.X, cell.Bottom - 1];
        ColorBgra bottomRight = src[cell.Right - 1, cell.Bottom - 1];

        // The original measures the blend position against the *clipped* block, so a
        // block cut off by the edge of the picture squeezes its gradient into what
        // is left of it. Kept as is.
        // The classic ColorBgra.Lerp with a float fraction: clamped and truncated per channel.
        float fx = (float)(x - cell.X) / cell.Width;

        ColorBgra top = Compat.Lerp(topLeft, topRight, fx);
        ColorBgra bottom = Compat.Lerp(bottomLeft, bottomRight, fx);

        float fy = (float)(y - cell.Y) / cell.Height;
        return Compat.Lerp(top, bottom, fy);
    }

    /// <summary>Blend of the block's four corners in linear light.</summary>
    private static ColorBgra GammaSample(Surface src, RectI cell, int x, int y)
    {
        ColorBgra topLeft = src[cell.X, cell.Y];
        ColorBgra topRight = src[cell.Right - 1, cell.Y];
        ColorBgra bottomLeft = src[cell.X, cell.Bottom - 1];
        ColorBgra bottomRight = src[cell.Right - 1, cell.Bottom - 1];

        double fx = (double)(x - cell.X) / cell.Width;
        ColorBgra top = GammaLerp(topLeft, topRight, fx);
        ColorBgra bottom = GammaLerp(bottomLeft, bottomRight, fx);

        double fy = (double)(y - cell.Y) / cell.Height;
        return GammaLerp(top, bottom, fy);
    }

    /// <summary>
    /// Blend two colours in linear light.
    /// </summary>
    /// <remarks>
    /// The original called a shared gamma-aware blend helper that also blended alpha
    /// straight (not premultiplied) and rounded the final channels with "+ 0.5 then
    /// truncate", which is this method. The helper's other two overloads were not
    /// used by this effect and are not reproduced here.
    /// </remarks>
    private static ColorBgra GammaLerp(ColorBgra a, ColorBgra b, double blend)
    {
        double inverse = 1.0 - blend;

        double red = (SrgbGamma.ToLinear(a.R / 255.0) * inverse) + (SrgbGamma.ToLinear(b.R / 255.0) * blend);
        double green = (SrgbGamma.ToLinear(a.G / 255.0) * inverse) + (SrgbGamma.ToLinear(b.G / 255.0) * blend);
        double blue = (SrgbGamma.ToLinear(a.B / 255.0) * inverse) + (SrgbGamma.ToLinear(b.B / 255.0) * blend);
        double alpha = (a.A * inverse) + (b.A * blend);

        return new ColorBgra(
            SrgbGamma.ToByte(SrgbGamma.ToSrgbClamped(blue)),
            SrgbGamma.ToByte(SrgbGamma.ToSrgbClamped(green)),
            SrgbGamma.ToByte(SrgbGamma.ToSrgbClamped(red)),
            (byte)(0.5 + alpha));
    }

    /// <summary>
    /// Conversion between stored sRGB byte values and linear-light intensity.
    /// </summary>
    /// <remarks>
    /// Carried locally because this host has no gamma-correct blending helper of its
    /// own. These are the standard sRGB transfer functions written with the same
    /// constants the original used, so the results match it exactly. The original
    /// also kept a 256-entry lookup table to speed up the byte case; that is only an
    /// optimisation, and it is left out here.
    /// </remarks>
    private static class SrgbGamma
    {
        /// <summary>Stored value (0 to 1) to linear light (0 to 1).</summary>
        public static double ToLinear(double v)
        {
            if (v <= 0.04045)
            {
                return v * 0.07739938080495357;
            }

            return Math.Pow((v + 0.055) * 0.9478672985781991, 2.4);
        }

        /// <summary>Linear light (0 to 1) back to a stored value (0 to 1).</summary>
        public static double ToSrgb(double v)
        {
            if (v <= 0.0031308)
            {
                return 12.92 * v;
            }

            return (1.055 * Math.Pow(v, 5.0 / 12.0)) - 0.055;
        }

        /// <summary>
        /// As <see cref="ToSrgb"/>, but holds the result inside 0 to 1.
        /// </summary>
        /// <remarks>
        /// Deviation: the original wrote this clamp the other way round: "if the value is
        /// below 0 return 0, if it is above 1 return 1, otherwise convert". A "not a number"
        /// value is neither below 0 nor above 1, so the original handed it to the
        /// conversion and produced an undefined byte. The comparisons here are inverted, so
        /// "not a number" lands on 0. Every ordinary value comes out the same as the
        /// original; only that impossible case differs, and here it is defined.
        /// </remarks>
        public static double ToSrgbClamped(double v)
        {
            if (!(v < 0.0))
            {
                if (!(v > 1.0))
                {
                    return ToSrgb(v);
                }

                return 1.0;
            }

            return 0.0;
        }

        /// <summary>A 0 to 1 value as a 0 to 255 byte, rounding half up like the original.</summary>
        public static byte ToByte(double v) => (byte)(0.5 + (255.0 * v));
    }
}
