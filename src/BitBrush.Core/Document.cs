namespace BitBrush.Core;

/// <summary>What a text layer says and how it looks, so that it can be edited again. X and Y are the top left of the unrotated text.</summary>
public sealed record LayerText(
    string Content,
    string FontFamily,
    double FontSize,
    bool Bold,
    bool Italic,
    bool Underline,
    string Alignment,
    TextRenderingMode Rendering,
    ColorBgra Color,
    double X,
    double Y,
    double AngleDegrees)
{
    /// <summary>Empty space between the anchor and the letters, in pixels. It is the same for every font size.</summary>
    public const int Margin = 4;

    /// <summary>
    /// The same text in an image that is <paramref name="factor"/> times as large. The margin does not grow with the
    /// letters, so the anchor moves by a little more or less than they do.
    /// </summary>
    public LayerText Scaled(double factor)
    {
        var (sin, cos) = Math.SinCos(AngleDegrees * Math.PI / 180);
        double rest = Margin * (factor - 1);
        return this with { X = X * factor + rest * (cos - sin), Y = Y * factor + rest * (sin + cos), FontSize = Math.Round(FontSize * factor, 2) };
    }
}

/// <summary>A line to align things to; <paramref name="Position"/> is an x for a vertical guide and a y for a horizontal one.</summary>
public readonly record struct Guide(bool Vertical, double Position);

/// <summary>
/// A single raster layer.
/// </summary>
public sealed class Layer : ILayerItem, IDisposable
{
    public Layer(int width, int height, string name, ColorBgra? fill = null)
    {
        Surface = new Surface(width, height, fill ?? ColorBgra.Transparent);
        Name = name;
    }

    public Layer(Surface surface, string name)
    {
        Surface = surface;
        Name = name;
    }

    public Surface Surface { get; private set; }
    public string Name { get; set; }
    public bool Visible { get; set; } = true;
    public byte Opacity { get; set; } = 255;
    public LayerBlendMode BlendMode { get; set; } = LayerBlendMode.Normal;
    public bool IsBackground { get; set; }
    public bool IsDirty { get; set; } = true;

    /// <summary>Painting changes colors only: what is transparent stays so, and so does every soft edge.</summary>
    public bool LockTransparency { get; set; }

    public LayerFolder? Folder { get; set; }

    /// <summary>Neither the layer nor a folder around it is hidden.</summary>
    public bool IsShown => Visible && Folder?.IsShown != false;

    /// <summary>
    /// Show the layer only where the next unclipped item below it in the same folder has pixels. Without one it is shown as
    /// a whole.
    /// </summary>
    public bool Clipped { get; set; }

    /// <summary>
    /// Hides parts of the layer without erasing them: white shows, black hides, gray is in between. It is a layer itself,
    /// so that every tool, effect and history step works on it as on any other.
    /// </summary>
    public Layer? Mask { get; set; }

    /// <summary>Tools and effects work on the <see cref="Mask"/> instead of the picture.</summary>
    public bool EditMask { get; set; }

    /// <summary>Set while the pixels are exactly this text; any other edit of the pixels clears it.</summary>
    public LayerText? Text { get; set; }

    /// <summary>How long the layer is shown as a frame of an animation, in milliseconds; 0 when it is not one.</summary>
    public int FrameDelay { get; set; }

    public int Width => Surface.Width;
    public int Height => Surface.Height;

    /// <summary>What painting and effects change: the mask while it is being edited, otherwise the layer itself.</summary>
    public Layer EditTarget => EditMask && Mask is not null ? Mask : this;

    public Layer Clone(string? newName = null)
    {
        var clone = new Layer(Surface.Clone(), newName ?? Name)
        {
            Visible = Visible,
            Opacity = Opacity,
            BlendMode = BlendMode,
            IsBackground = IsBackground,
            LockTransparency = LockTransparency,
            Folder = Folder,
            Clipped = Clipped,
            Mask = Mask?.Clone(),
            EditMask = EditMask,
            Text = Text,
            FrameDelay = FrameDelay,
        };
        return clone;
    }

    public void ReplaceSurface(Surface surface) => Surface = surface;

    /// <summary>Put a changed version of the picture, and of the mask with it, in place of the current one.</summary>
    public void Transform(Func<Surface, Surface> change)
    {
        Surface = change(Surface);
        Mask?.ReplaceSurface(change(Mask.Surface));
        Text = null;
        IsDirty = true;
    }

    /// <summary>How much of the layer a mask pixel lets through.</summary>
    public static byte MaskValue(ColorBgra c)
    {
        int gray = (c.R * 77 + c.G * 150 + c.B * 29) >> 8;
        return c.A == 255 ? (byte)gray : ByteMath.FastScale((byte)gray, c.A);
    }

    /// <summary>The pixel as the mask lets it show.</summary>
    public ColorBgra PixelAt(int x, int y)
    {
        var c = Surface[x, y];
        return Mask is null || c.A == 0 ? c : c.ScaleAlpha(MaskValue(Mask.Surface[x, y]));
    }

    /// <summary>A copy of the picture with the mask, and optionally the opacity, worked into it.</summary>
    public Surface Bake(bool withOpacity)
    {
        var result = Surface.Clone();
        if (Mask is null && (!withOpacity || Opacity == 255)) return result;
        var mask = Mask?.Surface.Pixels;
        for (int i = 0; i < result.Pixels.Length; i++)
        {
            var c = result.Pixels[i];
            if (c.A == 0) continue;
            if (mask is not null) c = c.ScaleAlpha(MaskValue(mask[i]));
            result.Pixels[i] = withOpacity ? c.ScaleAlpha(Opacity) : c;
        }
        return result;
    }

    public void Dispose()
    {
        Surface.Dispose();
        Mask?.Dispose();
    }
}

/// <summary>
/// Ordered document model: bottom-to-top layers, selection, resolution and metadata.
/// </summary>
public sealed partial class Document : IDisposable
{
    private readonly List<Layer> _layers = new();
    private int _activeLayerIndex;

    public Document(int width, int height, string? name = null)
    {
        Width = width;
        Height = height;
        Name = name ?? "Untitled";
        Dpi = 96;
        Unit = MeasurementUnit.Pixel;
        Selection = SelectionMask.EmptyFor(width, height);
        var background = new Layer(width, height, "Background", ColorBgra.White) { IsBackground = true };
        _layers.Add(background);
        ActiveLayerIndex = 0;
    }

    public int Width { get; private set; }
    public int Height { get; private set; }
    public string Name { get; set; }
    public double Dpi { get; set; }
    public MeasurementUnit Unit { get; set; }
    public string? FilePath { get; set; }
    public bool IsDirty { get; private set; }
    public SelectionMask Selection { get; private set; } = SelectionMask.Empty;
    public Dictionary<string, string> Metadata { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<Layer> Layers => _layers;
    public int LayerCount => _layers.Count;

    public int ActiveLayerIndex
    {
        get => _activeLayerIndex;
        set
        {
            if (_layers.Count == 0) { _activeLayerIndex = 0; return; }
            _activeLayerIndex = Math.Clamp(value, 0, _layers.Count - 1);
            _activeFolder = null;
            // Coming back to a layer later, one expects to paint on its picture.
            for (int i = 0; i < _layers.Count; i++)
                if (i != _activeLayerIndex) _layers[i].EditMask = false;
        }
    }

    public Layer ActiveLayer => _layers[Math.Clamp(_activeLayerIndex, 0, _layers.Count - 1)];

    /// <summary>What tools and effects work on: the active layer, or its mask while that is being edited.</summary>
    public Layer EditTarget => ActiveLayer.EditTarget;

    /// <summary>Lines to align to. Replace the list to change it: history steps keep the old one.</summary>
    public IReadOnlyList<Guide> Guides { get; set; } = Array.Empty<Guide>();

    /// <summary>Raised with the changed document rectangle after any mutation.</summary>
    public event Action<RectI>? Changed;

    /// <summary>Counts edits, so a background save can tell whether the image changed while it was being written.</summary>
    public int Version { get; private set; }

    public void MarkDirty(RectI? rect = null)
    {
        IsDirty = true;
        Version++;
        Changed?.Invoke((rect ?? RectI.Bounds(Width, Height)).Clamp(Width, Height));
    }

    public void MarkSaved() => IsDirty = false;

    /// <summary>Mark the document dirty without implying a pixel rectangle needs recomposition.</summary>
    public void Touch()
    {
        IsDirty = true;
        Version++;
        Changed?.Invoke(RectI.Empty);
    }

    /// <summary>
    /// Add a layer at an index, or on top of everything. Above another layer it joins the folder of that one, and within a
    /// group of clipped layers it is clipped as well, so that the others keep their base.
    /// </summary>
    public void AddLayer(Layer layer, int? index = null)
    {
        if (layer.Width != Width || layer.Height != Height)
        {
            throw new ArgumentException("Layer dimensions must match the document.", nameof(layer));
        }
        int at = Math.Clamp(index ?? _layers.Count, 0, _layers.Count);
        layer.Folder ??= at == _activeLayerIndex + 1 && _activeFolder is not null ? _activeFolder : index is null || at == 0 ? null : _layers[at - 1].Folder;
        if (at > 0 && at < _layers.Count && _layers[at].Clipped && ReferenceEquals(_layers[at].Folder, layer.Folder)) layer.Clipped = true;
        _layers.Insert(at, layer);
        KeepFoldersTogether();
        ActiveLayerIndex = Math.Clamp(at, 0, _layers.Count - 1);
        MarkDirty();
    }

    public Layer RemoveLayer(int index)
    {
        if (_layers.Count <= 1) throw new InvalidOperationException("A document must keep at least one layer.");
        var layer = _layers[Math.Clamp(index, 0, _layers.Count - 1)];
        _layers.Remove(layer);
        ActiveLayerIndex = Math.Clamp(_activeLayerIndex, 0, _layers.Count - 1);
        MarkDirty();
        return layer;
    }

    public void MoveLayer(int from, int to)
    {
        if (from == to) return;
        from = Math.Clamp(from, 0, _layers.Count - 1);
        to = Math.Clamp(to, 0, _layers.Count - 1);
        var layer = _layers[from];
        _layers.RemoveAt(from);
        // It keeps its folder at the edge of it; elsewhere it belongs where both of its new neighbors do.
        var below = Around(to - 1);
        var above = Around(to);
        var shared = below.FirstOrDefault(above.Contains);
        if (!below.TakeWhile(f => f != shared).Concat(above.TakeWhile(f => f != shared)).Contains(layer.Folder)) layer.Folder = shared;
        _layers.Insert(to, layer);
        KeepFoldersTogether();
        ActiveLayerIndex = to;
        MarkDirty();
    }

    /// <summary>The folders around the layer at an index, from the innermost to the top level, which is null.</summary>
    private List<LayerFolder?> Around(int index)
    {
        var folders = new List<LayerFolder?>();
        for (var folder = index >= 0 && index < _layers.Count ? _layers[index].Folder : null; folder is not null; folder = folder.Folder) folders.Add(folder);
        folders.Add(null);
        return folders;
    }

    public Layer DuplicateActiveLayer()
    {
        var copy = ActiveLayer.Clone($"{ActiveLayer.Name} copy");
        AddLayer(copy, _activeLayerIndex + 1);
        return copy;
    }

    public void MergeDown()
    {
        if (MergeDownProblem() is { } problem) throw new InvalidOperationException(problem);
        int top = _activeLayerIndex;
        var lower = _layers[top - 1];
        var upper = _layers[top];
        // Bake the lower layer's own opacity and mask in, or the merged pixels of the upper layer would fade with them.
        var flattened = lower.Bake(withOpacity: true);
        lower.Opacity = 255;
        lower.Mask = null;
        lower.EditMask = false;
        lower.Text = null;
        if (upper.Clipped && !lower.Clipped) Compositor.CompositeClipped(flattened, upper);
        else Compositor.CompositeLayer(flattened, upper);
        lower.ReplaceSurface(flattened);
        lower.IsDirty = true;
        _layers.RemoveAt(top);
        ActiveLayerIndex = top - 1;
        MarkDirty();
    }

    public Surface Flatten() => Compositor.Render(LayerPlan.Of(this), Width, Height);

    public void ReplaceLayers(IEnumerable<Layer> layers)
    {
        _layers.Clear();
        _layers.AddRange(layers);
        if (_layers.Count == 0) _layers.Add(new Layer(Width, Height, "Background", ColorBgra.White) { IsBackground = true });
        KeepFoldersTogether();
        ActiveLayerIndex = Math.Clamp(_activeLayerIndex, 0, _layers.Count - 1);
        MarkDirty();
    }

    /// <summary>
    /// Change the canvas size, keeping every layer's pixels at the given offset. Only the bottom layer gets
    /// <paramref name="fill"/> in the new area: filling the layers above as well would hide everything under them.
    /// </summary>
    public void ResizeCanvas(int width, int height, int offsetX, int offsetY, ColorBgra fill)
    {
        for (int index = 0; index < _layers.Count; index++)
        {
            var layer = _layers[index];
            layer.ReplaceSurface(Moved(layer.Surface, index == 0 ? fill : ColorBgra.Transparent));
            layer.Mask?.ReplaceSurface(Moved(layer.Mask.Surface, ColorBgra.White));
            if (layer.Text is { } text) layer.Text = text with { X = text.X + offsetX, Y = text.Y + offsetY };
        }
        Guides = MoveGuides(offsetX, offsetY, width, height);

        Surface Moved(Surface source, ColorBgra empty)
        {
            var next = new Surface(width, height, empty);
            int sx = Math.Max(0, -offsetX);
            int sy = Math.Max(0, -offsetY);
            int dx = Math.Max(0, offsetX);
            int dy = Math.Max(0, offsetY);
            int w = Math.Min(source.Width - sx, width - dx);
            int h = Math.Min(source.Height - sy, height - dy);
            for (int y = 0; y < h && w > 0; y++)
            {
                Array.Copy(source.Pixels, (sy + y) * source.Width + sx, next.Pixels, (dy + y) * width + dx, w);
            }
            return next;
        }
        Width = width;
        Height = height;
        Selection = SelectionMask.EmptyFor(width, height);
        MarkDirty();
    }

    /// <summary>The guides after the picture moved within a canvas of a new size; those that end up outside are dropped.</summary>
    public IReadOnlyList<Guide> MoveGuides(double offsetX, double offsetY, int width, int height) => Guides
        .Select(g => g with { Position = g.Position + (g.Vertical ? offsetX : offsetY) })
        .Where(g => g.Position >= 0 && g.Position <= (g.Vertical ? width : height)).ToList();

    /// <summary>An independent copy of the image (layers, selection, metadata), safe to read on another thread.</summary>
    public Document Snapshot()
    {
        var copy = new Document(1, 1, Name) { Dpi = Dpi, Unit = Unit, FilePath = FilePath };
        copy.SetSize(Width, Height);
        copy.ReplaceLayers(CopyFolders(_layers, keep: null));
        copy.ActiveLayerIndex = _activeLayerIndex;
        copy.Selection = Selection;
        copy.Guides = Guides;
        foreach (var (key, value) in Metadata) copy.Metadata[key] = value;
        copy.IsDirty = IsDirty;
        return copy;
    }

    public void SetSize(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        Selection = SelectionMask.EmptyFor(Width, Height);
    }

    public void SetSelection(SelectionMask selection)
    {
        if (selection.Width != Width || selection.Height != Height)
        {
            throw new ArgumentException("Selection dimensions must match the document.", nameof(selection));
        }
        Selection = selection;
        Changed?.Invoke(RectI.Empty);
    }

    public void Dispose()
    {
        foreach (var layer in _layers) layer.Dispose();
        _layers.Clear();
    }
}
