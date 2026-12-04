using BitBrush.Core;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Support;

/// <summary>HSV/HSL conversions matching the classic Paint.NET helpers used by the BoltBait effects.</summary>
internal readonly record struct Hsv(int Hue, int Saturation, int Value);

internal static class PdnColor
{
    public static Hsv ToHsv(ColorBgra c)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        int min = Math.Min(c.R, Math.Min(c.G, c.B));
        int delta = max - min;
        int hue = 0;
        if (delta != 0)
        {
            if (max == c.R) hue = (int)(60.0 * ((c.G - c.B) / (double)delta));
            else if (max == c.G) hue = (int)(60.0 * (2.0 + (c.B - c.R) / (double)delta));
            else hue = (int)(60.0 * (4.0 + (c.R - c.G) / (double)delta));
            if (hue < 0) hue += 360;
        }
        int saturation = max == 0 ? 0 : (int)(100.0 * delta / max + 0.5);
        int value = (int)(100.0 * max / 255.0 + 0.5);
        return new Hsv(hue, saturation, value);
    }

    public static ColorBgra FromHsv(int hue, int saturation, int value)
    {
        hue %= 360; if (hue < 0) hue += 360;
        saturation = Math.Clamp(saturation, 0, 100);
        value = Math.Clamp(value, 0, 100);
        double v = value / 100.0;
        double s = saturation / 100.0;
        if (s <= 0) return ColorBgra.FromNormalized(v, v, v);
        double h = hue / 60.0;
        int sector = (int)Math.Floor(h) % 6;
        double f = h - Math.Floor(h);
        double p = v * (1 - s);
        double q = v * (1 - s * f);
        double t = v * (1 - s * (1 - f));
        (double r, double g, double b) = sector switch
        {
            0 => (v, t, p),
            1 => (q, v, p),
            2 => (p, v, t),
            3 => (p, q, v),
            4 => (t, p, v),
            _ => (v, p, q),
        };
        return ColorBgra.FromNormalized(r, g, b);
    }

    public static ColorBgra FromHsl(double h, double s, double l, byte alpha = 255)
    {
        h -= Math.Floor(h);
        s = Math.Clamp(s, 0, 1);
        l = Math.Clamp(l, 0, 1);
        if (s <= 1e-9) return ColorBgra.FromNormalized(l, l, l, alpha);
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        double p = 2 * l - q;
        return ColorBgra.FromNormalized(Hue(p, q, h + 1.0 / 3), Hue(p, q, h), Hue(p, q, h - 1.0 / 3), alpha);
    }

    public static (double H, double S, double L) ToHsl(ColorBgra c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2;
        if (max - min < 1e-9) return (0, 0, l);
        double d = max - min;
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h / 6, s, l);
    }

    private static double Hue(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 1.0 / 2) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }

    public static ColorBgra SetHueSaturationLightness(ColorBgra c, double hueDeltaDegrees, double saturationFactor, double lightnessDelta)
    {
        var (h, s, l) = ToHsl(c);
        h += hueDeltaDegrees / 360.0;
        s = Math.Clamp(s * saturationFactor, 0, 1);
        l = Math.Clamp(l + lightnessDelta, 0, 1);
        return FromHsl(h, s, l, c.A);
    }

    public static ColorBgra TemperatureTint(ColorBgra c, double temperature, double tint)
    {
        // Paint.NET's TemperatureAndTintEffect: warm/cool and magenta/green shifts in RGB.
        double r = c.R, g = c.G, b = c.B;
        if (temperature > 0)
        {
            r += 60 * temperature; g += 20 * temperature; b -= 60 * temperature;
        }
        else if (temperature < 0)
        {
            r += 60 * temperature; g -= 10 * temperature; b -= 60 * temperature;
        }
        if (tint > 0) { r += 40 * tint; b += 40 * tint; g -= 40 * tint; }
        else if (tint < 0) { r += 40 * tint; b += 40 * tint; g -= 40 * tint; }
        return new ColorBgra(Compat.ClampToByte(b), Compat.ClampToByte(g), Compat.ClampToByte(r), c.A);
    }

    public static ColorBgra Invert(ColorBgra c) => new((byte)(255 - c.B), (byte)(255 - c.G), (byte)(255 - c.R), c.A);

    public static double Luminance01(ColorBgra c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    public static ColorBgra Gray(byte v, byte a = 255) => new(v, v, v, a);
}
