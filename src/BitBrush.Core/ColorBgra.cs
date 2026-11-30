using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace BitBrush.Core;

/// <summary>
/// Straight-alpha 32bpp BGRA colour, layout-compatible with little-endian BGRA byte order.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly struct ColorBgra : IEquatable<ColorBgra>
{
    public readonly byte B;
    public readonly byte G;
    public readonly byte R;
    public readonly byte A;

    public ColorBgra(byte b, byte g, byte r, byte a)
    {
        B = b;
        G = g;
        R = r;
        A = a;
    }

    public static readonly ColorBgra Zero = new(0, 0, 0, 0);
    public static readonly ColorBgra Black = new(0, 0, 0, 255);
    public static readonly ColorBgra White = new(255, 255, 255, 255);
    public static readonly ColorBgra Transparent = new(0, 0, 0, 0);

    public static ColorBgra FromArgb(byte a, byte r, byte g, byte b) => new(b, g, r, a);

    public static ColorBgra FromUInt32(uint bgra) =>
        new((byte)(bgra & 0xFF), (byte)((bgra >> 8) & 0xFF), (byte)((bgra >> 16) & 0xFF), (byte)(bgra >> 24));

    public uint ToUInt32() => (uint)(B | (G << 8) | (R << 16) | (A << 24));

    public static ColorBgra FromHex(string hex)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 6) hex = "FF" + hex;
        if (hex.Length != 8) throw new FormatException("Expected AARRGGBB or RRGGBB.");
        uint v = Convert.ToUInt32(hex, 16);
        return FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    public string ToHex() => $"{A:X2}{R:X2}{G:X2}{B:X2}";

    public ColorBgra WithAlpha(byte a) => new(B, G, R, a);

    /// <summary>
    /// Scale only the alpha channel, leaving colour channels untouched.
    /// </summary>
    public ColorBgra ScaleAlpha(byte alpha) => new(B, G, R, ByteMath.FastScale(A, alpha));

    /// <summary>Straight-alpha lerp; used by effects that need float interpolation.</summary>
    public static ColorBgra Lerp(ColorBgra a, ColorBgra b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return new(
            (byte)Math.Round(a.B + (b.B - a.B) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.A + (b.A - a.A) * t));
    }

    public (double R, double G, double B) ToNormalized() => (R / 255.0, G / 255.0, B / 255.0);

    public static ColorBgra FromNormalized(double r, double g, double b, byte a = 255)
    {
        return new(ToByte(b), ToByte(g), ToByte(r), a);
        static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v * 255.0), 0, 255);
    }

    public bool Equals(ColorBgra other) => B == other.B && G == other.G && R == other.R && A == other.A;
    public override bool Equals(object? obj) => obj is ColorBgra other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(B, G, R, A);
    public static bool operator ==(ColorBgra left, ColorBgra right) => left.Equals(right);
    public static bool operator !=(ColorBgra left, ColorBgra right) => !left.Equals(right);
    public override string ToString() => $"#{ToHex()}";
}

/// <summary>Integer helpers with exact 8-bit scaling semantics.</summary>
public static class ByteMath
{
    /// <summary>
    /// Returns round(x*frac/255) using a shift/add sequence.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte FastScale(byte x, byte frac)
    {
        int num = x * frac + 128;
        return (byte)(((num >> 8) + num) >> 8);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Div(int numerator, int denominator) => numerator / denominator;

    public static byte Clamp(int v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
    public static byte Clamp(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
}
