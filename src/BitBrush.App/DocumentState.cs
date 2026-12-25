using BitBrush.Core;

namespace BitBrush.App;

/// <summary>
/// Full-document snapshot used for structural undo (layer add/remove/reorder, crop, rotate, flatten).
/// Pixel-only edits use the cheaper tile-diff mementos instead.
/// <para>
/// A snapshot refers to the layers' surfaces instead of copying them, so adding a layer to a large image costs
/// nothing. This works because of one rule: a structural command never writes into an existing surface, it puts a
/// new one in its place (<see cref="Layer.ReplaceSurface"/>), while a pixel edit always writes in place and is undone
/// in place by its own history step. Stepping back to a snapshot has therefore already undone every later write to
/// the surfaces it refers to.
/// </para>
/// </summary>
internal sealed class DocumentState
{
    // Instance is the live Layer object. Restoring writes back into the same objects rather than building new
    // ones: pixel-level history steps (LayerSnapshotCommand) hold a reference to their Layer, and replacing the
    // objects orphaned them, so undoing a stroke made before a flip/resize/layer change silently did nothing.
    private sealed record LayerState(Layer Instance, Surface Surface, string Name, bool Visible, byte Opacity, LayerBlendMode Blend, bool Background,
        bool LockTransparency, Layer? Mask, Surface? MaskSurface, bool EditMask, LayerText? Text, int FrameDelay, LayerFolder? Folder, bool Clipped);

    private sealed record FolderState(LayerFolder Instance, string Name, bool Visible, byte Opacity, LayerBlendMode? Blend, LayerFolder? Folder);

    private readonly int _width;
    private readonly int _height;
    private readonly SelectionMask _selection;
    private readonly List<LayerState> _layers;
    private readonly List<FolderState> _folders;
    private readonly int _activeIndex;
    private readonly LayerFolder? _activeFolder;
    private readonly IReadOnlyList<Guide> _guides;

    private DocumentState(Document document, List<LayerState> layers)
    {
        _width = document.Width;
        _height = document.Height;
        _selection = document.Selection;
        _layers = layers;
        _folders = document.Folders.Select(f => new FolderState(f, f.Name, f.Visible, f.Opacity, f.BlendMode, f.Folder)).ToList();
        _activeIndex = document.ActiveLayerIndex;
        _activeFolder = document.ActiveFolder;
        _guides = document.Guides;
    }

    public static DocumentState Capture(Document document)
    {
        var layers = new List<LayerState>();
        foreach (var layer in document.Layers)
        {
            layers.Add(new LayerState(layer, layer.Surface, layer.Name, layer.Visible, layer.Opacity, layer.BlendMode,
                layer.IsBackground, layer.LockTransparency, layer.Mask, layer.Mask?.Surface, layer.EditMask, layer.Text, layer.FrameDelay,
                layer.Folder, layer.Clipped));
        }
        return new DocumentState(document, layers);
    }

    /// <summary>Memory this snapshot keeps alive that <paramref name="other"/> does not refer to as well.</summary>
    public long BytesNotIn(DocumentState other)
        => _layers.Where(l => !other._layers.Any(o => ReferenceEquals(o.Surface, l.Surface))).Sum(l => l.Surface.PixelCount * 4L)
            + _layers.Where(l => l.MaskSurface is not null && !other._layers.Any(o => ReferenceEquals(o.MaskSurface, l.MaskSurface))).Sum(l => l.MaskSurface!.PixelCount * 4L);

    public void Restore(Document document)
    {
        foreach (var state in _folders)
        {
            var folder = state.Instance;
            (folder.Name, folder.Visible, folder.Opacity, folder.BlendMode, folder.Folder) = (state.Name, state.Visible, state.Opacity, state.Blend, state.Folder);
        }
        var layers = new List<Layer>();
        foreach (var state in _layers)
        {
            var layer = state.Instance;
            layer.ReplaceSurface(state.Surface);
            layer.Name = state.Name;
            layer.Visible = state.Visible;
            layer.Opacity = state.Opacity;
            layer.BlendMode = state.Blend;
            layer.IsBackground = state.Background;
            layer.LockTransparency = state.LockTransparency;
            layer.Mask = state.Mask;
            if (state.MaskSurface is not null) state.Mask!.ReplaceSurface(state.MaskSurface);
            layer.EditMask = state.EditMask;
            layer.Text = state.Text;
            layer.FrameDelay = state.FrameDelay;
            layer.Folder = state.Folder;
            layer.Clipped = state.Clipped;
            layer.IsDirty = true;
            layers.Add(layer);
        }
        document.SetSize(_width, _height);
        document.ReplaceLayers(layers);
        document.SetSelection(_selection);
        document.Guides = _guides;
        document.ActiveLayerIndex = Math.Clamp(_activeIndex, 0, document.LayerCount - 1);
        // Making another layer active ends painting on a mask, so this comes last.
        document.ActiveLayer.EditMask = _layers[document.ActiveLayerIndex].EditMask;
        if (_activeFolder is not null) document.ActiveFolder = _activeFolder;
        document.MarkDirty();
    }
}
