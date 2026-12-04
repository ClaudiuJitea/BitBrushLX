using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using BitBrush.Plugins.Ports.Common;

namespace BitBrush.Plugins.Ports.PixelatePlus;

/// <summary>
/// Linux port of the Paint.NET "Pixelate+" effect.
/// Breaks the image into a grid of cells anchored at the top-left corner and
/// fills each cell with one representative colour chosen from that cell.
/// </summary>
public sealed class PixelatePlusPlugin : IEffectPlugin
{
    public string Id => "ports.pixelateplus";

    public string Name => "Pixelate+";

    public string Version => "1.1.0";

    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new PixelatePlusEffect() };
}

/// <summary>
/// The ported effect. Property names, order, defaults and limits follow the original.
/// </summary>
public sealed class PixelatePlusEffect : EffectBase
{
    public PixelatePlusEffect()
    {
        Add(EffectProperty.Int("Width", "Cell width", 2, 1, 200));
        Add(EffectProperty.Int("Height", "Cell height", 2, 1, 200));
        Add(EffectProperty.Bool("Square", "Keep square", true));
        // Index 0 must be "Blend whole cell": that is the original's default and the
        // order of its sampling-method list is the order of the enum, not of the menu.
        Add(EffectProperty.Enum(
            "Sample",
            "Sampling method",
            0,
            "Blend whole cell",
            "Blend corners",
            "Use top-left corner"));
    }

    public override string Id => "port.pixelateplus";

    public override string Name => "Pixelate+";

    public override string Category => "Blurs";

    public override string Description =>
        "Pixelates with separate cell width and height and a choice of how each cell's colour is picked.";

    public override void Render(EffectRenderRequest request)
    {
        Surface src = request.Source;
        Surface dst = request.Destination;

        RectI roi = request.Roi.Intersect(src.Bounds);
        if (roi.IsEmpty)
        {
            return;
        }

        int cellWidth = Math.Max(1, request.Config.GetInt("Width"));
        int cellHeight = Math.Max(1, request.Config.GetInt("Height"));

        // The original ties the two sizes together with a "link values" rule driven by
        // the Square checkbox. There is no rule object here, so height simply follows
        // width whenever the box is ticked.
        if (request.Config.GetBool("Square"))
        {
            cellHeight = cellWidth;
        }

        int sample = request.Config.GetInt("Sample");
        RectI dstBounds = dst.Bounds;

        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            if (request.CancellationToken.IsCancellationRequested)
            {
                return;
            }

            int nextY = y + 1;

            for (int x = roi.X; x < roi.Right; x++)
            {
                RectI cell = GetCellBox(x, y, cellWidth, cellHeight).Intersect(dstBounds);
                ColorBgra color = ComputeCellColor(x, y, src, cellWidth, cellHeight, sample);

                // The original clips the fill to the render rectangle and the grid cell,
                // then jumps the loop cursor to the far edge of the cell so each cell is
                // only computed once. The Math.Max guards keep the cursor moving forward
                // even if the destination is smaller than the source.
                int right = Math.Max(Math.Min(roi.Right, cell.Right), x + 1);
                nextY = Math.Max(Math.Min(roi.Bottom, cell.Bottom), y + 1);

                for (int yy = y; yy < nextY; yy++)
                {
                    for (int xx = x; xx < right; xx++)
                    {
                        dst[xx, yy] = color;
                    }
                }

                x = right - 1;
            }

            y = nextY - 1;
        }

        request.Progress?.Report(1.0);
    }

    /// <summary>
    /// The grid cell containing (x, y). Cells are anchored on a grid starting at the
    /// origin, which is what the original does — so the grid does not shift when the
    /// render happens tile by tile.
    /// </summary>
    private static RectI GetCellBox(int x, int y, int cellWidth, int cellHeight)
    {
        int left = x - (x % cellWidth);
        int top = y - (y % cellHeight);
        return new RectI(left, top, cellWidth, cellHeight);
    }

    /// <summary>Picks the one colour that stands for the whole cell.</summary>
    private static ColorBgra ComputeCellColor(int x, int y, Surface src, int cellWidth, int cellHeight, int sample)
    {
        RectI cellBox = GetCellBox(x, y, cellWidth, cellHeight).Intersect(src.Bounds);
        if (cellBox.IsEmpty)
        {
            return ColorBgra.Transparent;
        }

        switch (sample)
        {
            case 2: // "Use top-left corner"
                return src[cellBox.X, cellBox.Y];

            case 1: // "Blend corners"
            {
                int right = cellBox.Right - 1;
                int bottom = cellBox.Bottom - 1;
                ColorBgra bottomLeft = src[cellBox.X, bottom];
                ColorBgra bottomRight = src[right, bottom];
                ColorBgra topLeft = src[cellBox.X, cellBox.Y];
                ColorBgra topRight = src[right, cellBox.Y];
                return BlendCorners(bottomLeft, bottomRight, topLeft, topRight);
            }

            case 0: // "Blend whole cell"
                return AverageCell(src, cellBox);

            default:
                // The original throws ArgumentException("sample") here; an unknown value
                // from a hand-edited config is not worth crashing the renderer over.
                return AverageCell(src, cellBox);
        }
    }

    /// <summary>Average of every pixel in the cell, channel by channel.</summary>
    /// <summary>ColorBgra.Blend over every pixel of the cell: alpha-weighted, truncating.</summary>
    private static ColorBgra AverageCell(Surface src, RectI cell)
    {
        var colors = new ColorBgra[cell.Width * cell.Height];
        int i = 0;
        for (int y = cell.Y; y < cell.Bottom; y++)
        {
            Array.Copy(src.Pixels, y * src.Width + cell.X, colors, i, cell.Width);
            i += cell.Width;
        }
        return Pdn.Blend(colors);
    }

    /// <summary>ColorBgra.BlendColors4W16IP with a quarter weight each: alpha-weighted.</summary>
    private static ColorBgra BlendCorners(ColorBgra bottomLeft, ColorBgra bottomRight, ColorBgra topLeft, ColorBgra topRight)
        => Pdn.BlendColors4W16IP(topLeft, 16384u, topRight, 16384u, bottomLeft, 16384u, bottomRight, 16384u);
}
