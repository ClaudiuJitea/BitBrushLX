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

public sealed class LayerItemVm : INotifyPropertyChanged
{
    private readonly Action _changed;
    private Bitmap? _thumbnail;

    public LayerItemVm(Layer layer, Action changed)
    {
        Layer = layer;
        _changed = changed;
    }

    public Layer Layer { get; }

    public string Name
    {
        get => Layer.Name;
        set
        {
            if (Layer.Name == value) return;
            Layer.Name = value;
            OnPropertyChanged();
            _changed();
        }
    }

    /// <summary>Only what differs from a plain layer: blend mode and/or opacity, else "Normal".</summary>
    public string Detail
    {
        get
        {
            var parts = new List<string>(2);
            if (Layer.BlendMode != LayerBlendMode.Normal) parts.Add(Layer.BlendMode.DisplayName());
            if (Layer.Opacity != 255) parts.Add($"{(int)Math.Round(Layer.Opacity * 100 / 255.0)}%");
            if (!Layer.Visible) parts.Add("Hidden");
            return parts.Count == 0 ? "Normal · 100%" : string.Join(" · ", parts);
        }
    }

    public bool IsVisible
    {
        get => Layer.Visible;
        set
        {
            if (Layer.Visible == value) return;
            Layer.Visible = value;
            OnPropertyChanged();
            _changed();
        }
    }

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        set { _thumbnail = value; OnPropertyChanged(); }
    }

    public void NotifyLayerChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(IsVisible));
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class HistoryItemVm
{
    public required string Text { get; init; }
    public required int Index { get; init; }
    public bool IsCurrent { get; init; }

    /// <summary>Undone steps that Redo would bring back; shown dimmed.</summary>
    public bool IsFuture { get; init; }

    public double RowOpacity => IsFuture ? 0.42 : 1.0;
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
    public string? RecoveryPath { get; set; }
    public double ViewZoom { get; set; } = 1;
    public bool ViewInitialized { get; set; }
    public double ViewOffsetX { get; set; }
    public double ViewOffsetY { get; set; }

    public void RefreshLayers(bool thumbnails)
    {
        Layers.Clear();
        foreach (var layer in Document.Layers.Reverse())
        {
            var item = new LayerItemVm(layer, () => Document.MarkDirty());
            item.Thumbnail = thumbnails ? BitmapHelper.ToThumbnail(layer.Surface, ThumbnailSize) : null;
            Layers.Add(item);
        }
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
            item.Thumbnail = BitmapHelper.ToThumbnail(item.Layer.Surface, ThumbnailSize);
        }
    }

    /// <summary>After a paint stroke only the active layer changed; skip re-rendering every other thumbnail.</summary>
    public void RefreshActiveThumbnail()
    {
        var active = Document.ActiveLayer;
        foreach (var item in Layers)
        {
            if (ReferenceEquals(item.Layer, active)) item.Thumbnail = BitmapHelper.ToThumbnail(item.Layer.Surface, ThumbnailSize);
        }
    }

    public void RefreshHistory()
    {
        HistoryItems.Clear();
        for (int i = 0; i <= History.Items.Count; i++)
        {
            string text = i == 0 ? "Open" : History.Items[i - 1].Name;
            HistoryItems.Add(new HistoryItemVm { Text = text, Index = i, IsCurrent = i == History.CurrentIndex, IsFuture = i > History.CurrentIndex });
        }
    }

    public void Dispose()
    {
        History.Dispose();
        Document.Dispose();
    }
}
