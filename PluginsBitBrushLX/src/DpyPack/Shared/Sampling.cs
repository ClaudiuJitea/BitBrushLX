using BitBrush.Core;

namespace PluginsBitBrushLX.DpyPack.Shared;

/// <summary>
/// Resampling for the distort effects. Colours are weighted by alpha (premultiplied) so the colour of
/// transparent pixels never bleeds into edges; outside the image is transparent, as in the originals.
/// </summary>
internal struct ColorAccumulator
{
    private double _b, _g, _r, _a;

    public void Add(ColorBgra c, double weight)
    {
        double wa = c.A * weight;
        _b += c.B * wa;
        _g += c.G * wa;
        _r += c.R * wa;
        _a += wa;
    }

    public readonly ColorBgra Result()
    {
        if (_a <= 0.5) return ColorBgra.Transparent;
        return new ColorBgra(Clamp(_b / _a), Clamp(_g / _a), Clamp(_r / _a), Clamp(_a));
    }

    private static byte Clamp(double v) => v >= 255 ? (byte)255 : v <= 0 ? (byte)0 : (byte)(v + 0.5);
}

internal static class Sampling
{
    public static ColorBgra At(Surface s, int x, int y) =>
        (uint)x < (uint)s.Width && (uint)y < (uint)s.Height ? s[x, y] : ColorBgra.Transparent;

    public static ColorBgra Bilinear(Surface s, double x, double y)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        double fx = x - x0, fy = y - y0;
        var acc = new ColorAccumulator();
        acc.Add(At(s, x0, y0), (1 - fx) * (1 - fy));
        acc.Add(At(s, x0 + 1, y0), fx * (1 - fy));
        acc.Add(At(s, x0, y0 + 1), (1 - fx) * fy);
        acc.Add(At(s, x0 + 1, y0 + 1), fx * fy);
        return acc.Result();
    }

    /// <summary>
    /// Keys cubic with parameter -<paramref name="sharpness"/> (0.5 is Catmull-Rom; larger is crisper),
    /// the kernel of the original Rotate/Zoom+. Samples beyond the image repeat the nearest edge pixel.
    /// </summary>
    public static ColorBgra Bicubic(Surface s, double x, double y, double sharpness)
    {
        int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
        double a = -sharpness;
        var acc = new ColorAccumulator();
        for (int ky = iy - 1; ky <= iy + 2; ky++)
        {
            double wy = Kernel(Math.Abs(y - ky), a);
            int py = Math.Clamp(ky, 0, s.Height - 1);
            for (int kx = ix - 1; kx <= ix + 2; kx++)
            {
                double w = Kernel(Math.Abs(x - kx), a) * wy;
                acc.Add(s[Math.Clamp(kx, 0, s.Width - 1), py], w);
            }
        }
        return acc.Result();
    }

    private static double Kernel(double d, double a) =>
        d <= 1 ? (a + 2) * d * d * d - (a + 3) * d * d + 1
        : d < 2 ? a * d * d * d - 5 * a * d * d + 8 * a * d - 4 * a
        : 0;
}
