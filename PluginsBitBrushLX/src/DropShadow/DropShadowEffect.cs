using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.DropShadow;

public sealed class DropShadowPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.dropshadow";
    public string Name => "Drop Shadow";
    public string Version => "1.0.0";
    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new DropShadowEffect() };
}

public sealed class DropShadowEffect : EffectBase
{
    public DropShadowEffect()
    {
        Add(EffectProperty.Int("OffsetX", "Offset X", 0, -120, 120, "px"));
        Add(EffectProperty.Int("OffsetY", "Offset Y", 0, -120, 120, "px"));
        Add(EffectProperty.Int("WideningRadius", "Widening Radius", 5, 0, 120, "px"));
        Add(EffectProperty.Int("BlurRadius", "Blur Radius", 5, 0, 120, "px"));
        Add(EffectProperty.Color("ShadowColor", "Shadow Color", ColorBgra.Black));
        Add(EffectProperty.Bool("KeepOriginal", "Keep original image", true));
    }

    public override string Id => "pluginsbitbrushlx.dropshadow.drop";
    public override string Name => "Drop Shadow";
    public override string Category => "Object";
    public override string Description =>
        "Adds a dropped shadow built from the layer's alpha channel, with widening, blur and offset controls.";

    public override void Render(EffectRenderRequest request)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        EffectConfig config = request.Config;

        int offsetX = config.GetInt("OffsetX");
        int offsetY = config.GetInt("OffsetY");
        int wideningRadius = config.GetInt("WideningRadius");
        int blurRadius = config.GetInt("BlurRadius");
        ColorBgra shadowColor = config.GetColor("ShadowColor");
        bool keepOriginal = config.GetBool("KeepOriginal");

        if (shadowColor.A == 0)
        {
            if (keepOriginal) destination.CopyPixelsFrom(source);
            else destination.Clear(ColorBgra.Transparent);
            request.Progress?.Report(1);
            return;
        }

        int width = source.Width;
        int height = source.Height;
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;
        CancellationToken cancellationToken = request.CancellationToken;

        byte[] widened = DiskKernel.WidenAlpha(source, wideningRadius, cancellationToken);
        request.Progress?.Report(0.35);
        byte[] blurred = DiskKernel.AverageAlpha(widened, width, height, blurRadius, cancellationToken);
        request.Progress?.Report(0.7);

        int done = 0;
        Parallel.For(0, height, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
            int row = y * width;
            int sy = y - offsetY;
            bool rowInside = (uint)sy < (uint)height;
            for (int x = 0; x < width; x++)
            {
                int sx = x - offsetX;
                byte alpha = rowInside && (uint)sx < (uint)width ? blurred[sy * width + sx] : (byte)0;
                byte shadowAlpha = PortMath.ToByte(alpha * (shadowColor.A / 255.0));
                ColorBgra pixel = src[row + x];

                if (keepOriginal)
                {
                    dst[row + x] = pixel.A == byte.MaxValue
                        ? pixel
                        : PortMath.AlphaBlend(pixel, new ColorBgra(shadowColor.B, shadowColor.G, shadowColor.R, shadowAlpha));
                }
                else
                {
                    dst[row + x] = new ColorBgra(shadowColor.B, shadowColor.G, shadowColor.R, shadowAlpha);
                }
            }

            int d = Interlocked.Increment(ref done);
            if ((d & 15) == 0) request.Progress?.Report(0.7 + 0.3 * (d / (double)height));
        });

        request.Progress?.Report(1);
    }
}
