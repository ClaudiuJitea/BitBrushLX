using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.Gradient;

public sealed class GradientPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.gradient";
    public string Name => "Gradient";
    public string Version => "1.0.0";
    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new FourCornerGradientEffect() };
}

public sealed class FourCornerGradientEffect : EffectBase
{
    public FourCornerGradientEffect()
    {
        Add(EffectProperty.Color("TopLeft", "Top Left Color", ColorBgra.Black));
        Add(EffectProperty.Color("TopRight", "Top Right Color", ColorBgra.Black));
        Add(EffectProperty.Color("BottomLeft", "Bottom Left Color", ColorBgra.White));
        Add(EffectProperty.Color("BottomRight", "Bottom Right Color", ColorBgra.White));
        Add(EffectProperty.Double("HorizontalMidpoint", "Horizontal Midpoint", 0, -1, 1, 0.1));
        Add(EffectProperty.Double("VerticalMidpoint", "Vertical Midpoint", 0, -1, 1, 0.1));
        Add(EffectProperty.Bool("Dithering", "Use high quality dithering", true));
    }

    public override string Id => "pluginsbitbrushlx.gradient.fourcorner";
    public override string Name => "Gradient";
    public override string Category => "Render";
    public override string Description => "Fills the image with a gradient interpolated between four corner colors.";

    public override void Render(EffectRenderRequest request)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        EffectConfig config = request.Config;

        ColorBgra topLeft = config.GetColor("TopLeft");
        ColorBgra topRight = config.GetColor("TopRight");
        ColorBgra bottomLeft = config.GetColor("BottomLeft");
        ColorBgra bottomRight = config.GetColor("BottomRight");
        double midpointX = config.GetDouble("HorizontalMidpoint");
        double midpointY = config.GetDouble("VerticalMidpoint");
        bool dithering = config.GetBool("Dithering");

        if (topLeft == topRight && topRight == bottomLeft && bottomLeft == bottomRight)
        {
            destination.Clear(topLeft);
            request.Progress?.Report(1);
            return;
        }

        int width = source.Width;
        int height = source.Height;
        double horizontalMid = (midpointX + 1.0) / 2.0;
        double verticalMid = (midpointY + 1.0) / 2.0;

        var xFactors = new float[width];
        for (int x = 0; x < width; x++) xFactors[x] = (float)Factor(x, width, horizontalMid);

        var tl = Vec4.FromColor(topLeft);
        var tr = Vec4.FromColor(topRight);
        var bl = Vec4.FromColor(bottomLeft);
        var br = Vec4.FromColor(bottomRight);
        ColorBgra[] dst = destination.Pixels;
        int done = 0;

        Parallel.For(0, height, new ParallelOptions { CancellationToken = request.CancellationToken }, y =>
        {
            float fy = (float)Factor(y, height, verticalMid);
            Vec4 top = Vec4.Lerp(tl, bl, fy);
            Vec4 bottom = Vec4.Lerp(tr, br, fy);
            Vec4 error = dithering
                ? new Vec4(
                    (float)Random.Shared.NextDouble() - 0.5f,
                    (float)Random.Shared.NextDouble() - 0.5f,
                    (float)Random.Shared.NextDouble() - 0.5f,
                    (float)Random.Shared.NextDouble() - 0.5f)
                : default;

            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                Vec4 value = Vec4.Lerp(top, bottom, xFactors[x]);
                if (dithering)
                {
                    value += error;
                }

                ColorBgra quantized = value.ToColor(PortMath.ToByte(value.A));
                dst[row + x] = quantized;
                if (dithering)
                {
                    var quantizedVector = new Vec4(quantized.B, quantized.G, quantized.R, quantized.A);
                    error = value - quantizedVector;
                }
            }

            int d = Interlocked.Increment(ref done);
            if ((d & 15) == 0) request.Progress?.Report(d / (double)height);
        });

        request.Progress?.Report(1);
    }

    private static double Factor(int x, double max, double m)
    {
        double num = x / max;
        if (m == 0.5) return num;
        if (m == 0.0) return (-0.5 * num + 1.0) * num + 0.5;
        if (m == 1.0) return num * num * 0.5;
        if (num <= m)
        {
            double curvature = (m - 0.5) / m;
            return (curvature * num / m + 1.0 - 2.0 * curvature) * num;
        }

        double c = (m - 0.5) / ((m - 1.0) * (m - 1.0));
        double b = 1.0 - 2.0 * m * c;
        double a = 1.0 - c - b;
        return (c * num + b) * num + a;
    }
}
