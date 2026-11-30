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
    public const string MoveOrigin = "Move Origin";
    public const string EditGradient = "Edit Gradient";
    public const string ChangeRepeatType = "Change Repeat Type";
    public const string ChangeGradientType = "Change Gradient Type";
    public const string ToggleAlphaMode = "Toggle Alpha Mode";
    public const string MoveGradient = "Move Gradient";
    public const string ReverseColors = "Reverse Colors";
    public const string FinishGradient = "Finish Gradient";
    public const string Gradient = "Gradient";
    public const string LayerPropertyFormat = "Layer {0}";
    public const string EditSelection = "Edit Selection";
    public const string FinishMagicWand = "Finish Magic Wand";
    public const string MagicWand = "Magic Wand";
    public const string MergeLayerDown = "Merge Layer Down";
    public const string MoveLayerDown = "Move Layer Down";
    public const string MoveLayerToBottom = "Move Layer to Bottom";
    public const string MoveLayerToTop = "Move Layer to Top";
    public const string MoveLayerUp = "Move Layer Up";
    public const string EditPaintBucket = "Edit Paint Bucket";
    public const string FinishPaintBucket = "Finish Paint Bucket";
    public const string PaintBucket = "Paint Bucket";
    public const string ChangeCurveType = "Change Curve Type";
    public const string MoveRotationAnchor = "Move Rotation Anchor";
    public const string ChangeDrawMode = "Change Draw Mode";
    public const string ToggleAntialiasing = "Toggle Antialiasing";
    public const string ChangeBlendMode = "Change Blend Mode";
    public const string ChangeBrushSize = "Change Brush Size";
    public const string ChangeFill = "Change Fill";
    public const string ChangeFloodMode = "Change Flood Mode";
    public const string ChangeGammaMode = "Change Gamma Mode";
    public const string ChangeSampling = "Change Sampling";
    public const string ChangeDashStyle = "Change Dash Style";
    public const string ChangeEndCap = "Change End Cap";
    public const string ChangeStartCap = "Change Start Cap";
    public const string ChangeColor = "Change Color";
    public const string ChangeCornerSize = "Change Corner Size";
    public const string ChangeSelectionMode = "Change Selection Mode";
    public const string ChangeSelectionQuality = "Change Selection Quality";
    public const string ChangeTolerance = "Change Tolerance";
    public const string ChangeToleranceAlphaMode = "Change Tolerance alpha mode";
    public const string Resize = "Resize";
    public const string CanvasSize = "Canvas Size";
    public const string Crop = "Crop to Selection";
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
    public const string DrawShape = "Shape";
    public const string Text = "Text";
    public const string MovePixels = "Move Pixels";
    public const string MoveSelection = "Move Selection";
    public const string AdjustLayer = "Adjust Layer";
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
}

/// <summary>Simple delegate command (layer add/remove, property changes).</summary>
public sealed class DelegateHistoryCommand : IHistoryCommand
{
    private readonly Action _undo;
    private readonly Action _redo;

    public DelegateHistoryCommand(string name, Action undo, Action redo, long estimatedBytes = 64)
    {
        Name = name;
        _undo = undo;
        _redo = redo;
        EstimatedBytes = estimatedBytes;
    }

    public string Name { get; }
    public long EstimatedBytes { get; }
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

    public HistoryStack(long memoryBudgetBytes = 256L * 1024 * 1024, string? spillDirectory = null)
    {
        _budgetBytes = Math.Max(8L * 1024 * 1024, memoryBudgetBytes);
        _spillDirectory = spillDirectory;
        if (_spillDirectory is not null) Directory.CreateDirectory(_spillDirectory);
    }

    public event Action? Changed;

    public IReadOnlyList<IHistoryCommand> Items => _items;
    public int CurrentIndex => _index;
    public bool CanUndo => _index > 0;
    public bool CanRedo => _index < _items.Count;
    public string? UndoName => CanUndo ? _items[_index - 1].Name : null;
    public string? RedoName => CanRedo ? _items[_index].Name : null;
    public long EstimatedBytes => _bytes;

    public void Push(IHistoryCommand command)
    {
        if (_index < _items.Count)
        {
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
/// Full-layer before/after snapshot for stroke tools. The before image is captured when the tool begins;
/// the after image is compressed at commit.
/// </summary>
public sealed class LayerSnapshotCommand : ISpillableHistoryCommand
{
    private readonly string _spillId = Guid.NewGuid().ToString("N");
    private readonly Layer _layer;
    private Surface? _before;
    private byte[] _after = Array.Empty<byte>();
    private string? _spillDirectory;

    public LayerSnapshotCommand(string name, Layer layer, Surface before, RectI? changedRect = null)
    {
        Name = name;
        _layer = layer;
        _before = before;
        ChangedRect = changedRect;
    }

    public string Name { get; }
    public RectI? ChangedRect { get; }
    public long EstimatedBytes => (_before?.PixelCount ?? 0) * 4L + _after.Length;
    public bool IsCommitted => _after.Length != 0;
    public bool IsSpilled { get; private set; }

    public void Commit()
    {
        var copy = new byte[_layer.Surface.Pixels.Length * 4];
        MemoryMarshal.AsBytes(_layer.Surface.Pixels.AsSpan()).CopyTo(copy);
        _after = LZ4Pickler.Pickle(copy);
    }

    public void Undo() => Restore(LoadBefore());

    public void Redo()
    {
        if (!IsSpilled && _after.Length == 0) return;
        Restore(LoadAfter());
    }

    public void Spill(string directory)
    {
        if (IsSpilled || _before is null) return;
        _spillDirectory = directory;
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, _spillId + "-before.lz4"), LZ4Pickler.Pickle(ToBytes(_before)));
        if (_after.Length > 0) File.WriteAllBytes(Path.Combine(directory, _spillId + "-after.lz4"), _after);
        IsSpilled = true;
        _before = null;
        _after = Array.Empty<byte>();
    }

    private Surface LoadBefore()
    {
        if (!IsSpilled) return _before!;
        var bytes = LZ4Pickler.Unpickle(File.ReadAllBytes(Path.Combine(_spillDirectory!, _spillId + "-before.lz4")));
        return Surface.FromBytes(_layer.Surface.Width, _layer.Surface.Height, bytes);
    }

    private Surface LoadAfter()
    {
        byte[] bytes;
        if (IsSpilled) bytes = LZ4Pickler.Unpickle(File.ReadAllBytes(Path.Combine(_spillDirectory!, _spillId + "-after.lz4")));
        else bytes = LZ4Pickler.Unpickle(_after);
        return Surface.FromBytes(_layer.Surface.Width, _layer.Surface.Height, bytes);
    }

    private static byte[] ToBytes(Surface surface)
    {
        var copy = new byte[surface.Pixels.Length * 4];
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(surface.Pixels.AsSpan()).CopyTo(copy);
        return copy;
    }

    private void Restore(Surface source)
    {
        _layer.Surface.CopyPixelsFrom(source);
        _layer.IsDirty = true;
    }
}
