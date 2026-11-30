namespace BitBrush.Core;

/// <summary>
/// BitBrushLX 8-bit straight-alpha composition arithmetic.
/// </summary>
public static class BlendOps
{
    public static int BlendComponent(LayerBlendMode mode, byte dst, byte src) => mode switch
    {
        LayerBlendMode.Normal => src,
        LayerBlendMode.Multiply => ByteMath.FastScale(dst, src),
        LayerBlendMode.Additive => Math.Min(255, dst + src),
        LayerBlendMode.ColorBurn => src == 0 ? 0 : Math.Max(0, 255 - ByteMath.Div((255 - dst) * 255, src)),
        LayerBlendMode.ColorDodge => src == 255 ? 255 : Math.Min(255, ByteMath.Div(dst * 255, 255 - src)),
        LayerBlendMode.Reflect => src == 255 ? 255 : Math.Min(255, ByteMath.Div(dst * dst, 255 - src)),
        LayerBlendMode.Glow => dst == 255 ? 255 : Math.Min(255, ByteMath.Div(src * src, 255 - dst)),
        LayerBlendMode.Overlay => dst < 128
            ? ByteMath.FastScale((byte)(2 * dst), src)
            : 255 - ByteMath.FastScale((byte)(2 * (255 - dst)), (byte)(255 - src)),
        LayerBlendMode.Difference => Math.Abs(src - dst),
        LayerBlendMode.Negation => 255 - Math.Abs(255 - dst - src),
        LayerBlendMode.Lighten => Math.Max(dst, src),
        LayerBlendMode.Darken => Math.Min(dst, src),
        LayerBlendMode.Screen => src + dst - ByteMath.FastScale(src, dst),
        LayerBlendMode.Xor => dst ^ src,
        _ => src,
    };

    /// <summary>
    /// Compose one source pixel over a destination pixel.
    /// </summary>
    public static ColorBgra Blend(ColorBgra dst, ColorBgra src, LayerBlendMode mode, byte opacity = 255)
    {
        if (opacity != 255)
        {
            src = src.ScaleAlpha(opacity);
        }

        byte a = src.A;
        if (a == 0)
        {
            return dst;
        }

        byte da = dst.A;
        byte b = ByteMath.FastScale(da, (byte)(255 - a));
        int num = b + a;
        if (num == 0)
        {
            return ColorBgra.Zero;
        }

        int bb = BlendComponent(mode, dst.B, src.B);
        int gb = BlendComponent(mode, dst.G, src.G);
        int rb = BlendComponent(mode, dst.R, src.R);
        byte b2 = ByteMath.FastScale(da, a);
        byte b3 = (byte)(a - b2);

        byte ob = (byte)ByteMath.Div(dst.B * b + src.B * b3 + bb * b2, num);
        byte og = (byte)ByteMath.Div(dst.G * b + src.G * b3 + gb * b2, num);
        byte or = (byte)ByteMath.Div(dst.R * b + src.R * b3 + rb * b2, num);
        return new ColorBgra(ob, og, or, (byte)num);
    }

    /// <summary>
    /// Overwrite content blend: source (alpha-scaled by opacity) replaces destination entirely.
    /// </summary>
    public static ColorBgra Overwrite(ColorBgra src, byte opacity)
    {
        if (opacity == 255) return src;
        int a = (src.A * opacity + 127) / 255;
        return new ColorBgra(src.B, src.G, src.R, (byte)a);
    }

    /// <summary>Draw a source pixel with the given blend mode; Overwrite ignores destination.</summary>
    public static ColorBgra Mix(ColorBgra dst, ColorBgra src, LayerBlendMode mode, byte opacity)
    {
        if (mode == LayerBlendMode.Normal && opacity == 255 && src.A == 255) return src;
        return Blend(dst, src, mode, opacity);
    }

    /// <summary>Apply a coverage mask (0..255) to the source alpha before blending.</summary>
    public static ColorBgra BlendWithCoverage(ColorBgra dst, ColorBgra src, LayerBlendMode mode, byte opacity, byte coverage)
    {
        if (coverage == 0) return dst;
        if (coverage == 255) return Blend(dst, src, mode, opacity);
        byte a = src.A;
        int scaled = ByteMath.Div(a * coverage * opacity, 255 * 255);
        return Blend(dst, src.WithAlpha((byte)scaled), mode, 255);
    }
}
