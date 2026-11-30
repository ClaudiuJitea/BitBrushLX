namespace BitBrush.Core;

/// <summary>
/// A single raster layer.
/// </summary>
public sealed class Layer : IDisposable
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
    public bool IsText { get; set; }
    public string? TextContent { get; set; }
    public bool IsDirty { get; set; } = true;

    public int Width => Surface.Width;
    public int Height => Surface.Height;

    public Layer Clone(string? newName = null)
    {
        var clone = new Layer(Surface.Clone(), newName ?? Name)
        {
            Visible = Visible,
            Opacity = Opacity,
            BlendMode = BlendMode,
            IsBackground = IsBackground,
            IsText = IsText,
            TextContent = TextContent,
        };
        return clone;
    }

    public void ReplaceSurface(Surface surface) => Surface = surface;

    public void Dispose() => Surface.Dispose();
}

/// <summary>
/// Ordered document model: bottom-to-top layers, selection, resolution and metadata.
/// </summary>
public sealed class Document : IDisposable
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
        }
    }

    public Layer ActiveLayer => _layers[Math.Clamp(_activeLayerIndex, 0, _layers.Count - 1)];

    /// <summary>Raised with the changed document rectangle after any mutation.</summary>
    public event Action<RectI>? Changed;

    public void MarkDirty(RectI? rect = null)
    {
        IsDirty = true;
        Changed?.Invoke((rect ?? RectI.Bounds(Width, Height)).Clamp(Width, Height));
    }

    public void MarkSaved() => IsDirty = false;

    /// <summary>Mark the document dirty without implying a pixel rectangle needs recomposition.</summary>
    public void Touch()
    {
        IsDirty = true;
        Changed?.Invoke(RectI.Empty);
    }

    public void AddLayer(Layer layer, int? index = null)
    {
        if (layer.Width != Width || layer.Height != Height)
        {
            throw new ArgumentException("Layer dimensions must match the document.", nameof(layer));
        }
        int at = index ?? _layers.Count;
        _layers.Insert(Math.Clamp(at, 0, _layers.Count), layer);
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
        _layers.Insert(to, layer);
        ActiveLayerIndex = to;
        MarkDirty();
    }

    public Layer DuplicateActiveLayer()
    {
        var copy = ActiveLayer.Clone($"{ActiveLayer.Name} copy");
        AddLayer(copy, _activeLayerIndex + 1);
        return copy;
    }

    public void MergeDown()
    {
        if (_activeLayerIndex <= 0) throw new InvalidOperationException("No layer below to merge into.");
        int top = _activeLayerIndex;
        var lower = _layers[top - 1];
        var upper = _layers[top];
        var flattened = new Surface(Width, Height);
        flattened.CopyFrom(lower.Surface);
        Compositor.CompositeLayer(flattened, upper);
        lower.ReplaceSurface(flattened);
        lower.IsDirty = true;
        _layers.RemoveAt(top);
        ActiveLayerIndex = top - 1;
        MarkDirty();
    }

    public Surface Flatten()
    {
        var result = new Surface(Width, Height);
        foreach (var layer in _layers) Compositor.CompositeLayer(result, layer);
        return result;
    }

    public void ReplaceLayers(IEnumerable<Layer> layers)
    {
        _layers.Clear();
        _layers.AddRange(layers);
        if (_layers.Count == 0) _layers.Add(new Layer(Width, Height, "Background", ColorBgra.White) { IsBackground = true });
        ActiveLayerIndex = Math.Clamp(_activeLayerIndex, 0, _layers.Count - 1);
        MarkDirty();
    }

    public void ResizeCanvas(int width, int height, int offsetX, int offsetY, ColorBgra fill)
    {
        foreach (var layer in _layers)
        {
            var next = new Surface(width, height, fill);
            int sx = Math.Max(0, -offsetX);
            int sy = Math.Max(0, -offsetY);
            int dx = Math.Max(0, offsetX);
            int dy = Math.Max(0, offsetY);
            int w = Math.Min(layer.Width - sx, width - dx);
            int h = Math.Min(layer.Height - sy, height - dy);
            if (w <= 0 || h <= 0) continue;
            for (int y = 0; y < h; y++)
            {
                Array.Copy(layer.Surface.Pixels, (sy + y) * layer.Width + sx, next.Pixels, (dy + y) * width + dx, w);
            }
            layer.ReplaceSurface(next);
        }
        Width = width;
        Height = height;
        Selection = SelectionMask.EmptyFor(width, height);
        MarkDirty();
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

/// <summary>
/// Bottom-to-top tile compositor. Each layer is blended with the integer composition formula.
/// </summary>
public static class Compositor
{
    public static void CompositeLayer(Surface destination, Layer layer)
    {
        if (!layer.Visible || layer.Opacity == 0) return;
        CompositeLayerRegion(destination, layer, destination.Bounds);
    }

    public static void CompositeLayerRegion(Surface destination, Layer layer, RectI region)
    {
        if (!layer.Visible || layer.Opacity == 0) return;
        region = region.Intersect(destination.Bounds).Intersect(layer.Surface.Bounds);
        if (region.IsEmpty) return;
        byte opacity = layer.Opacity;
        var mode = layer.BlendMode;
        var src = layer.Surface;
        if (mode == LayerBlendMode.Normal && opacity == 255)
        {
            for (int y = region.Y; y < region.Bottom; y++)
            {
                int row = y * destination.Width;
                for (int x = region.X; x < region.Right; x++)
                {
                    var s = src.Pixels[row + x];
                    if (s.A == 0) continue;
                    destination.Pixels[row + x] = s.A == 255 ? s : BlendOps.Blend(destination.Pixels[row + x], s, mode, 255);
                }
            }
            return;
        }
        for (int y = region.Y; y < region.Bottom; y++)
        {
            int row = y * destination.Width;
            for (int x = region.X; x < region.Right; x++)
            {
                var s = src.Pixels[row + x];
                if (s.A == 0) continue;
                destination.Pixels[row + x] = BlendOps.Blend(destination.Pixels[row + x], s, mode, opacity);
            }
        }
    }

    public static void Composite(Document document, Surface destination, RectI? region = null)
    {
        var r = (region ?? destination.Bounds).Intersect(destination.Bounds);
        if (r.IsEmpty) return;
        destination.Fill(r, ColorBgra.Transparent);
        foreach (var layer in document.Layers)
        {
            if (!layer.Visible || layer.Opacity == 0) continue;
            CompositeLayerRegion(destination, layer, r);
        }
    }

    /// <summary>Composite over an opaque checkerboard (UI preview helper).</summary>
    public static void CompositeOverCheckerboard(Document document, Surface destination, RectI? region, ColorBgra light, ColorBgra dark, int cell)
    {
        var r = (region ?? destination.Bounds).Intersect(destination.Bounds);
        for (int y = r.Y; y < r.Bottom; y++)
        {
            for (int x = r.X; x < r.Right; x++)
            {
                destination[x, y] = ((x / cell + y / cell) & 1) == 0 ? light : dark;
            }
        }
        foreach (var layer in document.Layers)
        {
            if (!layer.Visible || layer.Opacity == 0) continue;
            CompositeLayerRegion(destination, layer, r);
        }
    }
}
