using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.Blurs;

public sealed class BlursPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.blurs";
    public string Name => "Blurs";
    public string Version => "1.0.0";
    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[]
    {
        new AverageBlurEffect(),
        new SmartBlurEffect(),
    };
}

public sealed class AverageBlurEffect : EffectBase
{
    public AverageBlurEffect()
    {
        Add(EffectProperty.Int("Radius", "Radius", 3, 0, 50, "px"));
    }

    public override string Id => "pluginsbitbrushlx.blurs.average";
    public override string Name => "Average Blur";
    public override string Category => "Blurs";
    public override string Description => "Blurs by averaging every pixel inside a circular neighbourhood.";

    public override void Render(EffectRenderRequest request)
    {
        int radius = request.Config.GetInt("Radius");
        if (radius < 1)
        {
            request.Destination.CopyPixelsFrom(request.Source);
            request.Progress?.Report(1);
            return;
        }

        DiskKernel.AverageBlur(request.Source, request.Destination, radius, request.CancellationToken, request.Progress);
    }
}

public sealed class SmartBlurEffect : EffectBase
{
    public SmartBlurEffect()
    {
        Add(EffectProperty.Int("Radius", "Radius", 3, 0, 25, "px"));
        Add(EffectProperty.Double("Strength", "Strength", 0.1, 0, 1, 0.05));
    }

    public override string Id => "pluginsbitbrushlx.blurs.smart";
    public override string Name => "Smart Blur";
    public override string Category => "Blurs";
    public override string Description =>
        "Blurs only pixels whose colour is close to their neighbours, preserving edges inside a circular radius.";

    public override void Render(EffectRenderRequest request)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        EffectConfig config = request.Config;

        int radius = config.GetInt("Radius");
        double strength = config.GetDouble("Strength");

        if (radius < 1 || strength <= 0)
        {
            destination.CopyPixelsFrom(source);
            request.Progress?.Report(1);
            return;
        }

        if (strength >= 1.0)
        {
            DiskKernel.AverageBlur(source, destination, radius, request.CancellationToken, request.Progress);
            return;
        }

        byte[] circle = DiskKernel.Circle(radius);
        int threshold = (int)(strength * strength * 260100.0);
        int width = source.Width;
        int height = source.Height;
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;
        int done = 0;

        int[] rowOffsets = new int[radius * 2 + 1];
        int[] halfWidths = new int[radius * 2 + 1];
        for (int i = -radius; i <= radius; i++)
        {
            rowOffsets[i + radius] = i;
            halfWidths[i + radius] = circle[Math.Abs(i)];
        }

        Parallel.For(0, height, new ParallelOptions { CancellationToken = request.CancellationToken }, y =>
        {
            int dstRow = y * width;
            for (int x = 0; x < width; x++)
            {
                Vec4 center = Vec4.FromColor(src[dstRow + x]);
                var sum = new Vec4(0, 0, 0, 0);
                int count = 0;

                for (int slice = 0; slice < rowOffsets.Length; slice++)
                {
                    int sy = y + rowOffsets[slice];
                    if (sy < 0) sy = 0;
                    else if (sy >= height) sy = height - 1;
                    int srcRow = sy * width;
                    int halfWidth = halfWidths[slice];

                    Vec4 middle = Vec4.FromColor(src[srcRow + x]);
                    if (center.DistSquare(middle) <= threshold)
                    {
                        sum += middle;
                        count++;
                    }

                    // The original samples clamped left/right coordinates, duplicating edge
                    // pixels when the disk is clipped by the image border.
                    for (int step = 1; step <= halfWidth; step++)
                    {
                        int leftX = x - step;
                        if (leftX < 0) leftX = 0;
                        int rightX = x + step;
                        if (rightX >= width) rightX = width - 1;

                        Vec4 left = Vec4.FromColor(src[srcRow + leftX]);
                        if (center.DistSquare(left) <= threshold)
                        {
                            sum += left;
                            count++;
                        }

                        Vec4 right = Vec4.FromColor(src[srcRow + rightX]);
                        if (center.DistSquare(right) <= threshold)
                        {
                            sum += right;
                            count++;
                        }
                    }
                }

                if (count == 0)
                {
                    dst[dstRow + x] = src[dstRow + x];
                }
                else
                {
                    dst[dstRow + x] = new ColorBgra(
                        PortMath.ToByte(sum.B / count),
                        PortMath.ToByte(sum.G / count),
                        PortMath.ToByte(sum.R / count),
                        PortMath.ToByte(sum.A / count));
                }
            }

            int d = Interlocked.Increment(ref done);
            if ((d & 3) == 0) request.Progress?.Report(d / (double)height);
        });

        request.Progress?.Report(1);
    }
}
