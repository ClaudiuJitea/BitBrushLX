using BitBrush.Core;
using BitBrush.History;

namespace BitBrush.Tools;

/// <summary>
/// Moves everything in a layer folder together. The original pictures are kept until the move is finished, so that what
/// has been dragged over the edge of the image can still be dragged back.
/// </summary>
internal sealed class FolderMove
{
    private sealed class Part(Layer layer)
    {
        public readonly Layer Layer = layer;
        public readonly Surface Picture = layer.Surface;
        public readonly Surface? Mask = layer.Mask?.Surface;
        public readonly LayerText? Text = layer.Text;
        public readonly RectI Bounds = PaintedBounds(layer.Surface);
        public RectI Drawn;
    }

    private readonly List<Part> _parts;
    private bool _copied;

    public FolderMove(Document document, LayerFolder folder)
    {
        _parts = document.LayersOf(folder).Select(l => new Part(l)).ToList();
        foreach (var part in _parts)
        {
            part.Drawn = part.Bounds;
            Bounds = Bounds.IsEmpty ? part.Bounds : part.Bounds.IsEmpty ? Bounds : Bounds.Union(part.Bounds);
        }
    }

    /// <summary>What the layers cover without the move.</summary>
    public RectI Bounds { get; }
    public int Dx { get; private set; }
    public int Dy { get; private set; }
    public bool Changed => Dx != 0 || Dy != 0;

    /// <summary>Show everything moved by this much from where it was; returns the area to redraw.</summary>
    public RectI MoveTo(int dx, int dy)
    {
        if (!_copied)
        {
            // New surfaces: earlier history steps refer to the ones before (see DocumentState).
            foreach (var part in _parts)
            {
                part.Layer.ReplaceSurface(part.Picture.Clone());
                if (part.Mask is not null) part.Layer.Mask!.ReplaceSurface(part.Mask.Clone());
            }
            _copied = true;
        }
        (Dx, Dy) = (dx, dy);
        var damage = RectI.Empty;
        foreach (var part in _parts)
        {
            var surface = part.Layer.Surface;
            surface.Fill(part.Drawn, ColorBgra.Transparent);
            var before = part.Drawn;
            part.Drawn = CopyShifted(part.Picture, surface, part.Bounds, dx, dy);
            if (part.Mask is not null)
            {
                var mask = part.Layer.Mask!.Surface;
                mask.Fill(mask.Bounds, ColorBgra.White);
                CopyShifted(part.Mask, mask, mask.Bounds, dx, dy);
            }
            foreach (var area in new[] { before, part.Drawn })
                if (!area.IsEmpty) damage = damage.IsEmpty ? area : damage.Union(area);
        }
        return damage;
    }

    public void Finish(ToolContext context, string name)
    {
        if (!Changed) { Restore(); return; }
        var after = _parts.Select(p => (p.Layer.Surface, Mask: p.Layer.Mask?.Surface, Text: p.Text is null ? null : p.Text with { X = p.Text.X + Dx, Y = p.Text.Y + Dy })).ToList();
        void Redo()
        {
            for (int i = 0; i < _parts.Count; i++) Put(_parts[i].Layer, after[i].Surface, after[i].Mask, after[i].Text);
        }
        Redo();
        context.History.Push(new DelegateHistoryCommand(name, Restore, Redo, _parts.Sum(p => p.Picture.PixelCount * (p.Mask is null ? 4L : 8L))));
    }

    /// <summary>Put everything back where it was.</summary>
    public void Restore()
    {
        foreach (var part in _parts) Put(part.Layer, part.Picture, part.Mask, part.Text);
    }

    private static void Put(Layer layer, Surface picture, Surface? mask, LayerText? text)
    {
        layer.ReplaceSurface(picture);
        if (mask is not null) layer.Mask?.ReplaceSurface(mask);
        layer.Text = text;
        layer.IsDirty = true;
    }

    private static RectI CopyShifted(Surface from, Surface to, RectI area, int dx, int dy)
    {
        var target = new RectI(area.X + dx, area.Y + dy, area.Width, area.Height).Intersect(to.Bounds);
        for (int y = target.Y; y < target.Bottom && target.Width > 0; y++)
            Array.Copy(from.Pixels, (y - dy) * from.Width + target.X - dx, to.Pixels, y * to.Width + target.X, target.Width);
        return target.IsEmpty ? RectI.Empty : target;
    }

    private static RectI PaintedBounds(Surface surface)
    {
        int left = surface.Width, top = -1, right = 0, bottom = 0;
        for (int y = 0; y < surface.Height; y++)
        {
            var row = surface.Pixels.AsSpan(y * surface.Width, surface.Width);
            int first = 0, last = row.Length;
            while (first < last && row[first].A == 0) first++;
            if (first == last) continue;
            while (row[last - 1].A == 0) last--;
            if (top < 0) top = y;
            (left, right, bottom) = (Math.Min(left, first), Math.Max(right, last), y + 1);
        }
        return top < 0 ? RectI.Empty : RectI.FromLtrb(left, top, right, bottom);
    }
}
