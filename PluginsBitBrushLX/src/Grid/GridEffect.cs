using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.Grid;

/// <summary>
/// Draws evenly spaced horizontal and vertical grid lines.
/// </summary>
public sealed class GridPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.grid";
    public string Name => "Grid";
    public string Version => "1.0.0";
    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new GridlinesEffect() };
}

public sealed class GridlinesEffect : EffectBase
{
    public GridlinesEffect()
    {
        Add(EffectProperty.Int("HorizontalSpacing", "Horizontal spacing", 10, 0, 100, "px"));
        Add(EffectProperty.Int("VerticalSpacing", "Vertical spacing", 10, 0, 100, "px"));
        Add(EffectProperty.Color("Color", "Color", ColorBgra.Black));
    }

    public override string Id => "pluginsbitbrushlx.grid.gridlines";
    public override string Name => "Gridlines";
    public override string Category => "Render";
    public override string Description =>
        "Draws a grid over the image. A spacing of zero disables lines in that direction.";

    public override void Render(EffectRenderRequest request)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        EffectConfig config = request.Config;

        int horizontalSpacing = config.GetInt("HorizontalSpacing");
        int verticalSpacing = config.GetInt("VerticalSpacing");
        ColorBgra lineColor = config.GetColor("Color");

        if ((horizontalSpacing == 0 && verticalSpacing == 0) || lineColor.A == 0)
        {
            destination.CopyPixelsFrom(source);
            return;
        }

        int width = source.Width;
        int height = source.Height;
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;
        bool opaque = lineColor.A == byte.MaxValue;

        Parallel.For(0, height, new ParallelOptions { CancellationToken = request.CancellationToken }, y =>
        {
            bool rowLine = verticalSpacing != 0 && y % verticalSpacing == 0;
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                bool columnLine = horizontalSpacing != 0 && x % horizontalSpacing == 0;
                ColorBgra pixel = src[row + x];
                dst[row + x] = rowLine || columnLine
                    ? (opaque ? lineColor : PortMath.AlphaBlend(lineColor, pixel))
                    : pixel;
            }
        });

        request.Progress?.Report(1);
    }
}
