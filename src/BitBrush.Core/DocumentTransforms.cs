namespace BitBrush.Core;

/// <summary>
/// Changes of the whole image that every part of it follows: layers, their masks and texts, guides and the selection.
/// New surfaces replace the old ones, which history steps still refer to.
/// </summary>
public static class DocumentTransforms
{
    /// <param name="shape">Keep only what this selection covers; null keeps the whole rectangle.</param>
    public static void Crop(Document document, RectI bounds, SelectionMask? shape)
    {
        bounds = bounds.Intersect(RectI.Bounds(document.Width, document.Height));
        if (bounds.IsEmpty) return;
        bool rectangular = true;
        for (int y = bounds.Y; shape is not null && rectangular && y < bounds.Bottom; y++)
            for (int x = bounds.X; rectangular && x < bounds.Right; x++) rectangular = shape[x, y] == 255;
        foreach (var layer in document.Layers)
        {
            var text = layer.Text;
            layer.Transform(s => ImageOps.Crop(s, bounds));
            if (rectangular)
            {
                layer.Text = text is null ? null : text with { X = text.X - bounds.X, Y = text.Y - bounds.Y };
                continue;
            }
            for (int y = 0; y < bounds.Height; y++)
            {
                for (int x = 0; x < bounds.Width; x++)
                {
                    byte cover = shape![bounds.X + x, bounds.Y + y];
                    if (cover == 255) continue;
                    var c = layer.Surface[x, y];
                    layer.Surface[x, y] = c.WithAlpha((byte)(c.A * cover / 255));
                }
            }
        }
        document.Guides = document.MoveGuides(-bounds.X, -bounds.Y, bounds.Width, bounds.Height);
        document.SetSize(bounds.Width, bounds.Height);
        document.SetSelection(SelectionMask.EmptyFor(bounds.Width, bounds.Height));
    }

    /// <summary>Mirror the image; both ways at once is half a turn.</summary>
    public static void Mirror(Document document, bool horizontally, bool vertically)
    {
        int w = document.Width, h = document.Height;
        foreach (var layer in document.Layers)
        {
            var text = layer.Text;
            layer.Transform(s => (horizontally, vertically) switch
            {
                (true, true) => ImageOps.Rotate180(s),
                (true, false) => ImageOps.FlipHorizontal(s),
                _ => ImageOps.FlipVertical(s),
            });
            // Mirrored letters are no text any more, turned ones are.
            if (text is not null && horizontally && vertically) layer.Text = text with { X = w - text.X, Y = h - text.Y, AngleDegrees = text.AngleDegrees + 180 };
        }
        document.Guides = document.Guides.Select(g => g.Vertical
            ? horizontally ? g with { Position = w - g.Position } : g
            : vertically ? g with { Position = h - g.Position } : g).ToList();
        // The selection turns with the picture instead of staying over a different part of it.
        if (!document.Selection.IsEmpty) document.SetSelection(document.Selection.Mirror(horizontally, vertically));
    }

    public static void Rotate90(Document document, bool clockwise)
    {
        int w = document.Width, h = document.Height;
        foreach (var layer in document.Layers)
        {
            var text = layer.Text;
            layer.Transform(s => ImageOps.Rotate90(s, clockwise));
            if (text is null) continue;
            layer.Text = clockwise
                ? text with { X = h - text.Y, Y = text.X, AngleDegrees = text.AngleDegrees + 90 }
                : text with { X = text.Y, Y = w - text.X, AngleDegrees = text.AngleDegrees - 90 };
        }
        document.Guides = document.Guides.Select(g => clockwise
            ? new Guide(!g.Vertical, g.Vertical ? g.Position : h - g.Position)
            : new Guide(!g.Vertical, g.Vertical ? w - g.Position : g.Position)).ToList();
        var selection = document.Selection;
        document.SetSize(h, w);
        if (!selection.IsEmpty) document.SetSelection(selection.Rotate90(clockwise));
    }

    /// <summary>The slow part of a resize, which can run in the background: the new pictures of all layers and masks.</summary>
    public static IReadOnlyList<(Surface Picture, Surface? Mask)> Resample(IEnumerable<(Surface Picture, Surface? Mask)> layers, Func<Surface, Surface> resample)
        => layers.Select(l => (resample(l.Picture), l.Mask is null ? null : resample(l.Mask))).ToList();

    public static void ApplyResize(Document document, int width, int height, IReadOnlyList<(Surface Picture, Surface? Mask)> pictures)
    {
        double sx = width / (double)document.Width, sy = height / (double)document.Height;
        for (int i = 0; i < pictures.Count; i++)
        {
            var layer = document.Layers[i];
            var text = layer.Text;
            layer.ReplaceSurface(pictures[i].Picture);
            if (pictures[i].Mask is { } mask) layer.Mask!.ReplaceSurface(mask);
            // Stretched letters are only pixels; evenly resized they are the same text in another size.
            layer.Text = null;
            if (text is not null && Math.Abs(sx / sy - 1) < 0.02)
            {
                var scaled = text.Scaled(sx);
                layer.Text = scaled with { Y = scaled.Y + text.Y * (sy - sx) };
            }
        }
        document.Guides = document.Guides.Select(g => g with { Position = g.Position * (g.Vertical ? sx : sy) }).ToList();
        document.SetSize(width, height);
        document.SetSelection(SelectionMask.EmptyFor(width, height));
    }
}
