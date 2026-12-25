namespace BitBrush.Core;

/// <summary>A row of the layer list: a <see cref="Layer"/> or a <see cref="LayerFolder"/>.</summary>
public interface ILayerItem
{
    string Name { get; set; }
    bool Visible { get; set; }
    byte Opacity { get; set; }

    /// <summary>The folder the item is directly in; null at the top level.</summary>
    LayerFolder? Folder { get; set; }
}

/// <summary>
/// Layers that are shown, moved, blended and faded together. A folder has no list of its own: the layers point to it, and
/// lie next to each other in <see cref="Document.Layers"/>. Without any layer there is no folder.
/// </summary>
public sealed class LayerFolder : ILayerItem
{
    public LayerFolder(string name) => Name = name;

    public string Name { get; set; }
    public bool Visible { get; set; } = true;
    public byte Opacity { get; set; } = 255;
    public LayerFolder? Folder { get; set; }

    /// <summary>
    /// How the folder as one picture is blended with what is below it. Null passes the layers through: each blends with
    /// everything below, as if there were no folder, so that putting layers into one does not change how they look.
    /// </summary>
    public LayerBlendMode? BlendMode { get; set; }

    /// <summary>The list shows what is in it. Only a matter of the view, so undo leaves it alone.</summary>
    public bool Expanded { get; set; } = true;

    /// <summary>Neither the folder nor one around it is hidden.</summary>
    public bool IsShown => Visible && Folder?.IsShown != false;

    /// <summary>The item is in this folder, directly or in a folder within it.</summary>
    public bool Contains(ILayerItem? item)
    {
        for (var folder = item?.Folder; folder is not null; folder = folder.Folder)
            if (ReferenceEquals(folder, this)) return true;
        return false;
    }

    internal LayerFolder Copy(LayerFolder? into) => new(Name) { Visible = Visible, Opacity = Opacity, BlendMode = BlendMode, Expanded = Expanded, Folder = into };
}

public sealed partial class Document
{
    private LayerFolder? _activeFolder;

    /// <summary>
    /// The folder that is selected in place of a layer. The active layer is then the topmost one in it, so that a new
    /// layer lands in the folder; commands that change pixels should ask for a layer instead.
    /// </summary>
    public LayerFolder? ActiveFolder
    {
        get => _activeFolder;
        set
        {
            var (start, count) = value is null ? (0, 0) : RangeOf(value);
            if (count > 0)
            {
                ActiveLayerIndex = start + count - 1;
                ActiveLayer.EditMask = false;
            }
            _activeFolder = count > 0 ? value : null;
        }
    }

    /// <summary>The selected row of the layer list.</summary>
    public ILayerItem ActiveItem
    {
        get => _activeFolder is not null ? _activeFolder : ActiveLayer;
        set
        {
            if (value is LayerFolder folder) ActiveFolder = folder;
            else if (_layers.IndexOf((Layer)value) is >= 0 and var index) ActiveLayerIndex = index;
        }
    }

    /// <summary>The place of an item in <see cref="Layers"/>: of a folder, all layers in it.</summary>
    public (int Start, int Count) RangeOf(ILayerItem item)
    {
        if (item is Layer layer) return _layers.IndexOf(layer) is >= 0 and var at ? (at, 1) : (0, 0);
        var folder = (LayerFolder)item;
        int start = _layers.FindIndex(folder.Contains);
        if (start < 0) return (0, 0);
        int end = start;
        while (end < _layers.Count && folder.Contains(_layers[end])) end++;
        return (start, end - start);
    }

    /// <summary>The layer itself, or all layers in a folder.</summary>
    public IReadOnlyList<Layer> LayersOf(ILayerItem item)
    {
        var (start, count) = RangeOf(item);
        return _layers.GetRange(start, count);
    }

    /// <summary>What is directly in a folder, or at the top level for null, from bottom to top.</summary>
    public IReadOnlyList<ILayerItem> ItemsIn(LayerFolder? folder)
    {
        var items = new List<ILayerItem>();
        foreach (var layer in _layers)
            if (ItemAt(layer, folder) is { } item && (items.Count == 0 || !ReferenceEquals(items[^1], item))) items.Add(item);
        return items;
    }

    /// <summary>The layer or the folder around it that lies directly in <paramref name="folder"/>; null if it is somewhere else.</summary>
    private static ILayerItem? ItemAt(Layer layer, LayerFolder? folder)
    {
        ILayerItem item = layer;
        while (!ReferenceEquals(item.Folder, folder))
        {
            if (item.Folder is null) return null;
            item = item.Folder;
        }
        return item;
    }

    /// <summary>All folders, each after the one it is in.</summary>
    public IReadOnlyList<LayerFolder> Folders
    {
        get
        {
            var found = new List<LayerFolder>();
            foreach (var layer in _layers) Add(layer.Folder);
            return found;

            void Add(LayerFolder? folder)
            {
                if (folder is null || found.Contains(folder)) return;
                Add(folder.Folder);
                found.Add(folder);
            }
        }
    }

    /// <summary>Leave out what is in a folder that is listed as well; from bottom to top.</summary>
    public IReadOnlyList<ILayerItem> Outermost(IEnumerable<ILayerItem> items)
    {
        var all = items.Distinct().ToList();
        return all.Where(i => !all.Any(o => o is LayerFolder f && f.Contains(i))).OrderBy(i => RangeOf(i).Start).ToList();
    }

    /// <summary>
    /// Move layers and folders to a gap of the layer list, counted from the bottom, and into <paramref name="folder"/>.
    /// The gap must lie in or next to that folder. False when a folder would end up within itself.
    /// </summary>
    public bool MoveItems(IEnumerable<ILayerItem> items, int slot, LayerFolder? folder)
    {
        var moving = Outermost(items);
        if (moving.Any(i => ReferenceEquals(i, folder) || (i is LayerFolder f && f.Contains(folder)))) return false;
        var active = ActiveItem;
        bool mask = ActiveLayer.EditMask;
        var layers = moving.SelectMany(LayersOf).ToList();
        slot -= _layers.Take(slot).Count(layers.Contains);
        _layers.RemoveAll(layers.Contains);
        _layers.InsertRange(slot, layers);
        foreach (var item in moving) item.Folder = folder;
        KeepFoldersTogether();
        ActiveItem = active;
        ActiveLayer.EditMask = mask;
        MarkDirty();
        return true;
    }

    /// <summary>
    /// Where an item goes when it is moved up or down by one step: past its neighbor, into it if that is an open folder,
    /// or out of its own folder at the end of it. Null at the end of the list.
    /// </summary>
    public (int Slot, LayerFolder? Folder)? StepFrom(ILayerItem item, bool up)
    {
        var (start, count) = RangeOf(item);
        int edge = up ? start + count : start, beside = up ? edge : edge - 1;
        var folder = item.Folder;
        var neighbor = beside >= 0 && beside < _layers.Count ? ItemAt(_layers[beside], folder) : null;
        if (neighbor is LayerFolder { Expanded: true } open) return (edge, open);
        if (neighbor is not null)
        {
            var (first, size) = RangeOf(neighbor);
            return (up ? first + size : first, folder);
        }
        return folder is null ? null : (edge, folder.Folder);
    }

    /// <summary>Put items into a new folder in the place of the topmost of them, and select it.</summary>
    public LayerFolder Group(IEnumerable<ILayerItem> items, string name)
    {
        var moving = Outermost(items);
        var top = moving[^1];
        var folder = new LayerFolder(name) { Folder = top.Folder };
        var (start, count) = RangeOf(top);
        MoveItems(moving, start + count, folder);
        ActiveFolder = folder;
        return folder;
    }

    /// <summary>Remove a folder, but not what is in it, which stays hidden or faded if the folder was.</summary>
    public void Ungroup(LayerFolder folder)
    {
        var items = ItemsIn(folder);
        foreach (var item in items)
        {
            item.Folder = folder.Folder;
            item.Visible &= folder.Visible;
            item.Opacity = ByteMath.FastScale(item.Opacity, folder.Opacity);
        }
        ActiveItem = items[^1];
        MarkDirty();
    }

    /// <summary>Remove layers and whole folders; false when no layer would be left.</summary>
    public bool RemoveItems(IEnumerable<ILayerItem> items)
    {
        var layers = Outermost(items).SelectMany(LayersOf).ToList();
        if (layers.Count == 0 || layers.Count == _layers.Count) return false;
        int first = _layers.IndexOf(layers[0]);
        _layers.RemoveAll(layers.Contains);
        ActiveLayerIndex = first;
        MarkDirty();
        return true;
    }

    public LayerFolder DuplicateFolder(LayerFolder folder)
    {
        var (start, count) = RangeOf(folder);
        var copies = CopyFolders(_layers.GetRange(start, count), folder.Folder);
        _layers.InsertRange(start + count, copies);
        var copy = copies[0].Folder!;
        while (!ReferenceEquals(copy.Folder, folder.Folder)) copy = copy.Folder!;
        copy.Name = $"{folder.Name} copy";
        ActiveFolder = copy;
        MarkDirty();
        return copy;
    }

    /// <summary>Copies of layers in copies of their folders, down to but without <paramref name="keep"/>.</summary>
    private static List<Layer> CopyFolders(IEnumerable<Layer> layers, LayerFolder? keep)
    {
        var folders = new Dictionary<LayerFolder, LayerFolder>();
        LayerFolder? CopyOf(LayerFolder? folder)
        {
            if (folder is null || ReferenceEquals(folder, keep)) return folder;
            if (!folders.TryGetValue(folder, out var copy)) folders[folder] = copy = folder.Copy(CopyOf(folder.Folder));
            return copy;
        }
        return layers.Select(l =>
        {
            var copy = l.Clone();
            copy.Folder = CopyOf(l.Folder);
            return copy;
        }).ToList();
    }

    /// <summary>What is in a folder as one picture, without the opacity of the folder itself.</summary>
    public Surface RenderFolder(LayerFolder folder) => Compositor.Render(LayerPlan.In(this, folder), Width, Height);

    /// <summary>Make one layer of a folder.</summary>
    public Layer MergeFolder(LayerFolder folder)
    {
        var (start, count) = RangeOf(folder);
        var merged = new Layer(RenderFolder(folder), folder.Name)
        {
            Visible = folder.Visible,
            Opacity = folder.Opacity,
            BlendMode = folder.BlendMode ?? LayerBlendMode.Normal,
            Folder = folder.Folder,
            FrameDelay = _layers.GetRange(start, count).Max(l => l.FrameDelay),
        };
        _layers.RemoveRange(start, count);
        _layers.Insert(start, merged);
        ActiveLayerIndex = start;
        MarkDirty();
        return merged;
    }

    /// <summary>Why the active layer cannot be merged with the one below it, as a sentence; null when it can.</summary>
    public string? MergeDownProblem()
    {
        if (_activeLayerIndex <= 0) return "No layer below to merge into.";
        var (lower, upper) = (_layers[_activeLayerIndex - 1], ActiveLayer);
        if (!ReferenceEquals(lower.Folder, upper.Folder))
            return ReferenceEquals(ItemAt(lower, upper.Folder), null) ? "This is the lowest layer of its folder. Select the folder to merge all of it." : "Below is a folder. Merge the folder first.";
        return lower.Clipped && !upper.Clipped ? $"\"{lower.Name}\" is clipped to the layer below it. Merge that one first." : null;
    }

    /// <summary>
    /// The layers of a folder must lie next to each other. A layer that has been separated from the others by a move leaves
    /// the folder.
    /// </summary>
    private void KeepFoldersTogether()
    {
        var closed = new HashSet<LayerFolder>();
        var open = new List<LayerFolder>();
        foreach (var layer in _layers)
        {
            var path = new List<LayerFolder>();
            for (var folder = layer.Folder; folder is not null; folder = folder.Folder) path.Insert(0, folder);
            int broken = path.FindIndex(closed.Contains);
            if (broken >= 0)
            {
                layer.Folder = path[broken].Folder;
                path.RemoveRange(broken, path.Count - broken);
            }
            foreach (var folder in open) if (!path.Contains(folder)) closed.Add(folder);
            open = path;
        }
    }
}
