// Gradient Mapping — BitBrushLX port of pyrochild's "Gradient Mapping" adjustment for Paint.NET
// (reverse-engineered with ilspycmd).
//
// For every pixel the original reads one channel (luminance by default) through its ColorPlus helper, adds
// the offset (wrapping modulo 256, or clamping when "Wrap" is off) and looks the result up in a 256-entry
// table built from the gradient at positions i / 255f (UnaryPixelHistogramOps.GradientMap). Unless "Lock
// alpha" is on, the alpha comes from the gradient as well.
//
// The gradient is a full multi-stop gradient, edited with the host's gradient editor; its colour at a
// position is pyrochild's Gradient.GetColor (gamma-correct blending between neighbouring stops), which the
// host's EffectGradient implements. The thirteen presets are the original dialog's built-in ones, and the
// default is its black-to-white gradient.
//
// Channel maths (ColorPlus): C/M/Y = max − channel, K = 255 − max, H and S use pyrochild's reciprocal-multiply
// integer division (IntDiv, carried over verbatim), V = max, L = (7471·B + 38470·G + 19595·R) >> 16.

using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;

namespace BitBrush.Plugins.Ports.GradientMapping;

public sealed class GradientMappingPlugin : IEffectPlugin
{
    public string Id => "ports.gradientmapping";
    public string Name => "Gradient Mapping";
    public string Version => "1.1.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new GradientMappingEffect() };
}

/// <summary>Repaints the picture with a gradient, indexed by one channel of each pixel.</summary>
public sealed class GradientMappingEffect : EffectBase
{
    private const string PropGradient = "Gradient";
    private const string PropChannel = "Channel";
    private const string PropWrap = "Wrap";
    private const string PropLockAlpha = "LockAlpha";
    private const string PropOffset = "Offset";

    public GradientMappingEffect()
    {
        Add(EffectProperty.Gradient(PropGradient, "Gradient", EffectGradient.BlackToWhite, new EffectGradientSpec(Presets())));
        Add(EffectProperty.Enum(PropChannel, "Input channel", 11,
            "Alpha", "Red", "Green", "Blue", "Cyan", "Magenta", "Yellow", "Black (K)", "Hue", "Saturation", "Value", "Luminosity"));
        Add(EffectProperty.Int(PropOffset, "Offset", 0, -255, 255));
        Add(EffectProperty.Bool(PropWrap, "Wrap", true));
        Add(EffectProperty.Bool(PropLockAlpha, "Lock alpha", false));
    }

    public override string Id => "port.gradientmapping";
    public override string Name => "Gradient Mapping";
    public override string Category => "Color";
    public override string Description =>
        "Repaints the picture in a gradient: one channel of each pixel picks the colour along the gradient.";
    public override bool IsAdjustment => true;

    private static ColorBgra Rgb(byte r, byte g, byte b) => new(b, g, r, 255);

    private static EffectGradient G(params (double Pos, ColorBgra Color)[] stops)
        => new(stops.Select(s => new EffectGradientStop(s.Pos, s.Color)));

    /// <summary>ConfigDialog.AddDefaultPresets, with System.Drawing's named colours spelled out.</summary>
    private static IReadOnlyList<EffectNamedGradient> Presets()
    {
        ColorBgra black = Rgb(0, 0, 0), white = Rgb(255, 255, 255), red = Rgb(255, 0, 0), yellow = Rgb(255, 255, 0),
            lime = Rgb(0, 255, 0), blue = Rgb(0, 0, 255), indigo = Rgb(75, 0, 130), cyan = Rgb(0, 255, 255),
            orangeRed = Rgb(255, 69, 0);
        return new[]
        {
            new EffectNamedGradient("Rainbow", G((0.0, red), (1.0 / 6.0, Rgb(255, 165, 0)), (1.0 / 3.0, yellow), (0.5, lime),
                (2.0 / 3.0, blue), (5.0 / 6.0, indigo), (1.0, Rgb(238, 130, 238)))),
            new EffectNamedGradient("High Contrast", G((0.6, black), (0.75, white))),
            new EffectNamedGradient("Hot", G((0.2, black), (0.75, red), (0.95, yellow), (1.0, white))),
            new EffectNamedGradient("Synthwave", G((0.0, indigo), (1.0 / 3.0, Rgb(255, 20, 147)), (2.0 / 3.0, orangeRed), (1.0, cyan))),
            new EffectNamedGradient("Sepia", G((0.0, Rgb(29, 17, 9)), (0.5, Rgb(112, 66, 20)), (1.0, Rgb(222, 196, 151)))),
            new EffectNamedGradient("Duotone Blue", G((0.0, Rgb(0, 0, 128)), (1.0, white))),
            new EffectNamedGradient("Thermal", G((0.0, black), (0.2, blue), (0.4, lime), (0.6, yellow), (0.8, red), (1.0, white))),
            new EffectNamedGradient("Cyanotype", G((0.0, Rgb(10, 20, 60)), (1.0, Rgb(220, 235, 250)))),
            new EffectNamedGradient("Posterize Grays", G((0.0, black), (1.0 / 3.0, Rgb(85, 85, 85)), (2.0 / 3.0, Rgb(170, 170, 170)), (1.0, white))),
            new EffectNamedGradient("Cotton Candy", G((0.0, Rgb(255, 182, 213)), (0.5, Rgb(200, 170, 230)), (1.0, Rgb(150, 220, 255)))),
            new EffectNamedGradient("Toxic", G((0.0, black), (0.5, Rgb(100, 255, 20)), (1.0, Rgb(173, 255, 47)))),
            new EffectNamedGradient("Fire", G((0.0, black), (0.4, red), (0.7, orangeRed), (1.0, yellow))),
            new EffectNamedGradient("Vaporwave", G((0.0, cyan), (0.5, Rgb(255, 0, 255)), (1.0, indigo))),
        };
    }

    public override void Render(EffectRenderRequest r)
    {
        Surface src = r.Source;
        Surface dst = r.Destination;
        EffectConfig config = r.Config;
        EffectGradient gradient = config.GetGradient(PropGradient);
        int channel = config.GetInt(PropChannel);
        int offset = config.GetInt(PropOffset);
        bool wrap = config.GetBool(PropWrap);
        bool lockAlpha = config.GetBool(PropLockAlpha);

        RectI roi = r.Roi.Intersect(src.Bounds);
        if (roi.IsEmpty) return;

        // An empty gradient renders nothing in the original: the layer stays as it was.
        if (gradient.Stops.Count == 0)
        {
            CopySource(r);
            return;
        }

        var table = new ColorBgra[256];
        for (int i = 0; i < 256; i++)
        {
            float position = i / 255f;
            table[i] = gradient.GetColor(position);
        }

        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            int row = y * src.Width;
            for (int x = roi.X; x < roi.Right; x++)
            {
                ColorBgra color = src.Pixels[row + x];
                int level = LevelOf(color, channel) + offset;
                level = wrap ? (level & 255) : Math.Clamp(level, 0, 255);
                ColorBgra mapped = table[level];
                dst.Pixels[row + x] = lockAlpha ? mapped.WithAlpha(color.A) : mapped;
            }
        }
    }

    // One channel of the pixel, in the original's Channel order: A, R, G, B, C, M, Y, K, H, S, V, L.
    private static int LevelOf(ColorBgra color, int channel)
    {
        int r = color.R, g = color.G, b = color.B;
        switch (channel)
        {
            case 0: return color.A;
            case 1: return r;
            case 2: return g;
            case 3: return b;
        }

        int max = Math.Max(r, Math.Max(g, b));
        int min = Math.Min(r, Math.Min(g, b));
        int delta = max - min;
        switch (channel)
        {
            case 4: return max - r;
            case 5: return max - g;
            case 6: return max - b;
            case 7: return 255 - max;
            case 8: return Hue(r, g, b, max, delta);
            case 9: return max == 0 || delta == 0 ? 0 : IntDiv(255 * delta, max) & 255;
            case 10: return max;
            default: return (7471 * b + 38470 * g + 19595 * r) >> 16;
        }
    }

    // ColorPlus.H: red first, then green, then blue (so a green/blue tie takes the green branch), on a 0..1536
    // scale divided by 6 and cast to a byte.
    private static int Hue(int r, int g, int b, int max, int delta)
    {
        if (max == 0 || delta == 0) return 0;
        int scaled = r == max ? IntDiv(255 * (g - b), delta)
                   : g == max ? 512 + IntDiv(255 * (b - r), delta)
                   :            1024 + IntDiv(255 * (r - g), delta);
        return IntDiv(scaled, 6) & 255;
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
