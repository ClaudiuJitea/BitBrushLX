using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.ObjectAlign;

public sealed class ObjectAlignPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.objectalign";
    public string Name => "Object Align";
    public string Version => "1.0.0";
    public string Author => "PluginsBitBrushLX";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[]
    {
        new AlignEffect(AlignMode.Top),
        new AlignEffect(AlignMode.Bottom),
        new AlignEffect(AlignMode.Left),
        new AlignEffect(AlignMode.Right),
        new AlignEffect(AlignMode.CenterHorizontal),
        new AlignEffect(AlignMode.CenterVertical),
        new AlignEffect(AlignMode.CenterBoth),
    };
}

public enum AlignMode
{
    Top,
    Bottom,
    Left,
    Right,
    CenterHorizontal,
    CenterVertical,
    CenterBoth,
}

/// <summary>
/// Aligns the non-transparent content inside the selection against the selection bounds, as the
/// classic effects do. BitBrushLX passes the selection bounds as <see cref="EffectRenderRequest.Roi"/>
/// (the whole layer when nothing is selected) and blends the result through the selection mask.
/// </summary>
public sealed class AlignEffect : EffectBase
{
    private readonly AlignMode _mode;

    public AlignEffect(AlignMode mode) => _mode = mode;

    public override string Id => _mode switch
    {
        AlignMode.Top => "pluginsbitbrushlx.objectalign.top",
        AlignMode.Bottom => "pluginsbitbrushlx.objectalign.bottom",
        AlignMode.Left => "pluginsbitbrushlx.objectalign.left",
        AlignMode.Right => "pluginsbitbrushlx.objectalign.right",
        AlignMode.CenterHorizontal => "pluginsbitbrushlx.objectalign.centerhorizontal",
        AlignMode.CenterVertical => "pluginsbitbrushlx.objectalign.centervertical",
        _ => "pluginsbitbrushlx.objectalign.centerboth",
    };

    public override string Name => _mode switch
    {
        AlignMode.Top => "Vertical: Top",
        AlignMode.Bottom => "Vertical: Bottom",
        AlignMode.Left => "Horizontal: Left",
        AlignMode.Right => "Horizontal: Right",
        AlignMode.CenterHorizontal => "Center Horizontally",
        AlignMode.CenterVertical => "Center Vertically",
        _ => "Center Both",
    };

    // Object Align used to have its own submenu; in BitBrushLX it joins the existing Object submenu.
    public override string Category => "Object";

    public override string Description =>
        "Aligns the object in the selection to the selection (the whole layer when nothing is selected).";

    public override void Render(EffectRenderRequest request)
    {
        Surface source = request.Source;
        Surface destination = request.Destination;
        int width = source.Width;

        // Everything outside the frame is left untouched; the host's selection mask clips the result anyway.
        destination.CopyPixelsFrom(source);

        RectI frame = request.Roi.Intersect(source.Bounds);
        if (frame.IsEmpty || AlphaBounds(source, frame) is not { } box)
        {
            request.Progress?.Report(1);
            return;
        }

        // Same translations as the original Get*Translation overrides.
        (int dx, int dy) = _mode switch
        {
            AlignMode.Top => (0, frame.Y - box.Y),
            AlignMode.Bottom => (0, frame.Bottom - box.Bottom),
            AlignMode.Left => (frame.X - box.X, 0),
            AlignMode.Right => (frame.Right - box.Right, 0),
            AlignMode.CenterHorizontal => ((2 * frame.X + frame.Width - (2 * box.X + box.Width)) / 2, 0),
            AlignMode.CenterVertical => (0, (2 * frame.Y + frame.Height - (2 * box.Y + box.Height)) / 2),
            _ => ((2 * frame.X + frame.Width - (2 * box.X + box.Width)) / 2,
                  (2 * frame.Y + frame.Height - (2 * box.Y + box.Height)) / 2),
        };

        if (dx == 0 && dy == 0)
        {
            request.Progress?.Report(1);
            return;
        }

        // As in AlignEffect.OnRender: clear the frame, then copy in the frame's own pixels, translated.
        // Pixels from outside the frame are never pulled in.
        ColorBgra[] src = source.Pixels;
        ColorBgra[] dst = destination.Pixels;
        Parallel.For(frame.Y, frame.Bottom, new ParallelOptions { CancellationToken = request.CancellationToken }, y =>
        {
            int dstRow = y * width;
            Array.Clear(dst, dstRow + frame.X, frame.Width);
            int sy = y - dy;
            if (sy < frame.Y || sy >= frame.Bottom) return;
            int srcRow = sy * width;
            int start = Math.Max(frame.X, frame.X + dx);
            int end = Math.Min(frame.Right, frame.Right + dx);
            if (end > start) Array.Copy(src, srcRow + start - dx, dst, dstRow + start, end - start);
        });

        request.Progress?.Report(1);
    }

    /// <summary>Bounding box of the non-transparent pixels inside <paramref name="frame"/>.</summary>
    private static RectI? AlphaBounds(Surface surface, RectI frame)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        ColorBgra[] pixels = surface.Pixels;
        int width = surface.Width;

        for (int y = frame.Y; y < frame.Bottom; y++)
        {
            int row = y * width;
            for (int x = frame.X; x < frame.Right; x++)
            {
                if (pixels[row + x].A == 0) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }

        if (maxX < 0) return null;
        return new RectI(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }
}
