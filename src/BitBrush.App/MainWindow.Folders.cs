using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using BitBrush.App.Dialogs;
using BitBrush.Core;
using BitBrush.History;
using BitBrush.Tools;

namespace BitBrush.App;

/// <summary>The Layers panel: its rows and controls, and the order of layers and folders.</summary>
public sealed partial class MainWindow
{
    // ---- What is selected ----

    private void SelectActiveRow()
    {
        if (_active is null) return;
        int row = _active.ShowActiveRow();
        // Setting the same index again would deselect the other rows.
        if (row >= 0 && LayerList.SelectedIndex != row) LayerList.SelectedIndex = row;
    }

    /// <summary>All selected layers and folders, from bottom to top; always at least one.</summary>
    private IReadOnlyList<ILayerItem> SelectedItems()
    {
        var (rows, doc) = (_active!.Layers, _active.Document);
        var items = LayerList.Selection.SelectedIndexes.Where(i => i >= 0 && i < rows.Count).Select(i => rows[i].Item).ToList();
        return doc.Outermost(items.Contains(doc.ActiveItem) ? items : new[] { doc.ActiveItem });
    }

    private bool _refused; // the press that is under way did nothing, so neither does its release

    private bool NeedsLayer(ITool? tool) => tool is StrokeToolBase { IsActive: false } && !(tool is TextTool && _options.TextOwnLayer);

    /// <summary>Whatever changes pixels needs a layer. True, with a hint, when a folder is selected instead.</summary>
    private bool RefuseFolder()
    {
        if (_active?.Document.ActiveFolder is not { } folder) return false;
        StatusMessage.Text = $"\"{folder.Name}\" is a folder. Select one of its layers first.";
        return true;
    }

    // ---- Blend mode, opacity and the like ----

    private bool _syncingLayer;
    private LayerBlendMode?[] _blendChoices = Array.Empty<LayerBlendMode?>();
    private bool _folderSelected;

    private void InitializeLayerPanel()
    {
        LayerBlendCombo.SelectionChanged += (_, _) =>
        {
            if (_syncingLayer || _active is null || LayerBlendCombo.SelectedIndex < 0) return;
            var item = _active.Document.ActiveItem;
            ChangeLayer(_active, item, "Blend Mode", LayerValues.Of(item) with { Blend = _blendChoices[LayerBlendCombo.SelectedIndex] });
        };
        LayerBlendCombo.DropDownClosed += (_, _) => Canvas.Focus();
        LayerOpacitySlider.ValueChanged += v =>
        {
            if (_syncingLayer || _active is null) return;
            var item = _active.Document.ActiveItem;
            ChangeLayer(_active, item, "Opacity", LayerValues.Of(item) with { Opacity = (byte)Math.Round(v * 255 / 100) });
        };
        Canvas.CannotPaint = () => _active?.Document.ActiveFolder is not null && NeedsLayer(_active.ActiveTool);

        // A press on one of several selected rows selects only that one, but dragging it takes all of them along.
        LayerList.AddHandler(PointerPressedEvent, (_, _) => _selectedBeforePress = _active is null ? Array.Empty<ILayerItem>() : SelectedItems(), RoutingStrategies.Tunnel);
        // The list items mark the press as handled when they select, so listen to handled events as well.
        LayerList.AddHandler(PointerPressedEvent, LayerList_PointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        LayerList.AddHandler(PointerMovedEvent, LayerList_PointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        LayerList.AddHandler(PointerReleasedEvent, LayerList_PointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        LayerList.PointerCaptureLost += (_, _) => EndLayerDrag();
        LayerList.DoubleTapped += (_, e) =>
        {
            if (!IsOnToggle(e.Source) && e.Source is StyledElement { DataContext: LayerItemVm }) LayerProperties_Click(LayerList, e);
        };
    }

    /// <summary>Show the blend mode and opacity of the selected layer or folder.</summary>
    private void SyncLayerControls()
    {
        _syncingLayer = true;
        LayerControls.IsVisible = _active is not null && LayerList.IsVisible;
        if (_active?.Document.ActiveItem is { } item)
        {
            var values = LayerValues.Of(item);
            if (_blendChoices.Length == 0 || _folderSelected != item is LayerFolder)
            {
                _folderSelected = item is LayerFolder;
                _blendChoices = LayerPropertiesDialog.BlendChoices(item);
                LayerBlendCombo.ItemsSource = _blendChoices.Select(LayerPropertiesDialog.BlendName).ToArray();
                Canvas.UpdateCursor();
            }
            LayerBlendCombo.SelectedIndex = Array.IndexOf(_blendChoices, values.Blend);
            LayerOpacitySlider.Value = Math.Round(item.Opacity * 100 / 255.0);
            LayerOpacityText.Text = $"{Math.Round(item.Opacity * 100 / 255.0)}%";
            LockTransparencyBtn.IsChecked = values.Locked;
            LockTransparencyBtn.IsEnabled = MaskLayerBtn.IsEnabled = item is Layer;
        }
        _syncingLayer = false;
    }

    /// <summary>Change visibility, opacity or blend mode as an undo step; a slider drag stays a single step.</summary>
    private void ChangeLayer(DocumentVm vm, ILayerItem item, string what, LayerValues after)
    {
        if (LayerValues.Of(item) == after) return;
        FinishTool(vm);
        var history = vm.History;
        if (history.CurrentIndex == history.Items.Count && history.Items.Count > 0 && !history.IsAtSavedState
            && history.Items[^1] is LayerValuesCommand last && last.TryExtend(item, what, after))
        {
            vm.Document.Touch();
            RefreshLayerValues(vm);
            return;
        }
        string name = item is LayerFolder ? $"Folder {what}" : string.Format(HistoryNames.LayerPropertyFormat, what);
        var command = new LayerValuesCommand(name, what, item, LayerValues.Of(item), after, () => RefreshLayerValues(vm));
        after.ApplyTo(item);
        history.Push(command);
        vm.Document.Touch();
        RefreshLayerValues(vm);
    }

    private void RefreshLayerValues(DocumentVm vm)
    {
        vm.RefreshLayerDetails();
        if (_active == vm)
        {
            Canvas.RecomposeAll();
            UpdateStatus();
        }
    }

    private void ToggleLayerVisibility_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var item = _active.Document.ActiveItem;
        ChangeLayer(_active, item, "Visibility", LayerValues.Of(item) with { Visible = !item.Visible });
    }

    /// <summary>Show the active layer only where the one below it has pixels, or everywhere again.</summary>
    private void ClipLayer_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null || RefuseFolder()) return;
        var (doc, layer) = (_active.Document, _active.Document.ActiveLayer);
        if (!layer.Clipped && ReferenceEquals(doc.ItemsIn(layer.Folder)[0], layer))
        {
            StatusMessage.Text = $"There is nothing below \"{layer.Name}\"{(layer.Folder is null ? "" : " in its folder")} to clip it to.";
            return;
        }
        ChangeLayer(_active, layer, "Clipping", LayerValues.Of(layer) with { Clipped = !layer.Clipped });
        StatusMessage.Text = layer.Clipped ? $"\"{layer.Name}\" is shown only where the layer below it has pixels." : $"\"{layer.Name}\" is shown everywhere again.";
    }

    private async void LayerProperties_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var vm = _active;
        var item = vm.Document.ActiveItem;
        var original = LayerValues.Of(item);
        var dialog = new LayerPropertiesDialog(item, vm.Document.LayerCount > 1);
        LayerValues Chosen() => original with { Visible = dialog.ResultVisible, Opacity = dialog.ResultOpacity, Blend = dialog.BlendMode };
        dialog.PreviewChanged += () =>
        {
            // Live preview on the canvas; the history step is still taken once, against the original values.
            Chosen().ApplyTo(item);
            Canvas.RecomposeAll();
        };
        bool ok = await dialog.ShowDialog<bool>(this);
        original.ApplyTo(item);
        Canvas.RecomposeAll();
        if (!ok || _active != vm) return;
        var before = DocumentState.Capture(vm.Document);
        (Chosen() with { Locked = dialog.LockTransparency, Clipped = dialog.Clipped }).ApplyTo(item);
        item.Name = dialog.LayerName ?? item.Name;
        if (item is Layer layer) layer.FrameDelay = dialog.FrameDelay;
        vm.Document.MarkDirty();
        PushDocumentStateChange(item is Layer ? string.Format(HistoryNames.LayerPropertyFormat, "Properties") : "Folder Properties", before, vm);
    }

    // ---- Folders ----

    /// <summary>Put the selected layers into a new folder.</summary>
    private void NewFolder_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var before = DocumentState.Capture(doc);
        int number = doc.Folders.Count + 1;
        while (doc.Folders.Any(f => f.Name == $"Folder {number}")) number++;
        doc.Group(SelectedItems(), $"Folder {number}");
        PushDocumentStateChange("New Folder", before, _active);
        StatusMessage.Text = "Drag more layers onto the folder to put them in. It is removed together with its last layer.";
    }

    private void Ungroup_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        if ((doc.ActiveFolder ?? doc.ActiveLayer.Folder) is not { } folder) { StatusMessage.Text = "The layer is not in a folder."; return; }
        var before = DocumentState.Capture(doc);
        doc.Ungroup(folder);
        PushDocumentStateChange("Ungroup Folder", before, _active);
    }

    private void ToggleFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (_active is null || (sender as StyledElement)?.DataContext is not LayerItemVm { Folder: { } folder }) return;
        folder.Expanded = !folder.Expanded;
        if (!folder.Expanded && folder.Contains(_active.Document.ActiveItem))
        {
            // The selected layer has no row any more; the folder stands for it.
            FinishTool(_active);
            _active.Document.ActiveItem = folder;
            SyncLayerControls();
        }
        _active.RefreshLayers(thumbnails: false);
        SelectActiveRow();
    }

    // ---- Commands for layers and folders ----

    private void DeleteLayer_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var items = SelectedItems();
        var before = DocumentState.Capture(doc);
        if (!doc.RemoveItems(items)) { StatusMessage.Text = "A document must keep at least one layer."; return; }
        PushDocumentStateChange(items.Count > 1 ? "Delete Layers" : items[0] is LayerFolder ? "Delete Folder" : HistoryNames.DeleteLayer, before, _active);
    }

    private void DuplicateLayer_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var before = DocumentState.Capture(doc);
        var folder = doc.ActiveFolder;
        if (folder is not null) doc.DuplicateFolder(folder); else doc.DuplicateActiveLayer();
        PushDocumentStateChange(folder is null ? HistoryNames.DuplicateLayer : "Duplicate Folder", before, _active);
    }

    /// <summary>Merge a layer with the one below it, all that is in a folder, or all selected layers.</summary>
    private void MergeLayerDown_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var items = SelectedItems();
        string name;
        var before = DocumentState.Capture(doc);
        if (items.Count > 1)
        {
            doc.MergeFolder(doc.Group(items, items[^1].Name));
            name = "Merge Layers";
        }
        else if (doc.ActiveFolder is { } folder)
        {
            doc.MergeFolder(folder);
            name = "Merge Folder";
        }
        else if (doc.MergeDownProblem() is { } problem) { StatusMessage.Text = problem; return; }
        else
        {
            doc.MergeDown();
            name = HistoryNames.MergeLayerDown;
        }
        PushDocumentStateChange(name, before, _active);
    }

    private void MoveLayerUp_Click(object? sender, RoutedEventArgs e) => MoveActiveItem(HistoryNames.MoveLayerUp, (doc, item) => doc.StepFrom(item, up: true));

    private void MoveLayerDown_Click(object? sender, RoutedEventArgs e) => MoveActiveItem(HistoryNames.MoveLayerDown, (doc, item) => doc.StepFrom(item, up: false));

    private void MoveLayerTop_Click(object? sender, RoutedEventArgs e) => MoveActiveItem(HistoryNames.MoveLayerToTop, (doc, item) => ToEnd(doc, item, top: true));

    private void MoveLayerBottom_Click(object? sender, RoutedEventArgs e) => MoveActiveItem(HistoryNames.MoveLayerToBottom, (doc, item) => ToEnd(doc, item, top: false));

    /// <summary>The top or bottom of the folder an item is in; from there, that of the whole image.</summary>
    private static (int, LayerFolder?)? ToEnd(Document doc, ILayerItem item, bool top)
    {
        int End((int Start, int Count) range) => top ? range.Start + range.Count : range.Start;
        int at = End(doc.RangeOf(item)), last = top ? doc.LayerCount : 0;
        if (item.Folder is null) return at == last ? null : (last, null);
        int edge = End(doc.RangeOf(item.Folder));
        return at == edge ? (last, null) : (edge, item.Folder);
    }

    private void MoveActiveItem(string name, Func<Document, ILayerItem, (int Slot, LayerFolder? Folder)?> target)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        if (target(doc, doc.ActiveItem) is not { } to) return;
        MoveItems(new[] { doc.ActiveItem }, to.Slot, to.Folder, name);
    }

    private void MoveItems(IReadOnlyList<ILayerItem> items, int slot, LayerFolder? folder, string name)
    {
        var doc = _active!.Document;
        if (items.Any(i => !ReferenceEquals(i.Folder, folder))) name = folder is null ? "Move out of Folder" : "Move to Folder";
        var before = DocumentState.Capture(doc);
        if (doc.MoveItems(items, slot, folder)) PushDocumentStateChange(name, before, _active);
    }

    private void GoToTopLayer_Click(object? sender, RoutedEventArgs e) => GoToRow(_ => 0);

    private void GoToBottomLayer_Click(object? sender, RoutedEventArgs e) => GoToRow(_ => int.MaxValue);

    private void GoToLayerAbove_Click(object? sender, RoutedEventArgs e) => GoToRow(row => row - 1);

    private void GoToLayerBelow_Click(object? sender, RoutedEventArgs e) => GoToRow(row => row + 1);

    private void GoToRow(Func<int, int> choose)
    {
        FinalizePendingTool();
        if (_active is null) return;
        int row = Math.Clamp(choose(_active.ShowActiveRow()), 0, _active.Layers.Count - 1);
        _active.Document.ActiveItem = _active.Layers[row].Item;
        SelectActiveRow();
        UpdateStatus();
    }

    // ---- Dragging rows ----

    // Dragging shows where the layers would land; the order changes once, when they are dropped.
    private IReadOnlyList<ILayerItem> _selectedBeforePress = Array.Empty<ILayerItem>();
    private IReadOnlyList<ILayerItem>? _layerDrag;
    private LayerDrop? _layerDrop;
    private bool _layerDragging;
    private Point _layerDragStart;

    private static bool IsOnToggle(object? source)
        => (source as Visual)?.FindAncestorOfType<ToggleButton>(includeSelf: true) is not null;

    private void LayerList_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        EndLayerDrag();
        if (_active is null || IsOnToggle(e.Source) || !e.GetCurrentPoint(LayerList).Properties.IsLeftButtonPressed || e.KeyModifiers != KeyModifiers.None) return;
        if (e.Source is not StyledElement { DataContext: LayerItemVm row }) return;
        // The two small pictures of a layer with a mask choose which of them is painted on.
        if (row.Item == _active.Document.ActiveItem && (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Tag is "picture" or "mask") is { } thumb)
            SetEditMask(thumb.Tag is "mask");
        _layerDrag = _selectedBeforePress.Contains(row.Item) ? _selectedBeforePress : new[] { row.Item };
        _layerDragStart = e.GetPosition(LayerList);
    }

    private void LayerList_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_active is null || _layerDrag is null) return;
        var position = e.GetPosition(LayerList);
        if (!_layerDragging)
        {
            if (Math.Abs(position.Y - _layerDragStart.Y) < 6) return;
            e.Pointer.Capture(LayerList);
            _layerDragging = true;
        }
        _layerDrop = null;
        LayerDropLine.IsVisible = false;
        for (int i = 0; i < _active.Layers.Count; i++)
        {
            if (LayerList.ContainerFromIndex(i) is not { } row || row.TranslatePoint(default, LayerList) is not { } top) continue;
            double part = (position.Y - top.Y) / Math.Max(1, row.Bounds.Height);
            if (part > 1 && i < _active.Layers.Count - 1) continue;
            _layerDrop = _active.DropAt(i, Math.Max(0, part), _layerDrag);
            if (_layerDrop is { } drop) ShowDrop(drop, top.Y, row.Bounds.Height);
            break;
        }
    }

    /// <summary>A line in the gap, as far in as the folder it belongs to, or a frame around a folder.</summary>
    private void ShowDrop(LayerDrop drop, double top, double height)
    {
        bool into = drop.Place == LayerDropPlace.Into;
        double y = into ? top : drop.Place == LayerDropPlace.Above ? top - 1 : top + height - 1;
        LayerDropLine.Classes.Set("into", into);
        LayerDropLine.Height = into ? height : 2;
        double left = into ? 6 : 8 + Math.Min(drop.Depth, 5) * LayerItemVm.IndentStep;
        LayerDropLine.Margin = new Thickness(left, Math.Clamp(y, 0, Math.Max(0, LayerList.Bounds.Height - LayerDropLine.Height)), into ? 6 : 8, 0);
        LayerDropLine.IsVisible = true;
    }

    private void LayerList_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var (items, target, dragging) = (_layerDrag, _layerDrop, _layerDragging);
        EndLayerDrag();
        if (dragging) e.Pointer.Capture(null);
        if (_active is null || items is null || target is not { } drop) return;
        FinalizePendingTool();
        MoveItems(items, drop.Slot, drop.Folder, drop.Slot > _active.Document.RangeOf(items[0]).Start ? HistoryNames.MoveLayerUp : HistoryNames.MoveLayerDown);
    }

    private void EndLayerDrag()
    {
        _layerDrag = null;
        _layerDrop = null;
        _layerDragging = false;
        LayerDropLine.IsVisible = false;
    }
}

/// <summary>What the Layers panel can change about a layer or folder without touching pixels.</summary>
internal readonly record struct LayerValues(bool Visible, byte Opacity, LayerBlendMode? Blend, bool Locked, bool Clipped)
{
    public static LayerValues Of(ILayerItem item) => item is Layer layer
        ? new(layer.Visible, layer.Opacity, layer.BlendMode, layer.LockTransparency, layer.Clipped)
        : new(item.Visible, item.Opacity, ((LayerFolder)item).BlendMode, false, false);

    public void ApplyTo(ILayerItem item)
    {
        item.Visible = Visible;
        item.Opacity = Opacity;
        if (item is not Layer layer) { ((LayerFolder)item).BlendMode = Blend; return; }
        layer.BlendMode = Blend ?? LayerBlendMode.Normal;
        layer.LockTransparency = Locked;
        layer.Clipped = Clipped;
        layer.IsDirty = true;
    }
}

internal sealed class LayerValuesCommand(string name, string what, ILayerItem item, LayerValues before, LayerValues after, Action refresh) : IHistoryCommand
{
    private LayerValues _after = after;
    private long _changedAt = Environment.TickCount64;

    public string Name => name;
    public long EstimatedBytes => 64;

    /// <summary>Take in the next change of the same value if it follows right away (a slider being dragged).</summary>
    public bool TryExtend(ILayerItem target, string changed, LayerValues values)
    {
        if (!ReferenceEquals(target, item) || changed != what || Environment.TickCount64 - _changedAt > 1200) return false;
        _changedAt = Environment.TickCount64;
        _after = values;
        values.ApplyTo(item);
        return true;
    }

    public void Undo() { before.ApplyTo(item); refresh(); }
    public void Redo() { _after.ApplyTo(item); refresh(); }
}
