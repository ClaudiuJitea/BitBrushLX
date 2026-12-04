using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.MakeTransparent;

public sealed class MakeTransparentPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.maketransparent";
    public string Name => "Make Transparent";
    public string Version => "1.0.0";
    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new MakeColorTransparentEffect() };
}

public sealed class MakeColorTransparentEffect : EffectBase
{
    public MakeColorTransparentEffect()
    {
        Add(EffectProperty.Color("Color", "Color", ColorBgra.White));
        Add(EffectProperty.Double("Power", "Power", 0.1, 0, 1, 0.01));
        Add(EffectProperty.Double("Tolerance", "Full transparency threshold", 0.1, 0, 1, 0.01));
    }

    public override string Id => "pluginsbitbrushlx.maketransparent.makecolor";
    public override string Name => "Make Color Transparent";
    public override string Category => "Color";
    public override bool IsAdjustment => true;
    public override string Description =>
        "Removes a chosen background colour, keeping a soft edge controlled by power and tolerance.";

    public override void Render(EffectRenderRequest request)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        EffectConfig config = request.Config;

        ColorBgra background = config.GetColor("Color");
        double power = config.GetDouble("Power");
        double tolerance = config.GetDouble("Tolerance");

        uint match = background.ToUInt32() & 0x00FFFFFFu;

        if (power == 0.0)
        {
            ColorBgra[] src = source.Pixels;
            ColorBgra[] dst = destination.Pixels;
            Parallel.For(0, dst.Length, new ParallelOptions { CancellationToken = request.CancellationToken }, i =>
            {
                uint bgra = src[i].ToUInt32();
                dst[i] = (bgra & 0x00FFFFFFu) == match ? ColorBgra.Transparent : src[i];
            });
            request.Progress?.Report(1);
            return;
        }

        float toleranceSquared = (float)(tolerance * tolerance);
        int num = C(background.B) + C(background.G) + C(background.R);
        float multiplier = (float)(1.0 / (num * power * power));
        Vec4 bg = new(background.B, background.G, background.R);
        ColorBgra[] srcPixels = source.Pixels;
        ColorBgra[] dstPixels = destination.Pixels;

        Parallel.For(0, dstPixels.Length, new ParallelOptions { CancellationToken = request.CancellationToken }, i =>
        {
            ColorBgra pixel = srcPixels[i];
            if (pixel.A == 0)
            {
                dstPixels[i] = ColorBgra.Transparent;
                return;
            }

            var vector = new Vec4(pixel.B, pixel.G, pixel.R);
            float distance = bg.DistSquare(vector) * multiplier;
            if (distance >= 1f)
            {
                dstPixels[i] = pixel;
            }
            else if (distance <= toleranceSquared)
            {
                dstPixels[i] = ColorBgra.Transparent;
            }
            else
            {
                float root = MathF.Sqrt(distance);
                Vec4 shifted = (vector - bg) * (1f / root) + bg;
                byte alpha = PortMath.ToByte(root * pixel.A);
                dstPixels[i] = new ColorBgra(PortMath.ToByte(shifted.B), PortMath.ToByte(shifted.G), PortMath.ToByte(shifted.R), alpha);
            }
        });

        request.Progress?.Report(1);
    }

    /// <summary>Distance of a channel from the middle of the range, squared (original helper C).</summary>
    private static int C(byte channel)
    {
        int v = channel >= 128 ? channel : 255 - channel;
        return v * v;
    }
}
