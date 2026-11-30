using BitBrush.Core;

namespace BitBrush.App;

/// <summary>
/// Full-document snapshot used for structural undo (layer add/remove/reorder, crop, rotate, flatten).
/// Pixel-only edits use the cheaper tile-diff mementos instead.
/// </summary>
internal sealed class DocumentState
{
    // Instance is the live Layer object. Restoring writes back into the same objects rather than building new
    // ones: pixel-level history steps (LayerSnapshotCommand) hold a reference to their Layer, and replacing the
    // objects orphaned them, so undoing a stroke made before a flip/resize/layer change silently did nothing.
    private sealed record LayerState(Layer Instance, Surface Surface, string Name, bool Visible, byte Opacity, LayerBlendMode Blend, bool Background, bool IsText, string? Text);

    private readonly int _width;
    private readonly int _height;
    private readonly SelectionMask _selection;
    private readonly List<LayerState> _layers;
    private readonly int _activeIndex;

    private DocumentState(int width, int height, SelectionMask selection, List<LayerState> layers, int activeIndex)
    {
        _width = width;
        _height = height;
        _selection = selection;
        _layers = layers;
        _activeIndex = activeIndex;
    }

    public static DocumentState Capture(Document document)
    {
        var layers = new List<LayerState>();
        foreach (var layer in document.Layers)
        {
            layers.Add(new LayerState(layer, layer.Surface.Clone(), layer.Name, layer.Visible, layer.Opacity, layer.BlendMode,
                layer.IsBackground, layer.IsText, layer.TextContent));
        }
        return new DocumentState(document.Width, document.Height, document.Selection.Clone(), layers, document.ActiveLayerIndex);
    }

    public void Restore(Document document)
    {
        var layers = new List<Layer>();
        foreach (var state in _layers)
        {
            var layer = state.Instance;
            layer.ReplaceSurface(state.Surface.Clone());
            layer.Name = state.Name;
            layer.Visible = state.Visible;
            layer.Opacity = state.Opacity;
            layer.BlendMode = state.Blend;
            layer.IsBackground = state.Background;
            layer.IsText = state.IsText;
            layer.TextContent = state.Text;
            layer.IsDirty = true;
            layers.Add(layer);
        }
        document.SetSize(_width, _height);
        document.ReplaceLayers(layers);
        document.SetSelection(_selection.Clone());
        document.ActiveLayerIndex = Math.Clamp(_activeIndex, 0, document.LayerCount - 1);
        document.MarkDirty();
    }
}
