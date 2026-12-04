using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.Duotones;

public sealed class DuotonesPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.duotones";
    public string Name => "Duotones";
    public string Version => "1.0.0";
    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[]
    {
        new DuotoneLightEffect(),
        new DuotoneInkEffect(),
        new DuotoneRecolorEffect(),
    };
}

public sealed class DuotoneLightEffect : EffectBase
{
    public DuotoneLightEffect()
    {
        Add(EffectProperty.Color("Color1", "Light Color 1", ColorBgra.White));
        Add(EffectProperty.Color("Color2", "Light Color 2", new ColorBgra(0x31, 0x62, 0x7F, 0xFF)));
    }

    public override string Id => "pluginsbitbrushlx.duotones.light";
    public override string Name => "Duotone Light";
    public override string Category => "Color";
    public override bool IsAdjustment => true;
    public override string Description => "Projects the image onto the plane spanned by two light colours.";

    public override void Render(EffectRenderRequest request)
    {
        var map = DuotoneMath.AdditiveDuotone(request.Config.GetColor("Color1"), request.Config.GetColor("Color2"));
        DuotoneMath.RenderMap(request, map);
    }
}

public sealed class DuotoneInkEffect : EffectBase
{
    public DuotoneInkEffect()
    {
        Add(EffectProperty.Color("Color1", "Ink Color 1", ColorBgra.Transparent));
        Add(EffectProperty.Color("Color2", "Ink Color 2", new ColorBgra(0x31, 0x62, 0x7F, 0xFF)));
    }

    public override string Id => "pluginsbitbrushlx.duotones.ink";
    public override string Name => "Duotone Ink on Paper";
    public override string Category => "Color";
    public override bool IsAdjustment => true;
    public override string Description => "Projects the image onto the plane spanned by two subtractive ink colours.";

    public override void Render(EffectRenderRequest request)
    {
        var map = DuotoneMath.SubtractiveDuotone(request.Config.GetColor("Color1"), request.Config.GetColor("Color2"));
        DuotoneMath.RenderMap(request, map);
    }
}

public sealed class DuotoneRecolorEffect : EffectBase
{
    public DuotoneRecolorEffect()
    {
        Add(EffectProperty.Color("Color1", "Color 1", ColorBgra.Black));
        Add(EffectProperty.Color("Color2", "Color 2", new ColorBgra(0xB0, 0xE0, 0xFF, 0xFF)));
    }

    public override string Id => "pluginsbitbrushlx.duotones.recolor";
    public override string Name => "Duotone Recolor";
    public override string Category => "Color";
    public override bool IsAdjustment => true;
    public override string Description => "Duotone mapping stretched to black and white so the original brightness range is kept.";

    public override void Render(EffectRenderRequest request)
    {
        ColorBgra color1 = request.Config.GetColor("Color1");
        ColorBgra color2 = request.Config.GetColor("Color2");
        var map = DuotoneMath.AdditiveDuotone(color1, color2);

        Surface source = request.Source;
        Surface destination = request.Destination;
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;
        var black = new Vec4(0, 0, 0);
        var white = new Vec4(255, 255, 255);

        Parallel.For(0, dst.Length, new ParallelOptions { CancellationToken = request.CancellationToken }, i =>
        {
            ColorBgra pixel = src[i];
            double intensity = PortMath.Intensity(pixel);
            ColorBgra mapped = map(pixel);
            double mappedIntensity = PortMath.Intensity(mapped);
            var vector = new Vec4(mapped.B, mapped.G, mapped.R);

            Vec4 result;
            if (intensity <= mappedIntensity)
            {
                float t = mappedIntensity <= 0 ? 0 : (float)(intensity / mappedIntensity);
                result = Vec4.Lerp(black, vector, Math.Clamp(t, 0f, 1f));
            }
            else
            {
                double denominator = 1.0 - mappedIntensity;
                float t = denominator <= 0 ? 1 : (float)((intensity - mappedIntensity) / denominator);
                result = Vec4.Lerp(vector, white, Math.Clamp(t, 0f, 1f));
            }

            dst[i] = result.ToColor(pixel.A);
        });

        request.Progress?.Report(1);
    }
}

internal static class DuotoneMath
{
    public static void RenderMap(EffectRenderRequest request, Func<ColorBgra, ColorBgra> map)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;
        Parallel.For(0, dst.Length, new ParallelOptions { CancellationToken = request.CancellationToken }, i =>
        {
            dst[i] = map(src[i]);
        });
        request.Progress?.Report(1);
    }

    public static Func<ColorBgra, ColorBgra> SubtractiveDuotone(ColorBgra a, ColorBgra b)
    {
        ColorBgra ca = Complement(a);
        ColorBgra cb = Complement(b);
        var additive = AdditiveDuotone(ca, cb);
        return s => Complement(additive(Complement(s)));
    }

    private static ColorBgra Complement(ColorBgra c) =>
        new((byte)(255 - c.B), (byte)(255 - c.G), (byte)(255 - c.R), (byte)(255 - c.A));

    /// <summary>
    /// Exact transcription of Adjustments.AdditiveDuotone: the source colour is projected onto
    /// the convex region generated by the two colour vectors (a parallelogram clipped to 0..1
    /// in both directions), then scaled to the 0..255 cube.
    /// </summary>
    public static Func<ColorBgra, ColorBgra> AdditiveDuotone(ColorBgra a, ColorBgra b)
    {
        a = Mask(a);
        b = Mask(b);

        if ((b.ToUInt32() & 0x00FFFFFFu) == 0)
        {
            if ((a.ToUInt32() & 0x00FFFFFFu) == 0)
            {
                return s => new ColorBgra(0, 0, 0, s.A);
            }
            b = a;
            a = ColorBgra.Transparent;
        }
        else if (a.R * b.G == b.R * a.G && a.B * b.G == b.B * a.G && a.R * b.B == b.R * a.B)
        {
            var av = Vec4.FromRgb(a);
            var bv = Vec4.FromRgb(b);
            a = ColorBgra.Transparent;
            b = BestColor(av + bv, 0);
        }

        if ((a.ToUInt32() & 0x00FFFFFFu) == 0)
        {
            ColorBgra c = b;
            uint cBgra = c.ToUInt32() & 0x00FFFFFFu;
            var cv = new Vec4(c.B, c.G, c.R);
            float cc = cv.Dot(cv);
            return s =>
            {
                var v = new Vec4(s.B, s.G, s.R);
                float dot = v.Dot(cv);
                return dot > cc
                    ? new ColorBgra(c.B, c.G, c.R, s.A)
                    : BestColor(cv * (dot / cc), s.A);
            };
        }

        var av2 = new Vec4(a.B, a.G, a.R);
        var bv2 = new Vec4(b.B, b.G, b.R);
        ColorBgra maxColor = BestColor(av2 + bv2, 0);
        float aa = av2.Dot(av2);
        float bb = bv2.Dot(bv2);
        float ab = av2.Dot(bv2);
        float determinant = aa * bb - ab * ab;
        float multiplier = 1f / determinant;
        ColorBgra edgeA = a;
        ColorBgra edgeB = b;

        if (ab == 0f)
        {
            return s =>
            {
                var v = new Vec4(s.B, s.G, s.R);
                float x = v.Dot(av2) / aa;
                float y = v.Dot(bv2) / bb;
                if (x >= 1f)
                {
                    if (y >= 1f) return new ColorBgra(maxColor.B, maxColor.G, maxColor.R, s.A);
                    x = 1f;
                }
                else if (y > 1f)
                {
                    y = 1f;
                }
                return BestColor(av2 * x + bv2 * y, s.A);
            };
        }

        float maxA = aa;
        float maxB = bb;
        float edgeADotB = ab;
        return s =>
        {
            var v = new Vec4(s.B, s.G, s.R);
            float dotA = v.Dot(av2);
            float dotB = v.Dot(bv2);
            float x = (maxB * dotA - edgeADotB * dotB) * multiplier;
            float y = (maxA * dotB - edgeADotB * dotA) * multiplier;

            if (x <= 0f)
            {
                if (dotB <= maxB)
                {
                    return BestColor(bv2 * (dotB / maxB), s.A);
                }
                float towardA = (v - bv2).Dot(av2);
                if (towardA < 0f) return new ColorBgra(edgeB.B, edgeB.G, edgeB.R, s.A);
                if (towardA < maxA)
                {
                    return BestColor(bv2 + av2 * (towardA / maxA), s.A);
                }
            }
            else if (y <= 0f)
            {
                if (dotA <= maxA)
                {
                    return BestColor(av2 * (dotA / maxA), s.A);
                }
                float towardB = (v - av2).Dot(bv2);
                if (towardB < 0f) return new ColorBgra(edgeA.B, edgeA.G, edgeA.R, s.A);
                if (towardB < maxB)
                {
                    return BestColor(av2 + bv2 * (towardB / maxB), s.A);
                }
            }
            else if (x > 1f)
            {
                if (y < 1f)
                {
                    float towardB = (v - av2).Dot(bv2);
                    if (towardB < maxB)
                    {
                        return BestColor(av2 + bv2 * (towardB / maxB), s.A);
                    }
                }
            }
            else
            {
                if (y <= 1f)
                {
                    return BestColor(av2 * x + bv2 * y, s.A);
                }
                float towardA = (v - bv2).Dot(av2);
                if (towardA < maxA)
                {
                    return BestColor(bv2 + av2 * (towardA / maxA), s.A);
                }
            }

            return new ColorBgra(maxColor.B, maxColor.G, maxColor.R, s.A);
        };
    }

    private static ColorBgra Mask(ColorBgra c) => new(c.B, c.G, c.R, 0);

    private static ColorBgra BestColor(Vec4 v, byte alpha) => v.ScaleToMax255().ToColor(alpha);
}
