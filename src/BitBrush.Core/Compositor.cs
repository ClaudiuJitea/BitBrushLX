using System.Buffers;

namespace BitBrush.Core;

/// <summary>
/// What there is to draw of an image, from bottom to top: layers, folders with their content, and the layers clipped to
/// either. Hidden things are left out. It is made once for a picture, and can then be used by several threads.
/// </summary>
public sealed class LayerPlan
{
    internal sealed class Node
    {
        public Layer? Layer { get; init; }
        /// <summary>The content of a folder, when this is no layer.</summary>
        public List<Node> Content { get; init; } = new();
        /// <summary>Null passes the content of a folder through.</summary>
        public LayerBlendMode? Mode { get; init; }
        public byte Opacity { get; init; }
        public List<Layer> Clipped { get; } = new();
    }

    private LayerPlan(List<Node> nodes) => Nodes = nodes;

    internal List<Node> Nodes { get; }

    /// <summary>How many things lie on top of each other at the top level, which are the frames of an animation.</summary>
    public int Count => Nodes.Count;

    public static LayerPlan Of(Document document) => new(Build(document, null));

    /// <summary>What is in a folder, whether the folder itself is shown or not.</summary>
    public static LayerPlan In(Document document, LayerFolder folder) => new(Build(document, folder));

    private static List<Node> Build(Document document, LayerFolder? folder)
    {
        var nodes = new List<Node>();
        bool hasBase = false;
        Node? below = null; // what clipped layers belong to; null when that is hidden
        foreach (var item in document.ItemsIn(folder))
        {
            if (item is Layer { Clipped: true } clipped && hasBase)
            {
                if (clipped.Visible) below?.Clipped.Add(clipped);
                continue;
            }
            hasBase = true;
            below = !item.Visible ? null
                : item is Layer layer ? new Node { Layer = layer, Mode = layer.BlendMode, Opacity = layer.Opacity }
                : new Node { Content = Build(document, (LayerFolder)item), Mode = ((LayerFolder)item).BlendMode, Opacity = item.Opacity };
            if (below is not null) nodes.Add(below);
        }
        return nodes;
    }

    /// <summary>The time of one of the things at the top level as a frame of an animation, or 0.</summary>
    public int FrameDelay(int index)
    {
        return Delay(Nodes[index]);
        static int Delay(Node node) => node.Layer?.FrameDelay ?? node.Content.Select(Delay).DefaultIfEmpty().Max();
    }

    /// <summary>One of the things at the top level as a picture of its own.</summary>
    public Surface RenderFrame(int index, int width, int height)
        => Nodes[index] is { Layer: { } layer, Clipped.Count: 0 } ? layer.Bake(withOpacity: true) : Compositor.Render(new LayerPlan(new List<Node> { Nodes[index] }), width, height);
}

/// <summary>
/// Bottom-to-top compositor, working row by row so that folders and clipped layers need only a row of extra memory. Each layer
/// is blended with the integer composition formula of <see cref="BlendOps"/>.
/// </summary>
public static class Compositor
{
    /// <summary>A layer by itself onto a picture, whatever folder it is in.</summary>
    public static void CompositeLayer(Surface destination, Layer layer) => CompositeLayerRegion(destination, layer, destination.Bounds);

    public static void CompositeLayerRegion(Surface destination, Layer layer, RectI region)
    {
        if (!layer.Visible || layer.Opacity == 0) return;
        region = region.Intersect(destination.Bounds).Intersect(layer.Surface.Bounds);
        for (int y = region.Y; y < region.Bottom; y++)
            Blend(Row(destination, region, y), layer, y * layer.Width + region.X, layer.BlendMode, layer.Opacity);
    }

    /// <summary>A layer onto a picture, only where that has pixels, and without adding any.</summary>
    internal static void CompositeClipped(Surface destination, Layer layer)
    {
        if (!layer.Visible) return;
        for (int y = 0; y < destination.Height; y++) BlendClipped(Row(destination, destination.Bounds, y), layer, y * destination.Width);
    }

    /// <summary>Draw everything in a region over what is there already.</summary>
    public static void Draw(LayerPlan plan, Surface destination, RectI region)
    {
        region = region.Intersect(destination.Bounds);
        for (int y = region.Y; y < region.Bottom; y++) Draw(plan.Nodes, Row(destination, region, y), y * destination.Width + region.X);
    }

    /// <summary>The picture that a plan describes, on several threads if it is large.</summary>
    public static Surface Render(LayerPlan plan, int width, int height)
    {
        var result = new Surface(width, height);
        const int band = 32;
        if (result.PixelCount < 256 * 256) Draw(plan, result, result.Bounds);
        else Parallel.For(0, (height + band - 1) / band, i => Draw(plan, result, new RectI(0, i * band, width, Math.Min(band, height - i * band))));
        return result;
    }

    public static void Composite(Document document, Surface destination, RectI? region = null)
    {
        var r = (region ?? destination.Bounds).Intersect(destination.Bounds);
        if (r.IsEmpty) return;
        destination.Fill(r, ColorBgra.Transparent);
        Draw(LayerPlan.Of(document), destination, r);
    }

    /// <summary>What is seen at one pixel of an image with this width.</summary>
    public static ColorBgra PixelAt(LayerPlan plan, int x, int y, int width)
    {
        Span<ColorBgra> pixel = stackalloc ColorBgra[1];
        pixel[0] = ColorBgra.Transparent;
        Draw(plan.Nodes, pixel, y * width + x);
        return pixel[0];
    }

    private static Span<ColorBgra> Row(Surface surface, RectI region, int y) => surface.Pixels.AsSpan(y * surface.Width + region.X, region.Width);

    /// <param name="at">The index of the first pixel of the row in the layers.</param>
    private static void Draw(List<LayerPlan.Node> nodes, Span<ColorBgra> row, int at)
    {
        foreach (var node in nodes)
        {
            if (node.Opacity == 0) continue;
            if (node.Clipped.Count == 0)
            {
                if (node.Layer is { } layer) { Blend(row, layer, at, node.Mode!.Value, node.Opacity); continue; }
                if (node.Mode is null && node.Opacity == 255) { Draw(node.Content, row, at); continue; }
            }
            var pool = ArrayPool<ColorBgra>.Shared;
            var rented = pool.Rent(row.Length);
            var other = rented.AsSpan(0, row.Length);
            try
            {
                if (node.Mode is null && node.Clipped.Count == 0)
                {
                    // Passed through and faded: between what was there and what the layers make of it.
                    row.CopyTo(other);
                    Draw(node.Content, row, at);
                    for (int i = 0; i < row.Length; i++)
                        if (row[i] != other[i]) row[i] = Between(other[i], row[i], node.Opacity);
                    continue;
                }
                other.Fill(ColorBgra.Transparent);
                if (node.Layer is { } bottom) Blend(other, bottom, at, LayerBlendMode.Normal, 255);
                else Draw(node.Content, other, at);
                foreach (var clipped in node.Clipped) BlendClipped(other, clipped, at);
                Blend(row, other, node.Mode ?? LayerBlendMode.Normal, node.Opacity);
            }
            finally
            {
                pool.Return(rented);
            }
        }
    }

    private static void Blend(Span<ColorBgra> row, Layer layer, int at, LayerBlendMode mode, byte opacity)
    {
        var source = layer.Surface.Pixels.AsSpan(at, row.Length);
        if (layer.Mask is not { } mask) { Blend(row, source, mode, opacity); return; }
        var shows = mask.Surface.Pixels.AsSpan(at, row.Length);
        for (int i = 0; i < row.Length; i++)
        {
            var s = source[i];
            if (s.A == 0) continue;
            byte part = Layer.MaskValue(shows[i]);
            if (part != 0) row[i] = BlendOps.Blend(row[i], s.ScaleAlpha(part), mode, opacity);
        }
    }

    private static void Blend(Span<ColorBgra> row, ReadOnlySpan<ColorBgra> source, LayerBlendMode mode, byte opacity)
    {
        source = source[..row.Length];
        if (mode == LayerBlendMode.Normal && opacity == 255)
        {
            for (int i = 0; i < row.Length; i++)
            {
                var s = source[i];
                if (s.A != 0) row[i] = s.A == 255 ? s : BlendOps.Blend(row[i], s, mode, 255);
            }
            return;
        }
        for (int i = 0; i < row.Length; i++)
        {
            var s = source[i];
            if (s.A != 0) row[i] = BlendOps.Blend(row[i], s, mode, opacity);
        }
    }

    private static void BlendClipped(Span<ColorBgra> row, Layer layer, int at)
    {
        if (layer.Opacity == 0) return;
        var source = layer.Surface.Pixels.AsSpan(at, row.Length);
        var mask = layer.Mask is null ? default : layer.Mask.Surface.Pixels.AsSpan(at, row.Length);
        for (int i = 0; i < row.Length; i++)
        {
            var (below, s) = (row[i], source[i]);
            if (below.A == 0 || s.A == 0) continue;
            if (!mask.IsEmpty) s = s.ScaleAlpha(Layer.MaskValue(mask[i]));
            row[i] = BlendOps.Blend(below.WithAlpha(255), s, layer.BlendMode, layer.Opacity).WithAlpha(below.A);
        }
    }

    /// <summary>A mix of two pixels in which transparent ones have no say in the color.</summary>
    private static ColorBgra Between(ColorBgra from, ColorBgra to, byte part)
    {
        int a = from.A * (255 - part), b = to.A * part, sum = a + b;
        if (sum < 128) return ColorBgra.Transparent;
        byte Mix(byte x, byte y) => (byte)((x * a + y * b + sum / 2) / sum);
        return new ColorBgra(Mix(from.B, to.B), Mix(from.G, to.G), Mix(from.R, to.R), (byte)((sum + 127) / 255));
    }
}
