using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;
using BitBrush.App.Services;
using BitBrush.Core;
using BitBrush.History;
using BitBrush.Tools;

namespace BitBrush.App;

public sealed class DocumentTabVm : INotifyPropertyChanged
{
    public DocumentTabVm(DocumentVm document) => Document = document;

    public DocumentVm Document { get; }

    public string Title => Document.Document.Name + (Document.Document.IsDirty ? " •" : "");

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));

    public event PropertyChangedEventHandler? PropertyChanged;
}

internal enum LayerDropPlace { Above, Into, Below }

/// <summary>A place to drop layers: a gap of the layer list counted from the bottom, the folder it is in, and how to show it.</summary>
internal readonly record struct LayerDrop(int Slot, LayerFolder? Folder, int Row, LayerDropPlace Place, int Depth);

/// <summary>A row of the Layers panel: a layer, or a folder with the rows of its content below it.</summary>
public sealed class LayerItemVm : INotifyPropertyChanged
{
    private readonly Action<ILayerItem, bool> _setVisible;
    private readonly int _count;
    private Bitmap? _thumbnail;

    public LayerItemVm(ILayerItem item, int depth, int count, Action<ILayerItem, bool> setVisible)
    {
        Item = item;
        Depth = depth;
        _count = count;
        _setVisible = setVisible;
    }

    public ILayerItem Item { get; }
    public Layer? Layer => Item as Layer;
    public LayerFolder? Folder => Item as LayerFolder;
    public bool IsLayer => Layer is not null;
    public bool IsFolder => Folder is not null;

    /// <summary>How many folders the row is in.</summary>
    public int Depth { get; }

    /// <summary>Deeper rows are no longer indented, or nothing would be left of their names.</summary>
    public double Indent => Math.Min(Depth, 5) * IndentStep;
    public const double IndentStep = 14;
    public double RowHeight => IsFolder ? 32 : 42;

    public string Name => Item.Name;

    /// <summary>Only what differs from a plain layer: blend mode and/or opacity, else "Normal".</summary>
    public string Detail
    {
        get
        {
            var parts = new List<string>(3);
            if (Folder is { } folder)
            {
                parts.Add(_count == 1 ? "1 layer" : $"{_count} layers");
                if (folder.BlendMode is { } mode) parts.Add(mode.DisplayName());
            }
            else if (Layer!.BlendMode != LayerBlendMode.Normal) parts.Add(Layer.BlendMode.DisplayName());
            if (Item.Opacity != 255) parts.Add($"{(int)Math.Round(Item.Opacity * 100 / 255.0)}%");
            if (!Item.Visible) parts.Add("Hidden");
            if (Layer is { FrameDelay: > 0 } frame) parts.Add($"{frame.FrameDelay} ms");
            return parts.Count == 0 ? "Normal · 100%" : string.Join(" · ", parts);
        }
    }

    public bool IsVisible
    {
        get => Item.Visible;
        set
        {
            if (Item.Visible == value) return;
            _setVisible(Item, value);
        }
    }

    /// <summary>What is in a hidden folder is not shown, whatever its own eye says.</summary>
    public double RowOpacity => Item.Folder?.IsShown == false ? 0.45 : 1;

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        set { _thumbnail = value; OnPropertyChanged(); }
    }

    private Bitmap? _maskThumbnail;

    public Bitmap? MaskThumbnail
    {
        get => _maskThumbnail;
        set { _maskThumbnail = value; OnPropertyChanged(); }
    }

    public bool HasMask => Layer?.Mask is not null;
    /// <summary>With a mask there are two pictures to paint on; the frame shows which one it is.</summary>
    public bool IsEditingMask => HasMask && Layer!.EditMask;
    public bool IsEditingPicture => HasMask && !Layer!.EditMask;
    public bool IsLocked => Layer?.LockTransparency == true;
    public bool IsText => Layer?.Text is not null;
    public bool IsClipped => Layer?.Clipped == true;
    public bool IsExpanded => Folder?.Expanded == true;

    public void RenderThumbnail(int size)
    {
        if (Layer is null) return;
        Thumbnail = BitmapHelper.ToThumbnail(Layer.Surface, size);
        MaskThumbnail = Layer.Mask is null ? null : BitmapHelper.ToThumbnail(Layer.Mask.Surface, size, mask: true);
    }

    /// <summary>Take over the pictures of an earlier row of the same layer.</summary>
    public void TakeThumbnails(LayerItemVm from) => (Thumbnail, MaskThumbnail) = (from.Thumbnail, from.MaskThumbnail);

    public void NotifyLayerChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class HistoryItemVm : INotifyPropertyChanged
{
    public required string Text { get; init; }
    public required int Index { get; init; }
    public bool IsCurrent { get; private set; }

    /// <summary>Undone steps that Redo would bring back; shown dimmed.</summary>
    public bool IsFuture { get; private set; }

    public double RowOpacity => IsFuture ? 0.42 : 1.0;

    public void SetPosition(int currentIndex)
    {
        bool current = Index == currentIndex, future = Index > currentIndex;
        if (current == IsCurrent && future == IsFuture) return;
        IsCurrent = current;
        IsFuture = future;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Per-document editing state: history stack, tool instances and the tool context.</summary>
public sealed class DocumentVm : IDisposable
{
    public DocumentVm(Document document, HistoryStack history, ToolOptions options)
    {
        Document = document;
        History = history;
        Options = options;
        Context = new ToolContext { Document = document, Options = options, History = history };
    }

    public Document Document { get; }
    public HistoryStack History { get; }
    public ToolOptions Options { get; }
    public ToolContext Context { get; internal set; }
    public Dictionary<string, ITool> Tools { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ITool? ActiveTool { get; set; }
    public ObservableCollection<LayerItemVm> Layers { get; } = new();
    public ObservableCollection<HistoryItemVm> HistoryItems { get; } = new();
    /// <summary>The eye buttons of the Layers panel; the window turns them into undo steps.</summary>
    public Action<ILayerItem, bool>? SetLayerVisible { get; set; }
    public string? RecoveryPath { get; set; }
    /// <summary><see cref="Document.Version"/> of the last autosave, so an unchanged image is not written again.</summary>
    public int AutosavedVersion { get; set; } = -1;
    /// <summary>Format and options of the last save in this session; Save reuses them without asking.</summary>
    public (string TypeId, BitBrush.IO.SaveOptions Options)? LastSave { get; set; }
    public double ViewZoom { get; set; } = 1;
    public bool ViewInitialized { get; set; }
    public double ViewOffsetX { get; set; }
    public double ViewOffsetY { get; set; }

    /// <param name="thumbnails">Draw the small pictures anew; otherwise only those of layers that had no row.</param>
    public void RefreshLayers(bool thumbnails)
    {
        var old = thumbnails ? new() : Layers.Where(r => r.IsLayer).ToDictionary(r => r.Item);
        Layers.Clear();
        foreach (var (item, depth) in Rows())
        {
            var row = new LayerItemVm(item, depth, item is LayerFolder ? Document.RangeOf(item).Count : 1, (target, visible) => SetLayerVisible?.Invoke(target, visible));
            if (old.TryGetValue(item, out var before)) row.TakeThumbnails(before);
            else row.RenderThumbnail(ThumbnailSize);
            Layers.Add(row);
        }
    }

    /// <summary>The layers and folders to list, from the top, without what is in closed folders.</summary>
    private List<(ILayerItem Item, int Depth)> Rows()
    {
        var rows = new List<(ILayerItem, int)>();
        Add(null, 0);
        return rows;

        void Add(LayerFolder? folder, int depth)
        {
            foreach (var item in Document.ItemsIn(folder).Reverse())
            {
                rows.Add((item, depth));
                if (item is LayerFolder { Expanded: true } open) Add(open, depth + 1);
            }
        }
    }

    /// <summary>Open the folders around what is selected, so that it has a row, and return the index of that.</summary>
    public int ShowActiveRow()
    {
        var active = Document.ActiveItem;
        for (var folder = active.Folder; folder is not null; folder = folder.Folder) folder.Expanded = true;
        if (!LayersAreCurrent) RefreshLayers(thumbnails: false);
        for (int i = 0; i < Layers.Count; i++)
            if (ReferenceEquals(Layers[i].Item, active)) return i;
        return -1;
    }

    /// <summary>
    /// Where layers and folders land that are dropped on a row: in the gap above or below it, or in a folder. Null when
    /// that would change nothing or put a folder into itself.
    /// </summary>
    /// <param name="part">How far down the row, from 0 to 1; more than 1 is the empty space below the last row.</param>
    internal LayerDrop? DropAt(int row, double part, IReadOnlyList<ILayerItem> items)
    {
        var (item, depth) = (Layers[row].Item, Layers[row].Depth);
        var (start, count) = Document.RangeOf(item);
        var drop = part > 1 ? new LayerDrop(0, null, row, LayerDropPlace.Below, 0)
            : item is LayerFolder folder && part >= 0.3 && (folder.Expanded || part < 0.75) ? new LayerDrop(start + count, folder, row, LayerDropPlace.Into, depth + 1)
            : part < (item is LayerFolder ? 0.3 : 0.5) ? new LayerDrop(start + count, item.Folder, row, LayerDropPlace.Above, depth)
            : new LayerDrop(start, item.Folder, row, LayerDropPlace.Below, depth);
        if (items.Any(i => ReferenceEquals(i, drop.Folder) || (i is LayerFolder f && f.Contains(drop.Folder)))) return null;
        var ranges = items.Select(Document.RangeOf).OrderBy(r => r.Start).ToList();
        int first = ranges[0].Start, end = ranges[^1].Start + ranges[^1].Count;
        bool inOnePiece = ranges.Sum(r => r.Count) == end - first;
        return inOnePiece && drop.Slot >= first && drop.Slot <= end && items.All(i => ReferenceEquals(i.Folder, drop.Folder)) ? null : drop;
    }

    public void RefreshLayerDetails()
    {
        foreach (var item in Layers) item.NotifyLayerChanged();
    }

    /// <summary>Thumbnails are rendered at 2× their 40 px display size so they stay sharp on HiDPI screens.</summary>
    private const int ThumbnailSize = 80;

    public void RefreshThumbnails()
    {
        foreach (var item in Layers)
        {
            item.RenderThumbnail(ThumbnailSize);
        }
    }

    /// <summary>After a paint stroke only the active layer changed; skip re-rendering every other thumbnail.</summary>
    public void RefreshActiveThumbnail()
    {
        var active = Document.ActiveLayer;
        foreach (var item in Layers)
        {
            if (ReferenceEquals(item.Item, active)) item.RenderThumbnail(ThumbnailSize);
        }
    }

    /// <summary>The rows still show the layers and folders of the image, in order.</summary>
    public bool LayersAreCurrent => Layers.Select(r => (r.Item, r.Depth)).SequenceEqual(Rows());

    public void RefreshHistory()
    {
        // Rows are kept and only updated: this also runs while the list itself reports a click on one of them.
        for (int i = 0; i <= History.Items.Count; i++)
        {
            string text = i == 0 ? "Open" : History.Items[i - 1].Name;
            if (i == HistoryItems.Count) HistoryItems.Add(new HistoryItemVm { Text = text, Index = i });
            else if (HistoryItems[i].Text != text) HistoryItems[i] = new HistoryItemVm { Text = text, Index = i };
            HistoryItems[i].SetPosition(History.CurrentIndex);
        }
        while (HistoryItems.Count > History.Items.Count + 1) HistoryItems.RemoveAt(HistoryItems.Count - 1);
        HistoryRefreshed?.Invoke(this);
    }

    /// <summary>The list of steps was rebuilt, so whoever shows it must select the current one again.</summary>
    public event Action<DocumentVm>? HistoryRefreshed;

    public void Dispose()
    {
        History.Dispose();
        Document.Dispose();
    }
}
