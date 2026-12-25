using System.Runtime.InteropServices;
using BitBrush.Core;
using K4os.Compression.LZ4;

namespace BitBrush.History;

/// <summary>
/// Undo/redo command names shown in the History panel.
/// </summary>
public static class HistoryNames
{
    public const string NewLayer = "New Layer";
    public const string DeleteLayer = "Delete Layer";
    public const string DuplicateLayer = "Duplicate Layer";
    public const string LayerPropertyFormat = "Layer {0}";
    public const string MergeLayerDown = "Merge Layer Down";
    public const string MoveLayerDown = "Move Layer Down";
    public const string MoveLayerToBottom = "Move Layer to Bottom";
    public const string MoveLayerToTop = "Move Layer to Top";
    public const string MoveLayerUp = "Move Layer Up";
    public const string Resize = "Resize";
    public const string CanvasSize = "Canvas Size";
    public const string Crop = "Crop to Selection";
    public const string Trim = "Trim to Content";
    public const string FlipHorizontal = "Flip Horizontal";
    public const string FlipVertical = "Flip Vertical";
    public const string Rotate90Cw = "Rotate 90° Clockwise";
    public const string Rotate90Ccw = "Rotate 90° Counter-Clockwise";
    public const string Rotate180 = "Rotate 180°";
    public const string Flatten = "Flatten";
    public const string ImportLayer = "Import From File";
    public const string PasteLayer = "Paste into New Layer";
    public const string Cut = "Cut";
    public const string EraseSelection = "Erase Selection";
    public const string FillSelection = "Fill Selection";
}

public interface ISpillableHistoryCommand : IHistoryCommand
{
    bool IsSpilled { get; }
    void Spill(string directory);
}

public interface IHistoryCommand
{
    string Name { get; }
    void Undo();
    void Redo();
    long EstimatedBytes { get; }

    /// <summary>False for steps that only move the selection: they can be undone, but there is nothing in them to save.</summary>
    bool ChangesImage => true;
}

/// <summary>Simple delegate command (layer add/remove, property changes).</summary>
public sealed class DelegateHistoryCommand : IHistoryCommand
{
    private readonly Action _undo;
    private readonly Action _redo;

    public DelegateHistoryCommand(string name, Action undo, Action redo, long estimatedBytes = 64, bool changesImage = true)
    {
        ChangesImage = changesImage;
        Name = name;
        _undo = undo;
        _redo = redo;
        EstimatedBytes = estimatedBytes;
    }

    public string Name { get; }
    public long EstimatedBytes { get; }
    public bool ChangesImage { get; }
    public void Undo() => _undo();
    public void Redo() => _redo();
}

/// <summary>
/// Tile-diff pixel memento: captures the before-image of a rectangle, then the after-image at commit.
/// Storage is LZ4-compressed and spills to disk above the stack budget.
/// </summary>
public sealed class SurfaceHistoryCommand : ISpillableHistoryCommand
{
    private readonly string _spillId = Guid.NewGuid().ToString("N");
    private string? _spillDirectory;
    private readonly Layer _layer;
    private readonly RectI _rect;
    private Surface _before;
    private byte[]? _afterEncoded;

    public SurfaceHistoryCommand(string name, Layer layer, RectI rect)
    {
        Name = name;
        _layer = layer;
        _rect = rect.Intersect(layer.Surface.Bounds);
        _before = layer.Surface.Clone(_rect);
    }

    public string Name { get; }
    public long EstimatedBytes { get; private set; } = 64;
    public bool IsCommitted => _afterEncoded is not null;
    public bool IsSpilled { get; private set; }

    public void Commit()
    {
        var after = _layer.Surface.Clone(_rect);
        _afterEncoded = LZ4Pickler.Pickle(ToBytes(after));
        EstimatedBytes = _before.PixelCount * 4L / 2 + _afterEncoded.Length;
    }

    public void Undo() => Restore(LoadBefore());

    public void Redo()
    {
        Restore(LoadAfter());
    }

    public void Spill(string directory)
    {
        if (IsSpilled) return;
        _spillDirectory = directory;
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, _spillId + "-before.lz4"), LZ4Pickler.Pickle(ToBytes(_before)));
        if (_afterEncoded is not null) File.WriteAllBytes(Path.Combine(directory, _spillId + "-after.lz4"), _afterEncoded);
        IsSpilled = true;
        _before = null!;
        _afterEncoded = null;
        EstimatedBytes = 256;
    }

    private Surface LoadBefore()
    {
        if (!IsSpilled) return _before;
        var bytes = LZ4Pickler.Unpickle(File.ReadAllBytes(Path.Combine(_spillDirectory!, _spillId + "-before.lz4")));
        return Surface.FromBytes(_rect.Width, _rect.Height, bytes);
    }

    private Surface LoadAfter()
    {
        byte[] bytes;
        if (IsSpilled)
        {
            bytes = LZ4Pickler.Unpickle(File.ReadAllBytes(Path.Combine(_spillDirectory!, _spillId + "-after.lz4")));
        }
        else
        {
            if (_afterEncoded is null) return _before;
            bytes = LZ4Pickler.Unpickle(_afterEncoded);
        }
        return Surface.FromBytes(_rect.Width, _rect.Height, bytes);
    }

    private void Restore(Surface patch)
    {
        for (int y = 0; y < _rect.Height; y++)
        {
            Array.Copy(patch.Pixels, y * _rect.Width, _layer.Surface.Pixels, (_rect.Y + y) * _layer.Surface.Width + _rect.X, _rect.Width);
        }
        _layer.IsDirty = true;
    }

    private static byte[] ToBytes(Surface surface)
    {
        var copy = new byte[surface.Pixels.Length * 4];
        MemoryMarshal.AsBytes(surface.Pixels.AsSpan()).CopyTo(copy);
        return copy;
    }
}

/// <summary>
/// Bounded undo/redo stack with jump-to-step semantics for the History panel.
/// </summary>
public sealed class HistoryStack : IDisposable
{
    private readonly List<IHistoryCommand> _items = new();
    private readonly string? _spillDirectory;
    private int _index;
    private long _bytes;
    private long _budgetBytes;
    private int _savedAt;

    public HistoryStack(long memoryBudgetBytes = 256L * 1024 * 1024, string? spillDirectory = null)
    {
        _budgetBytes = Math.Max(8L * 1024 * 1024, memoryBudgetBytes);
        _spillDirectory = spillDirectory; // created with the first step that moves to disk
    }

    public event Action? Changed;

    public IReadOnlyList<IHistoryCommand> Items => _items;
    public int CurrentIndex => _index;
    public bool CanUndo => _index > 0;
    public bool CanRedo => _index < _items.Count;
    public long EstimatedBytes => _bytes;

    /// <summary>The image as it is now has just been saved.</summary>
    public void MarkSaved() => _savedAt = _index;

    /// <summary>No step of this history matches a saved file (a pasted or recovered image).</summary>
    public void ForgetSaved() => _savedAt = -1;

    /// <summary>Whether undoing and redoing has led back to the image as it was last saved.</summary>
    public bool IsAtSavedState => _savedAt >= 0 && !ChangesImageBetween(Math.Min(_savedAt, _index), Math.Max(_savedAt, _index));

    private bool ChangesImageBetween(int from, int to)
    {
        for (int i = from; i < to; i++)
            if (_items[i].ChangesImage) return true;
        return false;
    }

    public void Push(IHistoryCommand command)
    {
        if (_index < _items.Count)
        {
            // The saved state may be on the redo branch that is being dropped.
            if (_savedAt > _index) _savedAt = ChangesImageBetween(_index, _savedAt) ? -1 : _index;
            _items.RemoveRange(_index, _items.Count - _index);
        }
        _items.Add(command);
        _index++;
        _bytes += command.EstimatedBytes;
        Trim();
        SpillOverBudget();
        Changed?.Invoke();
    }

    public void Push(string name, Action undo, Action redo, long bytes = 64) => Push(new DelegateHistoryCommand(name, undo, redo, bytes));

    public bool Undo()
    {
        if (!CanUndo) return false;
        _index--;
        _items[_index].Undo();
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo) return false;
        _items[_index].Redo();
        _index++;
        Changed?.Invoke();
        return true;
    }

    public bool JumpTo(int itemCount)
    {
        itemCount = Math.Clamp(itemCount, 0, _items.Count);
        if (itemCount == _index) return false;
        while (_index > itemCount) { _index--; _items[_index].Undo(); }
        while (_index < itemCount) { _items[_index].Redo(); _index++; }
        Changed?.Invoke();
        return true;
    }

    public void Clear()
    {
        if (_spillDirectory is not null && Directory.Exists(_spillDirectory))
        {
            try { Directory.Delete(_spillDirectory, recursive: true); } catch (IOException) { }
        }
        _savedAt = _savedAt == _index ? 0 : -1;
        _items.Clear();
        _index = 0;
        _bytes = 0;
        Changed?.Invoke();
    }

    private void SpillOverBudget()
    {
        if (_spillDirectory is null) return;
        foreach (var item in _items)
        {
            if (_bytes <= _budgetBytes) break;
            if (item is not ISpillableHistoryCommand { IsSpilled: false } spillable) continue;
            spillable.Spill(_spillDirectory);
        }
        _bytes = _items.Sum(i => i.EstimatedBytes);
    }

    private void Trim()
    {
        int maxItems = 200;
        while (_items.Count > maxItems && _index > 1)
        {
            _bytes -= _items[0].EstimatedBytes;
            _items.RemoveAt(0);
            _index--;
            if (_savedAt >= 0) _savedAt--;
        }
    }

    public void Dispose()
    {
        if (_spillDirectory is not null && Directory.Exists(_spillDirectory))
        {
            try { Directory.Delete(_spillDirectory, recursive: true); } catch (IOException) { }
        }
    }
}

/// <summary>
/// Before/after pixels of one layer edit. The tool hands over a copy of the layer from before the edit; at commit
/// only the rectangle that really changed is kept, compressed, so a brush dab on a large photo costs kilobytes
/// instead of a full copy of the layer.
/// </summary>
public sealed class LayerSnapshotCommand : ISpillableHistoryCommand
{
    private readonly string _spillId = Guid.NewGuid().ToString("N");
    private readonly Layer _layer;
    private readonly RectI? _hint;
    private Surface? _source;
    private RectI _rect;
    private byte[] _before = Array.Empty<byte>();
    private byte[] _after = Array.Empty<byte>();
    private LayerText? _text; // the layer was this text before the edit, and is only pixels after it
    private string? _spillDirectory;

    /// <param name="before">The layer before the edit; the command takes ownership.</param>
    /// <param name="changedRect">Where the edit happened, if known: nothing outside it is compared or kept.</param>
    public LayerSnapshotCommand(string name, Layer layer, Surface before, RectI? changedRect = null)
    {
        Name = name;
        _layer = layer;
        _source = before;
        _hint = changedRect;
    }

    public string Name { get; }
    public RectI? ChangedRect => IsCommitted ? _rect : _hint;
    public long EstimatedBytes => (_source?.PixelCount ?? 0) * 4L + _before.Length + _after.Length + 64;
    public bool IsCommitted { get; private set; }
    public bool IsSpilled { get; private set; }

    public void Commit()
    {
        if (_source is null) return;
        _rect = Difference(_source, _layer.Surface, (_hint ?? _source.Bounds).Intersect(_source.Bounds));
        if (!_rect.IsEmpty)
        {
            byte[] before = Array.Empty<byte>(), after = Array.Empty<byte>();
            var source = _source;
            Parallel.Invoke(() => before = Pack(source, _rect), () => after = Pack(_layer.Surface, _rect));
            (_before, _after) = (before, after);
            (_text, _layer.Text) = (_layer.Text, null);
        }
        _source.Dispose();
        _source = null;
        IsCommitted = true;
    }

    public void Undo()
    {
        if (_source is not null)
        {
            _layer.Surface.CopyPixelsFrom(_source);
            _layer.IsDirty = true;
            return;
        }
        Restore(_before, "before");
        if (!_rect.IsEmpty) _layer.Text = _text;
    }

    public void Redo()
    {
        if (!IsCommitted) return;
        Restore(_after, "after");
        if (!_rect.IsEmpty) _layer.Text = null;
    }

    public void Spill(string directory)
    {
        if (IsSpilled || !IsCommitted || _rect.IsEmpty) return;
        _spillDirectory = directory;
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(SpillPath("before"), _before);
        File.WriteAllBytes(SpillPath("after"), _after);
        IsSpilled = true;
        _before = _after = Array.Empty<byte>();
    }

    private string SpillPath(string part) => Path.Combine(_spillDirectory!, $"{_spillId}-{part}.lz4");

    /// <summary>The smallest rectangle inside <paramref name="area"/> that holds every differing pixel.</summary>
    private static RectI Difference(Surface a, Surface b, RectI area)
    {
        int w = a.Width, top = -1, bottom = -1, left = int.MaxValue, right = -1;
        for (int y = area.Y; y < area.Bottom; y++)
        {
            var ra = MemoryMarshal.Cast<ColorBgra, uint>(a.Pixels.AsSpan(y * w + area.X, area.Width));
            var rb = MemoryMarshal.Cast<ColorBgra, uint>(b.Pixels.AsSpan(y * w + area.X, area.Width));
            int first = ra.CommonPrefixLength(rb);
            if (first == ra.Length) continue;
            int last = ra.Length - 1;
            while (last > first && last >= right && ra[last] == rb[last]) last--;
            if (top < 0) top = y;
            bottom = y;
            left = Math.Min(left, first);
            right = Math.Max(right, last);
        }
        return top < 0 ? RectI.Empty : RectI.FromLtrb(area.X + left, top, area.X + right + 1, bottom + 1);
    }

    private static byte[] Pack(Surface surface, RectI rect)
    {
        using var part = surface.Clone(rect);
        return LZ4Pickler.Pickle(part.AsBytes());
    }

    private void Restore(byte[] packed, string part)
    {
        if (_rect.IsEmpty) return;
        if (IsSpilled) packed = File.ReadAllBytes(SpillPath(part));
        using var patch = Surface.FromBytes(_rect.Width, _rect.Height, LZ4Pickler.Unpickle(packed));
        patch.BlitTo(_layer.Surface, _rect.X, _rect.Y);
        _layer.IsDirty = true;
    }
}
