// Curves+ — BitBrushLX port of pyrochild's "Curves+" adjustment for Paint.NET (reverse-engineered with ilspycmd).
//
// The settings are one curve set, edited with the host's curves editor (a port of pyrochild's CurveControl):
// a channel mode (Luminosity, RGB, HSV, CMYK, Alpha or Advanced — the ChannelMode order), a draw mode (Spline,
// Linear or Pencil), the Advanced input/output channels and one list of control points per channel. The
// twelve presets are the XML files embedded in the original.
//
// Rendering follows ConfigToken.MakeUop and the UnaryPixelHistogramOps curve classes exactly:
//   * tables: Spline = SplineInterpolator clamped and truncated; Linear = (byte)Lerp between neighbouring
//     points; Pencil = the value stored at each key (CurveMath.BuildTable);
//   * Luminosity adds Curve[I] − I to R, G and B (clamped); RGB and Alpha map their channels; CMYK maps C, M, Y
//     after removing K, maps K, and adds K back; HSV is the original's integer HSV round trip, including its
//     identity shortcut and rounding; Advanced reads one channel through the curve and writes it to another.

using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;

namespace BitBrush.Plugins.Ports.CurvesPlus;

public sealed class CurvesPlusPlugin : IEffectPlugin
{
    public string Id => "ports.curvesplus";
    public string Name => "Curves+";
    public string Version => "1.1.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new CurvesPlusEffect() };
}

/// <summary>Curves in Luminosity, RGB, HSV, CMYK, Alpha or Advanced (any channel to any channel) mode.</summary>
public sealed class CurvesPlusEffect : EffectBase
{
    private const int ModeL = 0, ModeRgb = 1, ModeHsv = 2, ModeCmyk = 3, ModeA = 4, ModeAdvanced = 5;
    // Channel order: A, R, G, B, C, M, Y, K, H, S, V, L.
    private const int ChA = 0, ChR = 1, ChG = 2, ChB = 3, ChC = 4, ChM = 5, ChY = 6, ChK = 7, ChH = 8, ChS = 9, ChV = 10, ChL = 11;

    public CurvesPlusEffect()
    {
        Add(EffectProperty.CurveSet("Curves", "Curves",
            new EffectCurveSet(ModeL, CurveMath.Spline, ChA, ChA, new[] { EffectCurveSet.Identity() }),
            new EffectCurveSetSpec(Modes(), new[] { "Spline", "Linear", "Pencil" }, AdvancedChannels, Presets())));
    }

    public override string Id => "port.curvesplus";
    public override string Name => "Curves+";
    public override string Category => "Color";
    public override string Description =>
        "Curves in Luminosity, RGB, HSV, CMYK or Alpha mode, or an Advanced curve from any channel to any channel.";
    public override bool IsAdjustment => true;

    private static readonly string[] AdvancedChannels =
    {
        "Alpha", "Red", "Green", "Blue", "Cyan", "Magenta", "Yellow", "Key/Black", "Hue", "Saturation", "Value/Brightness", "Luminosity",
    };

    private static ColorBgra Rgb(byte r, byte g, byte b) => new(b, g, r, 255);

    private static IReadOnlyList<EffectCurveMode> Modes()
    {
        var black = Rgb(0, 0, 0);
        return new[]
        {
            new EffectCurveMode("Luminosity", new[] { new EffectCurveChannel("Luminosity", black) }),
            new EffectCurveMode("RGB", new[]
            {
                new EffectCurveChannel("Red", Rgb(255, 0, 0)), new EffectCurveChannel("Green", Rgb(0, 128, 0)),
                new EffectCurveChannel("Blue", Rgb(0, 0, 255)),
            }),
            new EffectCurveMode("HSV", new[]
            {
                new EffectCurveChannel("Hue", Rgb(255, 0, 0)), new EffectCurveChannel("Saturation", Rgb(0, 0, 255)),
                new EffectCurveChannel("Value", black),
            }),
            new EffectCurveMode("CMYK", new[]
            {
                new EffectCurveChannel("Cyan", Rgb(0, 255, 255)), new EffectCurveChannel("Magenta", Rgb(255, 0, 255)),
                new EffectCurveChannel("Yellow", Rgb(255, 215, 0)), new EffectCurveChannel("Key", black),
            }),
            new EffectCurveMode("Alpha", new[] { new EffectCurveChannel("Alpha", black) }),
            new EffectCurveMode("Advanced", new[] { new EffectCurveChannel("Advanced", black) }, Advanced: true),
        };
    }

    private static CurvePoint[] P(params int[] xy)
    {
        var points = new CurvePoint[xy.Length / 2];
        for (int i = 0; i < points.Length; i++) points[i] = new CurvePoint(xy[2 * i], xy[2 * i + 1]);
        return points;
    }

    private static EffectNamedCurveSet Preset(string name, int mode, int draw, int input, int output, params CurvePoint[][] curves)
        => new(name, new EffectCurveSet(mode, draw, input, output, curves));

    /// <summary>The presets embedded in the original (Presets/*.xml), in manifest order.</summary>
    private static IReadOnlyList<EffectNamedCurveSet> Presets() => new[]
    {
            Preset("Darken", 0, 0, 0, 0, P(0, 0, 139, 115, 255, 255)),
            Preset("Fade", 2, 0, 0, 0, P(0, 0, 255, 255), P(0, 0, 255, 127), P(0, 64, 255, 255)),
            Preset("Hot", 1, 0, 0, 0, P(0, 0, 255, 255), P(0, 0, 167, 49, 255, 255), P(0, 0, 229, 28, 255, 255)),
            Preset("High Contrast", 0, 0, 0, 0, P(0, 0, 97, 30, 170, 215, 255, 255)),
            Preset("Increase Contrast", 0, 0, 0, 0, P(0, 0, 64, 46, 192, 208, 255, 255)),
            Preset("Invert Luminosity", 0, 0, 0, 0, P(0, 255, 255, 0)),
            Preset("Invert", 1, 0, 0, 0, P(0, 255, 255, 0), P(0, 255, 255, 0), P(0, 255, 255, 0)),
            Preset("Lighten", 0, 0, 0, 0, P(0, 0, 118, 140, 255, 255)),
            Preset("Negative", 1, 0, 0, 0, P(0, 255, 33, 255, 119, 127, 185, 0, 255, 0), P(0, 255, 28, 255, 77, 127, 132, 0, 255, 0), P(0, 255, 25, 255, 60, 127, 108, 0, 255, 0)),
            Preset("Flip Hue", 2, 0, 0, 0, P(0, 255, 255, 0), P(0, 0, 255, 255), P(0, 0, 255, 255)),
            Preset("Black & White", 2, 1, 0, 0, P(0, 0, 255, 255), P(0, 0, 255, 0), P(0, 0, 127, 0, 128, 255, 255, 255)),
            Preset("Desaturate", 2, 0, 0, 0, P(0, 0, 255, 255), P(0, 0, 255, 0), P(0, 0, 255, 255))
    };

    public override void Render(EffectRenderRequest r)
    {
        Surface src = r.Source, dst = r.Destination;
        RectI roi = r.Roi.Intersect(src.Bounds);
        if (roi.IsEmpty) return;

        EffectCurveSet set = r.Config.GetCurveSet("Curves");
        int channels = set.Mode switch { ModeRgb or ModeHsv => 3, ModeCmyk => 4, _ => 1 };
        var t = new byte[channels][];
        for (int i = 0; i < channels; i++)
        {
            var points = i < set.Curves.Count ? set.Curves[i] : EffectCurveSet.Identity();
            t[i] = CurveMath.BuildTable(points, set.DrawMode);
        }

        int input = set.InputChannel, output = set.OutputChannel;
        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            if ((y & 31) == 0) r.CancellationToken.ThrowIfCancellationRequested();
            int row = y * src.Width;
            for (int x = roi.X; x < roi.Right; x++)
            {
                ColorBgra c = src.Pixels[row + x];
                dst.Pixels[row + x] = set.Mode switch
                {
                    ModeRgb => new ColorBgra(t[2][c.B], t[1][c.G], t[0][c.R], c.A),
                    ModeA => new ColorBgra(c.B, c.G, c.R, t[0][c.A]),
                    ModeCmyk => Cmyk(c, t[0], t[1], t[2], t[3]),
                    ModeHsv => Hsv(c, t[0], t[1], t[2]),
                    ModeAdvanced => Advanced(c, t[0], input, output),
                    _ => Luminosity(c, t[0]),
                };
            }
        }
    }

    private static int Intensity(ColorBgra c) => (7471 * c.B + 38470 * c.G + 19595 * c.R) >> 16;
    private static byte Clamp(int v) => (byte)Math.Clamp(v, 0, 255);
    private static ColorBgra Clamped(int b, int g, int r, int a) => new(Clamp(b), Clamp(g), Clamp(r), Clamp(a));

    // LuminosityCurve.Apply
    private static ColorBgra Luminosity(ColorBgra c, byte[] curve)
    {
        int i = Intensity(c);
        int d = curve[i] - i;
        return Clamped(c.B + d, c.G + d, c.R + d, c.A);
    }

    // CmykCurve.Apply
    private static ColorBgra Cmyk(ColorBgra color, byte[] cc, byte[] cm, byte[] cy, byte[] ck)
    {
        int c = 255 - color.R, m = 255 - color.G, y = 255 - color.B;
        int k = Math.Min(Math.Min(c, m), y);
        c = cc[c - k];
        m = cm[m - k];
        y = cy[y - k];
        k = ck[k];
        c = Clamp(c + k);
        m = Clamp(m + k);
        y = Clamp(y + k);
        return new ColorBgra((byte)(255 - y), (byte)(255 - m), (byte)(255 - c), color.A);
    }

    // The integer HSV → RGB of the original, for a hue on the 0..1536 scale ("h6").
    private static ColorBgra FromHsv(int h6, int s, int v, byte alpha)
    {
        int f = h6 & 0xFF;
        int vs = (v * (255 - s) + 128) >> 8;
        switch (h6 >> 8)
        {
            case 0: return new ColorBgra((byte)vs, (byte)((v * (255 - ((s * (255 - f) + 128) >> 8)) + 128) >> 8), (byte)v, alpha);
            case 1: return new ColorBgra((byte)vs, (byte)v, (byte)((v * (255 - ((s * f + 128) >> 8)) + 128) >> 8), alpha);
            case 2: return new ColorBgra((byte)((v * (255 - ((s * (255 - f) + 128) >> 8)) + 128) >> 8), (byte)v, (byte)vs, alpha);
            case 3: return new ColorBgra((byte)v, (byte)((v * (255 - ((s * f + 128) >> 8)) + 128) >> 8), (byte)vs, alpha);
            case 4: return new ColorBgra((byte)v, (byte)vs, (byte)((v * (255 - ((s * (255 - f) + 128) >> 8)) + 128) >> 8), alpha);
            case 5: return new ColorBgra((byte)((v * (255 - ((s * f + 128) >> 8)) + 128) >> 8), (byte)vs, (byte)v, alpha);
            default: return default;
        }
    }

    // Hue on the 0..1536 scale (red, then green, then blue branch), wrapped to be non-negative.
    private static int Hue1536(ColorBgra c, int max, int delta)
    {
        int h = c.R == max ? IntDiv(255 * (c.G - c.B), delta)
              : c.G == max ? 512 + IntDiv(255 * (c.B - c.R), delta)
              : 1024 + IntDiv(255 * (c.R - c.G), delta);
        return h < 0 ? h + 1536 : h;
    }

    // HsvCurve.Apply(dst, src, length), step for step: the grey result for S' = 0 is overwritten by the
    // hue step that follows it, exactly as in the original.
    private static ColorBgra Hsv(ColorBgra c, byte[] curveH, byte[] curveS, byte[] curveV)
    {
        int h = 0, s = 0;
        int max = Math.Max(Math.Max(c.R, c.G), c.B);
        int v2 = curveV[max];
        if (v2 == 0) return new ColorBgra(0, 0, 0, c.A);

        int min = Math.Min(Math.Min(c.R, c.G), c.B);
        int delta = max - min;
        if (delta > 0) s = IntDiv(255 * delta, max);
        int s2 = curveS[s];
        if (s2 != 0) h = IntDiv(Hue1536(c, max, delta), 6);

        int h2 = curveH[h];
        if (h2 == h && s2 == s)
        {
            return new ColorBgra((byte)IntDiv(c.B * v2, max), (byte)IntDiv(c.G * v2, max), (byte)IntDiv(c.R * v2, max), c.A);
        }
        var result = FromHsv(h2 * 6, s2, v2, c.A);
        // An out-of-range sector leaves the source colour (the original copied it before the switch).
        return (h2 * 6) >> 8 is >= 0 and <= 5 ? result : c;
    }

    private static (int Max, int Delta, int S) MaxDeltaS(ColorBgra c)
    {
        int max = Math.Max(Math.Max(c.R, c.G), c.B);
        if (max == 0) return (0, 0, 0);
        int delta = max - Math.Min(Math.Min(c.R, c.G), c.B);
        return (max, delta, delta > 0 ? IntDiv(255 * delta, max) : 0);
    }

    // AdvancedCurve.Apply
    private static ColorBgra Advanced(ColorBgra c, byte[] curve, int input, int output)
    {
        int k = Math.Min(Math.Min(255 - c.R, 255 - c.G), 255 - c.B);
        int num;
        switch (input)
        {
            case ChA: num = curve[c.A]; break;
            case ChR: num = curve[c.R]; break;
            case ChG: num = curve[c.G]; break;
            case ChB: num = curve[c.B]; break;
            case ChC: num = curve[255 - c.R - k]; break;
            case ChM: num = curve[255 - c.G - k]; break;
            case ChY: num = curve[255 - c.B - k]; break;
            case ChK: num = curve[k]; break;
            case ChH:
            {
                var (max, delta, s) = MaxDeltaS(c);
                num = curve[s == 0 ? 0 : IntDiv(Hue1536(c, max, delta), 6)];
                break;
            }
            case ChS: num = curve[MaxDeltaS(c).S]; break;
            case ChV: num = curve[Math.Max(Math.Max(c.R, c.G), c.B)]; break;
            default: num = curve[Intensity(c)]; break;
        }

        switch (output)
        {
            case ChA: return new ColorBgra(c.B, c.G, c.R, (byte)num);
            case ChR: return new ColorBgra(c.B, c.G, (byte)num, c.A);
            case ChG: return new ColorBgra(c.B, (byte)num, c.R, c.A);
            case ChB: return new ColorBgra((byte)num, c.G, c.R, c.A);
            case ChC: return new ColorBgra(c.B, c.G, (byte)(255 - Math.Clamp(num + k, 0, 255)), c.A);
            case ChM: return new ColorBgra(c.B, (byte)(255 - Math.Clamp(num + k, 0, 255)), c.R, c.A);
            case ChY: return new ColorBgra((byte)(255 - Math.Clamp(num + k, 0, 255)), c.G, c.R, c.A);
            case ChK:
            {
                int r = 255 - c.R, g = 255 - c.G, b = 255 - c.B;
                return Clamped(255 - (b - k + num), 255 - (g - k + num), 255 - (r - k + num), c.A);
            }
            case ChH:
            {
                var (max, _, s) = MaxDeltaS(c);
                return FromHsv(num * 6, s, max, c.A);
            }
            case ChS:
            {
                var (max, delta, s) = MaxDeltaS(c);
                int h = s == 0 ? 0 : Hue1536(c, max, delta);
                return FromHsv(h, num, max, c.A);
            }
            case ChV:
            {
                int max = Math.Max(Math.Max(c.R, c.G), c.B);
                return new ColorBgra((byte)IntDiv(c.B * num, max), (byte)IntDiv(c.G * num, max), (byte)IntDiv(c.R * num, max), c.A);
            }
            default:
            {
                int i = Intensity(c);
                return Clamped(c.B + num - i, c.G + num - i, c.R + num - i, c.A);
            }
        }
    }


    // The original's integer division: multiply by a precomputed number, add a bias, then shift
    // bits right. Runs in 64 bits, which is what makes the large shifts correct. The shift count
    // needs no masking because C# already masks a long shift to six bits.
    private static int IntDiv(int x, int z)
    {
        int index = z * 3;
        return (int)((((long)x * MasTable[index]) + MasTable[index + 1]) >> (int)MasTable[index + 2]);
    }

    // 256 triples of (multiplier, addend, shift), z * 3 selects one. Carried over verbatim from
    // the original; the compiler folds it into the assembly's data section.
    private static readonly uint[] MasTable = new uint[768]
    {
        0u, 0u, 0u, 1u, 0u, 0u, 1u, 0u, 1u, 2863311531u, 0u, 33u,
        1u, 0u, 2u, 3435973837u, 0u, 34u, 2863311531u, 0u, 34u, 1227133513u, 1227133513u, 33u,
        1u, 0u, 3u, 954437177u, 0u, 33u, 3435973837u, 0u, 35u, 3123612579u, 0u, 35u,
        2863311531u, 0u, 35u, 1321528399u, 0u, 34u, 1227133513u, 1227133513u, 34u, 2290649225u, 0u, 35u,
        1u, 0u, 4u, 4042322161u, 0u, 36u, 954437177u, 0u, 34u, 3616814565u, 3616814565u, 36u,
        3435973837u, 0u, 36u, 3272356035u, 3272356035u, 36u, 3123612579u, 0u, 36u, 2987803337u, 0u, 36u,
        2863311531u, 0u, 36u, 1374389535u, 0u, 35u, 1321528399u, 0u, 35u, 2545165805u, 2545165805u, 36u,
        1227133513u, 1227133513u, 35u, 2369637129u, 0u, 36u, 2290649225u, 0u, 36u, 1108378657u, 1108378657u, 35u,
        1u, 0u, 5u, 1041204193u, 0u, 35u, 4042322161u, 0u, 37u, 1963413621u, 1963413621u, 36u,
        954437177u, 0u, 35u, 1857283155u, 1857283155u, 36u, 3616814565u, 3616814565u, 37u, 1762037865u, 1762037865u, 36u,
        3435973837u, 0u, 37u, 3352169597u, 0u, 37u, 3272356035u, 3272356035u, 37u, 799063683u, 0u, 35u,
        3123612579u, 0u, 37u, 1527099483u, 1527099483u, 36u, 2987803337u, 0u, 37u, 2924233053u, 0u, 37u,
        2863311531u, 0u, 37u, 1402438301u, 0u, 36u, 1374389535u, 0u, 36u, 2694881441u, 0u, 37u,
        1321528399u, 0u, 36u, 2593187801u, 2593187801u, 37u, 2545165805u, 2545165805u, 37u, 2498890063u, 2498890063u, 37u,
        1227133513u, 1227133513u, 36u, 1205604855u, 1205604855u, 36u, 2369637129u, 0u, 37u, 582368447u, 0u, 35u,
        2290649225u, 0u, 37u, 1126548799u, 0u, 36u, 1108378657u, 1108378657u, 36u, 1090785345u, 1090785345u, 36u,
        1u, 0u, 6u, 4228890877u, 0u, 38u, 1041204193u, 0u, 36u, 128207979u, 0u, 33u,
        4042322161u, 0u, 38u, 1991868891u, 0u, 37u, 1963413621u, 1963413621u, 37u, 3871519817u, 0u, 38u,
        954437177u, 0u, 36u, 941362695u, 941362695u, 36u, 1857283155u, 1857283155u, 37u, 458129845u, 0u, 35u,
        3616814565u, 3616814565u, 38u, 892460737u, 0u, 36u, 1762037865u, 1762037865u, 37u, 3479467177u, 0u, 38u,
        3435973837u, 0u, 38u, 3393554407u, 0u, 38u, 3352169597u, 0u, 38u, 827945503u, 0u, 36u,
        3272356035u, 3272356035u, 38u, 3233857729u, 0u, 38u, 799063683u, 0u, 36u, 789879043u, 0u, 36u,
        3123612579u, 0u, 38u, 3088515809u, 0u, 38u, 1527099483u, 1527099483u, 37u, 755159085u, 755159085u, 36u,
        2987803337u, 0u, 38u, 2955676419u, 0u, 38u, 2924233053u, 0u, 38u, 723362913u, 723362913u, 36u,
        2863311531u, 0u, 38u, 2833792855u, 2833792855u, 38u, 1402438301u, 0u, 37u, 2776544515u, 0u, 38u,
        1374389535u, 0u, 37u, 2721563435u, 2721563435u, 38u, 2694881441u, 0u, 38u, 2668717543u, 2668717543u, 38u,
        1321528399u, 0u, 37u, 654471207u, 654471207u, 36u, 2593187801u, 2593187801u, 38u, 2568952401u, 2568952401u, 38u,
        2545165805u, 2545165805u, 38u, 630453915u, 630453915u, 36u, 2498890063u, 2498890063u, 38u, 619094385u, 619094385u, 36u,
        1227133513u, 1227133513u, 37u, 2432547849u, 2432547849u, 38u, 1205604855u, 1205604855u, 37u, 2390242669u, 2390242669u, 38u,
        2369637129u, 0u, 38u, 587345955u, 587345955u, 36u, 582368447u, 0u, 36u, 1154949189u, 0u, 37u,
        2290649225u, 0u, 38u, 2271718239u, 2271718239u, 38u, 1126548799u, 0u, 37u, 2234779731u, 2234779731u, 38u,
        1108378657u, 1108378657u, 37u, 274877907u, 0u, 35u, 1090785345u, 1090785345u, 37u, 270549121u, 270549121u, 35u,
        1u, 0u, 7u, 266354561u, 0u, 35u, 4228890877u, 0u, 39u, 4196609267u, 0u, 39u,
        1041204193u, 0u, 37u, 4133502361u, 0u, 39u, 128207979u, 0u, 34u, 4072265289u, 0u, 39u,
        4042322161u, 0u, 39u, 125400505u, 0u, 34u, 1991868891u, 0u, 38u, 1977538899u, 0u, 38u,
        1963413621u, 1963413621u, 38u, 974744351u, 0u, 37u, 3871519817u, 0u, 39u, 3844446251u, 0u, 39u,
        954437177u, 0u, 37u, 3791419407u, 0u, 39u, 941362695u, 941362695u, 37u, 3739835469u, 0u, 39u,
        1857283155u, 1857283155u, 38u, 3689636335u, 0u, 39u, 458129845u, 0u, 36u, 910191745u, 0u, 37u,
        3616814565u, 3616814565u, 39u, 3593175255u, 0u, 39u, 892460737u, 0u, 37u, 3546811703u, 0u, 39u,
        1762037865u, 1762037865u, 38u, 875407347u, 0u, 37u, 3479467177u, 0u, 39u, 3457583735u, 3457583735u, 39u,
        3435973837u, 0u, 39u, 3414632385u, 0u, 39u, 3393554407u, 0u, 39u, 3372735055u, 0u, 39u,
        3352169597u, 0u, 39u, 1665926709u, 0u, 38u, 827945503u, 0u, 37u, 1645975491u, 0u, 38u,
        3272356035u, 3272356035u, 39u, 1626496491u, 0u, 38u, 3233857729u, 0u, 39u, 401868285u, 401868285u, 36u,
        799063683u, 0u, 37u, 3177779271u, 3177779271u, 39u, 789879043u, 0u, 37u, 1570730897u, 0u, 38u,
        3123612579u, 0u, 39u, 1552982525u, 1552982525u, 38u, 3088515809u, 0u, 39u, 1535630765u, 1535630765u, 38u,
        1527099483u, 1527099483u, 38u, 3037324939u, 0u, 39u, 755159085u, 755159085u, 37u, 3004130131u, 0u, 39u,
        2987803337u, 0u, 39u, 371456631u, 371456631u, 36u, 2955676419u, 0u, 39u, 2939870663u, 0u, 39u,
        2924233053u, 0u, 39u, 363595115u, 363595115u, 36u, 723362913u, 723362913u, 37u, 2878302691u, 0u, 39u,
        2863311531u, 0u, 39u, 356059465u, 0u, 36u, 2833792855u, 2833792855u, 39u, 352407573u, 352407573u, 36u,
        1402438301u, 0u, 38u, 2790638649u, 2790638649u, 39u, 2776544515u, 0u, 39u, 1381296015u, 0u, 38u,
        1374389535u, 0u, 38u, 42735993u, 0u, 33u, 2721563435u, 2721563435u, 39u, 2708156719u, 0u, 39u,
        2694881441u, 0u, 39u, 1340867839u, 0u, 38u, 2668717543u, 2668717543u, 39u, 663956297u, 0u, 37u,
        1321528399u, 0u, 38u, 2630410593u, 0u, 39u, 654471207u, 654471207u, 37u, 2605477791u, 0u, 39u,
        2593187801u, 2593187801u, 39u, 2581013211u, 0u, 39u, 2568952401u, 2568952401u, 39u, 1278501893u, 0u, 38u,
        2545165805u, 2545165805u, 39u, 1266718465u, 1266718465u, 38u, 630453915u, 630453915u, 37u, 313787565u, 313787565u, 36u,
        2498890063u, 2498890063u, 39u, 621895717u, 621895717u, 37u, 619094385u, 619094385u, 37u, 616318177u, 616318177u, 37u,
        1227133513u, 1227133513u, 38u, 2443359173u, 0u, 39u, 2432547849u, 2432547849u, 39u, 2421831779u, 2421831779u, 39u,
        1205604855u, 1205604855u, 38u, 1200340205u, 0u, 38u, 2390242669u, 2390242669u, 39u, 1189947649u, 1189947649u, 38u,
        2369637129u, 0u, 39u, 589866753u, 589866753u, 37u, 587345955u, 587345955u, 37u, 1169693221u, 1169693221u, 38u,
        582368447u, 0u, 37u, 144977799u, 144977799u, 35u, 1154949189u, 0u, 38u, 2300233531u, 0u, 39u,
        2290649225u, 0u, 39u, 285143057u, 0u, 36u, 2271718239u, 2271718239u, 39u, 2262369605u, 0u, 39u,
        1126548799u, 0u, 38u, 2243901281u, 2243901281u, 39u, 2234779731u, 2234779731u, 39u, 278216505u, 278216505u, 36u,
        1108378657u, 1108378657u, 38u, 1103927337u, 1103927337u, 38u, 274877907u, 0u, 36u, 2190262207u, 0u, 39u,
        1090785345u, 1090785345u, 38u, 2172947881u, 0u, 39u, 270549121u, 270549121u, 36u, 2155905153u, 0u, 39u,
    };
}
