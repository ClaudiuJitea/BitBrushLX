using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;

namespace PluginsBitBrushLX.FadeEdge;

public sealed class FadeEdgePlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.fadeedge";
    public string Name => "Fade Edge";
    public string Version => "1.0.0";
    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new FadeEdgeEffect() };
}

public sealed class FadeEdgeEffect : EffectBase
{
    public FadeEdgeEffect()
    {
        Add(EffectProperty.Enum("Shape", "Shape", 0, "Rectangular", "Circular"));
        Add(EffectProperty.Int("Width", "Width", 20, 0, 200, "px"));
        Add(EffectProperty.Double("Power", "Power", 1.0, 0, 10, 0.5));
    }

    public override string Id => "pluginsbitbrushlx.fadeedge.fade";
    public override string Name => "Fade Edge";
    public override string Category => "Photo";
    public override string Description => "Fades the edges of the image to transparency with a rectangular or circular falloff.";

    public override void Render(EffectRenderRequest request)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        EffectConfig config = request.Config;

        int shape = config.GetInt("Shape");
        int width = config.GetInt("Width");
        double power = config.GetDouble("Power");

        if (width <= 0)
        {
            destination.CopyPixelsFrom(source);
            request.Progress?.Report(1);
            return;
        }

        if (shape == 1)
        {
            RenderCircular(request, width, power);
        }
        else
        {
            RenderRectangular(request, width, power);
        }

        request.Progress?.Report(1);
    }

    private static void RenderRectangular(EffectRenderRequest request, int width, double power)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        int w = source.Width;
        int h = source.Height;
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;

        var factors = new float[width];
        for (int i = 0; i < width; i++)
        {
            factors[i] = (float)Math.Pow((double)(i + 1) / (width + 1), power);
        }

        int left = width;
        int top = width;
        int right = w - width;
        int bottom = h - width;

        Parallel.For(0, h, new ParallelOptions { CancellationToken = request.CancellationToken }, y =>
        {
            int row = y * w;
            bool verticalOutside = y < top || y >= bottom;
            int verticalIndex = Math.Min(y, h - 1 - y);
            for (int x = 0; x < w; x++)
            {
                ColorBgra pixel = src[row + x];
                if (!verticalOutside && x >= left && x < right)
                {
                    dst[row + x] = pixel;
                    continue;
                }

                int index;
                if (verticalOutside)
                {
                    index = Math.Min(Math.Min(x, verticalIndex), w - 1 - x);
                }
                else
                {
                    index = Math.Min(x, w - 1 - x);
                }

                if (index < 0 || index >= width)
                {
                    dst[row + x] = pixel;
                    continue;
                }

                byte alpha = (byte)Math.Clamp((int)(pixel.A * factors[index]), 0, 255);
                dst[row + x] = new ColorBgra(pixel.B, pixel.G, pixel.R, alpha);
            }
        });
    }

    private static void RenderCircular(EffectRenderRequest request, int width, double power)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        int w = source.Width;
        int h = source.Height;
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;

        int centerX2 = w - 1;
        int centerY2 = h - 1;
        int outerDiameter = Math.Min(w, h);
        int squareInnerDiameter = Square(Math.Max(0, outerDiameter - width * 2));
        double outer = outerDiameter + 2.0;
        double band = width * 2.0 + 2.0;
        double inverseBand = 1.0 / band;

        Parallel.For(0, h, new ParallelOptions { CancellationToken = request.CancellationToken }, y =>
        {
            int row = y * w;
            int y2 = y * 2;
            int deltaY = Square(y2 - centerY2);
            int outerSquared = Square(outerDiameter) - deltaY;
            int innerSquared = squareInnerDiameter - deltaY;

            for (int x = 0; x < w; x++)
            {
                ColorBgra pixel = src[row + x];
                int deltaX = Square(x * 2 - centerX2);

                if (deltaX <= innerSquared)
                {
                    dst[row + x] = pixel;
                }
                else if (deltaX >= outerSquared)
                {
                    dst[row + x] = new ColorBgra(pixel.B, pixel.G, pixel.R, 0);
                }
                else
                {
                    double factor = Math.Pow((outer - Math.Sqrt(deltaX + deltaY)) * inverseBand, power);
                    byte alpha = (byte)Math.Clamp((int)(pixel.A * factor), 0, 255);
                    dst[row + x] = new ColorBgra(pixel.B, pixel.G, pixel.R, alpha);
                }
            }
        });
    }

    private static int Square(int value) => value * value;
}
