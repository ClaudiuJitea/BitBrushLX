using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;

namespace BitBrush.Plugins.Ports.Stitch;

/// <summary>
/// Linux port of the Paint.NET "Stitch" effect (original: a .NET Framework 2.0
/// PaintDotNet.Effects plugin). Behaviour is transcribed from the decompiled
/// original; only the surrounding API changed.
/// </summary>
public sealed class StitchPlugin : IEffectPlugin
{
    public string Id => "ports.stitch";

    public string Name => "Stitch";

    public string Version => "1.1.0";

    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new StitchEffect() };
}

/// <summary>
/// Two crossed shears. A seeded offset table holds constant runs of <c>Width</c>
/// rows; each output pixel is displaced along both axes by an amount looked up
/// from that table at an index that depends on its own coordinates.
/// </summary>
public sealed class StitchEffect : EffectBase
{
    // The original XORs the user's Seed with a byte taken from the clock at
    // construction, so one plugin instance keeps producing the same pattern
    // while the "Randomize" property still lets the user pick another one.
    private readonly byte _instanceSeed;

    public StitchEffect()
    {
        _instanceSeed = (byte)DateTime.Now.Ticks;

        Add(EffectProperty.Int("Distance", "Distance", 5, 1, 1000));
        Add(EffectProperty.Bool("Wrap", "Wrap", false));
        Add(EffectProperty.Int("Width", "Width", 1, 1, 100));
        Add(EffectProperty.Angle("Angle1", "Angle 1", 45.0));
        Add(EffectProperty.Angle("Angle2", "Angle 2", -45.0));
        Add(EffectProperty.Int("Seed", "Randomize seed", 0, 0, 255));
    }

    public override string Id => "port.stitch.distort";

    public override string Name => "Stitch";

    public override string Category => "Distort";

    public override string Description =>
        "Crossed shears driven by a seeded table of constant-width offsets, giving a stitched fabric look.";

    public override void Render(EffectRenderRequest request)
    {
        Surface src = request.Source;
        Surface dst = request.Destination;
        EffectConfig config = request.Config;

        double angle1 = config.GetDouble("Angle1");
        double angle2 = config.GetDouble("Angle2");
        int width = config.GetInt("Width");
        int distance = config.GetInt("Distance");
        bool wrap = config.GetBool("Wrap");
        int seed = config.GetInt("Seed") ^ _instanceSeed;

        RectI roi = request.Roi.Intersect(src.Bounds);
        if (roi.IsEmpty)
        {
            return;
        }

        if (width < 1)
        {
            width = 1;
        }

        // First shear is measured from the vertical (90 degrees minus Angle1),
        // the second one directly from Angle2.
        double shearA = 90.0 - angle1;
        double shearB = angle2;

        // When either shear is off-axis the original widens the jitter by one.
        int spread = distance;
        if (shearA % 90.0 != 0.0 || shearB % 90.0 != 0.0)
        {
            spread++;
        }

        int len = Math.Max(roi.Height, roi.Width);
        if (len <= 0)
        {
            return;
        }

        int[] offsets = new int[len];
        Random random = new Random(seed);
        for (int i = 0; i < len; i += width)
        {
            int value = random.Next(-spread, spread + 1);
            int end = Math.Min(i + width, len);
            for (int j = i; j < end; j++)
            {
                offsets[j] = value;
            }
        }

        // The original feeds degrees straight into Math.Tan / Math.Cos, which
        // expect radians. That is what the shipped effect does, so it is kept.
        double tanA = Math.Tan(shearA);
        double cosA = Math.Cos(shearA);
        double tanB = Math.Tan(shearB);
        double cosB = Math.Cos(shearB);

        int sourceWidth = src.Width;
        int sourceHeight = src.Height;
        int lastIndex = len - 1;
        IProgress<double>? progress = request.Progress;

        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            if (request.CancellationToken.IsCancellationRequested)
            {
                return;
            }

            for (int x = roi.X; x < roi.Right; x++)
            {
                int indexA = Math.Clamp((int)Math.Abs((tanA * y + x) % len), 0, lastIndex);
                int offsetX = x + (int)(cosA * offsets[indexA]);

                int indexB = Math.Clamp((int)Math.Abs((tanB * x + y) % len), 0, lastIndex);
                int offsetY = y + (int)(cosB * offsets[indexB]);

                if (offsetX >= 0 && offsetX < sourceWidth && offsetY >= 0 && offsetY < sourceHeight)
                {
                    dst[x, y] = src[offsetX, offsetY];
                }
                else if (wrap)
                {
                    int wrappedX = Math.Abs((offsetX + (offsetX < sourceWidth ? sourceWidth : 0)) % sourceWidth);
                    int wrappedY = Math.Abs((offsetY + (offsetY < sourceHeight ? sourceHeight : 0)) % sourceHeight);
                    dst[x, y] = src[wrappedX, wrappedY];
                }
                else
                {
                    dst[x, y] = ColorBgra.Transparent;
                }
            }

            if (progress is not null && ((y - roi.Y) & 7) == 7)
            {
                progress.Report((double)(y - roi.Y + 1) / roi.Height);
            }
        }

        progress?.Report(1);
    }
}
