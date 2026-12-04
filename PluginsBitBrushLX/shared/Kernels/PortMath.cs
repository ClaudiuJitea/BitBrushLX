using BitBrush.Core;

namespace PluginsBitBrushLX.Shared;

/// <summary>
/// Colour helpers shared by the PluginsBitBrushLX photo effects.
/// The classic maths work in straight (non-premultiplied) 8-bit BGRA, which matches
/// <see cref="ColorBgra"/> in BitBrushLX, so the original formulas translate directly.
/// </summary>
internal static class PortMath
{
    public static byte ToByte(double value) => value <= 0 ? (byte)0 : value >= 255 ? (byte)255 : (byte)Math.Round(value);

    public static byte ToByte(float value) => value <= 0f ? (byte)0 : value >= 255f ? (byte)255 : (byte)MathF.Round(value);

    public static ColorBgra Lerp(ColorBgra a, ColorBgra b, float t)
    {
        return new ColorBgra(
            ToByte(a.B + (b.B - a.B) * t),
            ToByte(a.G + (b.G - a.G) * t),
            ToByte(a.R + (b.R - a.R) * t),
            ToByte(a.A + (b.A - a.A) * t));
    }

    /// <summary>
    /// Straight-alpha "source over destination" composite, the same convention as
    /// The classic ColorBgra blend helpers used by the original effects.
    /// </summary>
    public static ColorBgra AlphaBlend(ColorBgra front, ColorBgra back)
    {
        if (front.A == 0) return back;
        if (back.A == 0) return front;

        double fa = front.A / 255.0;
        double ba = back.A / 255.0;
        double outA = fa + ba * (1.0 - fa);
        if (outA <= 0) return ColorBgra.Transparent;

        return new ColorBgra(
            ToByte((front.B * fa + back.B * ba * (1.0 - fa)) / outA),
            ToByte((front.G * fa + back.G * ba * (1.0 - fa)) / outA),
            ToByte((front.R * fa + back.R * ba * (1.0 - fa)) / outA),
            ToByte(outA * 255.0));
    }

    /// <summary>Classic Color.GetIntensity(): perceptual luminance in 0..1 (Rec.601 weights).</summary>
    public static double Intensity(ColorBgra c) => (0.114 * c.B + 0.587 * c.G + 0.299 * c.R) / 255.0;

    /// <summary>
    /// The classic 16-bit fixed-point intensity used by Color Accent (same integer weights
    /// as the original: (7471*B + 38470*G + 19595*R) >> 16).
    /// </summary>
    public static int IntensityByte(ColorBgra c) => (7471 * c.B + 38470 * c.G + 19595 * c.R) >> 16;

    public static ColorBgra Gray(int intensity, byte alpha) =>
        new((byte)intensity, (byte)intensity, (byte)intensity, alpha);

    /// <summary>Largest alpha in the image, used by the alignment helpers.</summary>
    public static bool HasTransparentPixels(Surface surface)
    {
        foreach (var c in surface.Pixels)
        {
            if (c.A == 0) return true;
        }
        return false;
    }
}

/// <summary>Four-lane float vector matching the small SIMD vector used by the original code.</summary>
internal readonly struct Vec4
{
    public readonly float B;
    public readonly float G;
    public readonly float R;
    public readonly float A;

    public Vec4(float b, float g, float r, float a = 0f)
    {
        B = b;
        G = g;
        R = r;
        A = a;
    }

    public static Vec4 FromColor(ColorBgra c) => new(c.B, c.G, c.R, c.A);

    public static Vec4 FromRgb(ColorBgra c) => new(c.B, c.G, c.R);

    public static Vec4 Lerp(Vec4 x, Vec4 y, float t) => x + (y - x) * t;

    public float Dot(Vec4 other) => B * other.B + G * other.G + R * other.R + A * other.A;

    public float DistSquare(Vec4 other)
    {
        var d = this - other;
        return d.Dot(d);
    }

    public Vec4 ScaleToMax255()
    {
        float max = MathF.Max(MathF.Max(B, G), MathF.Max(R, A));
        return max > 255f ? new Vec4(B * 255f / max, G * 255f / max, R * 255f / max, A * 255f / max) : this;
    }

    public ColorBgra ToColor(byte alpha) =>
        new(PortMath.ToByte(B), PortMath.ToByte(G), PortMath.ToByte(R), alpha);

    public static Vec4 operator +(Vec4 left, Vec4 right) => new(left.B + right.B, left.G + right.G, left.R + right.R, left.A + right.A);

    public static Vec4 operator -(Vec4 left, Vec4 right) => new(left.B - right.B, left.G - right.G, left.R - right.R, left.A - right.A);

    public static Vec4 operator *(Vec4 left, Vec4 right) => new(left.B * right.B, left.G * right.G, left.R * right.R, left.A * right.A);

    public static Vec4 operator *(Vec4 left, float right) => new(left.B * right, left.G * right, left.R * right, left.A * right);
}
