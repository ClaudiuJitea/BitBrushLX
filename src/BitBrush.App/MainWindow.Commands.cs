using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using BitBrush.App.Dialogs;
using BitBrush.App.Services;
using BitBrush.Core;
using BitBrush.History;
using BitBrush.IO;
using BitBrush.Tools;

namespace BitBrush.App;

public sealed partial class MainWindow
{
    // ---------------------------------------------------------------- File

    private async void New_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new NewImageDialog();
        if (!await dialog.ShowDialog<bool>(this)) return;
        var vm = CreateDocument(dialog.ImageWidth, dialog.ImageHeight, BackgroundFill(dialog.BackgroundIndex), dialog.Dpi, dialog.Unit, $"Untitled {++_untitledCounter}");
        Canvas.ZoomToWindow();
        vm.ViewZoom = Canvas.Zoom;
        vm.ViewOffsetX = Canvas.OffsetX;
        vm.ViewOffsetY = Canvas.OffsetY;
    }

    /// <summary>The colour a new image starts with, by index into <see cref="SettingsMapper.BackgroundLabels"/>.</summary>
    private ColorBgra BackgroundFill(int index) => index switch
    {
        1 => ColorBgra.Transparent,
        2 => _primary,
        3 => _secondary,
        _ => ColorBgra.White,
    };

    private async void Open_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Image",
            AllowMultiple = true,
            FileTypeFilter = PickerTypes(),
        });
        foreach (var file in files)
        {
            await OpenPathAsync(file.Path.LocalPath);
        }
    }

    private static FilePickerFileType[] PickerTypes()
    {
        var all = FileTypeRegistry.All.Where(t => t.CanRead).SelectMany(t => t.Extensions).Distinct().ToArray();
        var list = new List<FilePickerFileType> { new("All images") { Patterns = all.Select(e => "*" + e).ToArray() } };
        foreach (var type in FileTypeRegistry.All.Where(t => t.CanRead))
        {
            list.Add(new FilePickerFileType(type.Name) { Patterns = type.Extensions.Select(e => "*" + e).ToArray() });
        }
        return list.ToArray();
    }

    private async Task OpenPathAsync(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                ShowMessage("Open Image", $"The file does not exist:\n{path}");
                return;
            }
            StatusMessage.Text = $"Opening {Path.GetFileName(path)}…";
            var loaded = await Task.Run(() => ImageIO.Load(path));
            if (!string.Equals(Path.GetExtension(path), ".bblx", StringComparison.OrdinalIgnoreCase))
            {
                loaded.Document.Unit = SettingsMapper.ParseUnit(App.Settings.Units);
            }
            var vm = AttachDocument(loaded.Document);
            loaded.Document.MarkSaved();
            vm.RefreshHistory();
            App.SettingsService.AddRecent(path);
            BuildDynamicMenus();
            UpdateTitle();
            Canvas.ZoomToWindow();
            vm.ViewZoom = Canvas.Zoom;
            vm.ViewOffsetX = Canvas.OffsetX;
            vm.ViewOffsetY = Canvas.OffsetY;
            StatusMessage.Text = $"Opened {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            ShowMessage("Open Image", $"Could not open the image:\n{ex.Message}");
        }
    }

    private DocumentVm AddLoadedDocument(Document document)
    {
        var vm = AttachDocument(document);
        if (document.FilePath is not null) App.SettingsService.AddRecent(document.FilePath);
        return vm;
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (_active is null) return;
        await SaveDocumentAsync(_active, saveAs: false);
    }

    private async void SaveAs_Click(object? sender, RoutedEventArgs e)
    {
        if (_active is null) return;
        await SaveDocumentAsync(_active, saveAs: true);
    }

    private async void SaveAll_Click(object? sender, RoutedEventArgs e)
    {
        foreach (var vm in _documents.Where(d => d.Document.IsDirty).ToList())
        {
            if (!await SaveDocumentAsync(vm, saveAs: false)) break;
        }
    }

    private async Task<bool> SaveDocumentAsync(DocumentVm vm, bool saveAs)
    {
        FinalizePendingTool();
        var doc = vm.Document;
        string? path = doc.FilePath;
        IFileType? type = null;
        bool appendedExtension = false;

        if (saveAs || string.IsNullOrEmpty(path))
        {
            var writableTypes = FileTypeRegistry.All.Where(t => t.CanWrite).ToList();
            var choiceMap = new Dictionary<FilePickerFileType, IFileType>(writableTypes.Count);
            var choices = new List<FilePickerFileType>(writableTypes.Count);
            FilePickerFileType? suggestedChoice = null;
            var currentType = string.IsNullOrEmpty(path) ? null : FileTypeRegistry.ForExtension(path);

            foreach (var ft in writableTypes)
            {
                var choice = new FilePickerFileType(ft.Name)
                {
                    Patterns = ft.Extensions.Select(e => "*" + EnsureDot(e)).ToArray(),
                };
                choiceMap[choice] = ft;
                choices.Add(choice);
                if (currentType is not null && string.Equals(ft.Id, currentType.Id, StringComparison.OrdinalIgnoreCase))
                {
                    suggestedChoice = choice;
                }
            }
            suggestedChoice ??= choices.FirstOrDefault();

            IStorageFolder? startLocation = null;
            if (!string.IsNullOrEmpty(path) && Path.GetDirectoryName(path) is { Length: > 0 } dir)
            {
                startLocation = await StorageProvider.TryGetFolderFromPathAsync(dir);
            }

            string baseName = !string.IsNullOrEmpty(doc.Name) ? doc.Name : "Untitled";
            if (FileTypeRegistry.ForExtension(baseName) is not null)
            {
                baseName = Path.GetFileNameWithoutExtension(baseName);
            }

            var result = await StorageProvider.SaveFilePickerWithResultAsync(new FilePickerSaveOptions
            {
                Title = "Save As",
                SuggestedFileName = baseName,
                SuggestedStartLocation = startLocation,
                SuggestedFileType = suggestedChoice,
                FileTypeChoices = choices,
                ShowOverwritePrompt = true,
            });
            if (result is not { File: { } pickedFile }) return false;

            path = pickedFile.Path.LocalPath;
            var selectedType = result.SelectedFileType is not null && choiceMap.TryGetValue(result.SelectedFileType, out var mapped)
                ? mapped
                : null;
            (path, type, appendedExtension) = ResolveSaveTarget(path, selectedType);

            if (type is null && string.IsNullOrEmpty(Path.GetExtension(path)) && writableTypes.Count > 0)
            {
                var formatDialog = new SaveFormatDialog(writableTypes, currentType ?? writableTypes[0]);
                if (!await formatDialog.ShowDialog<bool>(this)) return false;
                type = formatDialog.SelectedType;
                if (type.Extensions.Count > 0)
                {
                    path += EnsureDot(type.Extensions[0]);
                    appendedExtension = true;
                }
            }
        }
        else
        {
            type = FileTypeRegistry.ForExtension(path);
        }

        if (type is null || !type.CanWrite)
        {
            ShowMessage("Save Image", $"This build cannot write {Path.GetExtension(path)} files.");
            return false;
        }
        if (appendedExtension && File.Exists(path))
        {
            var overwrite = new ConfirmDialog("Confirm Save As", $"{Path.GetFileName(path)} already exists.\nDo you want to replace it?", "Replace", "Cancel");
            if (!await overwrite.ShowDialog<bool>(this) || !overwrite.Result) return false;
        }
        if (type.Id != "bblx")
        {
            if (doc.LayerCount > 1)
            {
                var confirm = new ConfirmDialog("Flatten Image", "Saving to a flat image format will flatten all visible layers. Continue?", "Save", "Cancel");
                if (!await confirm.ShowDialog<bool>(this) || !confirm.Result) return false;
            }
        }
        var optionsDialog = new SaveOptionsDialog(type, doc);
        if (!await optionsDialog.ShowDialog<bool>(this)) return false;
        try
        {
            StatusMessage.Text = $"Saving {Path.GetFileName(path)}…";
            var options = optionsDialog.Options;
            await Task.Run(() => AtomicFile.Write(path, stream => type.Write(stream, doc, options)));
            bool sameName = string.Equals(doc.FilePath, path, StringComparison.Ordinal);
            doc.FilePath = path;
            if (!sameName || string.IsNullOrEmpty(doc.Name)) doc.Name = Path.GetFileNameWithoutExtension(path);
            doc.MarkSaved();
            App.SettingsService.AddRecent(path);
            BuildDynamicMenus();
            UpdateTab(vm);
            UpdateTitle();
            if (vm.RecoveryPath is { } recovery && File.Exists(recovery))
            {
                try { File.Delete(recovery); } catch (IOException) { }
                vm.RecoveryPath = null;
            }
            StatusMessage.Text = $"Saved {Path.GetFileName(path)}";
            return true;
        }
        catch (Exception ex)
        {
            ShowMessage("Save Image", $"Could not save the image:\n{ex.Message}");
            return false;
        }
    }

    public static (string Path, IFileType? Type, bool AppendedExtension) ResolveSaveTarget(string rawPath, IFileType? selectedType)
    {
        var ext = Path.GetExtension(rawPath);
        var extType = string.IsNullOrEmpty(ext) ? null : FileTypeRegistry.ForExtension(rawPath);
        if (extType is not null)
        {
            return (rawPath, extType, false);
        }
        if (selectedType is not null && selectedType.Extensions.Count > 0)
        {
            return (rawPath + EnsureDot(selectedType.Extensions[0]), selectedType, true);
        }
        return (rawPath, null, false);
    }

    private static string EnsureDot(string ext) => ext.StartsWith('.') ? ext : "." + ext;

    private async void Close_Click(object? sender, RoutedEventArgs e) => await CloseActiveAsync();

    private Task CloseActiveAsync()
        => _active is null ? Task.CompletedTask : CloseDocumentAsync(_active);

    private async Task CloseDocumentAsync(DocumentVm vm)
    {
        if (!await ConfirmClose(vm)) return;
        int index = _documents.IndexOf(vm);
        _documents.Remove(vm);
        var tab = _tabs.FirstOrDefault(t => t.Document == vm);
        if (tab is not null)
        {
            _tabs.Remove(tab);
            foreach (var child in TabStrip.Children.ToList())
            {
                if (child is Button b && ReferenceEquals(b.Tag, tab)) TabStrip.Children.Remove(b);
            }
        }
        bool wasActive = vm == _active;
        vm.Dispose();
        if (_documents.Count == 0)
        {
            _active = null;
            Canvas.SetDocument(null);
            LayerList.ItemsSource = null;
            HistoryList.ItemsSource = null;
            LayerCountBadge.Text = "0";
            UpdateTitle();
            return;
        }
        if (wasActive)
        {
            SetActiveDocument(_documents[Math.Clamp(index, 0, _documents.Count - 1)]);
        }
    }

    private async Task<bool> ConfirmClose(DocumentVm vm)
    {
        if (!vm.Document.IsDirty) return true;
        var dialog = new UnsavedChangesDialog(vm.Document.Name);
        await dialog.ShowDialog(this);
        return dialog.Choice switch
        {
            UnsavedChoice.Save => await SaveDocumentAsync(vm, saveAs: false),
            UnsavedChoice.DontSave => true,
            _ => false,
        };
    }

    private async void CloseAll_Click(object? sender, RoutedEventArgs e)
    {
        foreach (var vm in _documents.ToList())
        {
            if (!await ConfirmClose(vm)) return;
        }
        while (_documents.Count > 0)
        {
            var vm = _documents[0];
            _documents.RemoveAt(0);
            vm.Dispose();
        }
        _tabs.Clear();
        TabStrip.Children.Clear();
        _active = null;
        Canvas.SetDocument(null);
        LayerList.ItemsSource = null;
        HistoryList.ItemsSource = null;
        UpdateTitle();
    }

    private void Exit_Click(object? sender, RoutedEventArgs e) => Close();

    // ---------------------------------------------------------------- Edit

    private void Undo_Click(object? sender, RoutedEventArgs e)
    {
        if (_active is null) return;
        FlushPendingMove();
        if (_active.ActiveTool is { IsActive: true } and (ShapesTool or LineCurveTool or TextTool))
        {
            // The pending shape/line/text is the most recent edit: undo discards it rather than reaching past it.
            CancelCurrentTool();
            return;
        }
        if (!_active.History.Undo()) return;
        _active.Document.MarkDirty();
        _active.RefreshHistory();
        _active.RefreshLayerDetails();
        _active.RefreshThumbnails();
        Canvas.RecomposeAll();
        RefreshHistorySelection();
        UpdateStatus();
    }

    private void Redo_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        if (!_active.History.Redo()) return;
        _active.Document.MarkDirty();
        _active.RefreshHistory();
        _active.RefreshLayerDetails();
        _active.RefreshThumbnails();
        Canvas.RecomposeAll();
        RefreshHistorySelection();
        UpdateStatus();
    }

    private async void Cut_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var surface = ExtractSelection(_active, merged: false);
        if (surface is null) return;
        if (IsFullyTransparent(surface)) { surface.Dispose(); ReportNothingToCopy(); return; }
        try
        {
            var clipboard = Clipboard;
            if (clipboard is not null) await ClipboardService.SetImageAsync(clipboard, surface);
            EraseSelectionPixels(_active, HistoryNames.Cut);
        }
        finally { surface.Dispose(); }
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        using var surface = ExtractSelection(_active, merged: false);
        if (surface is null) return;
        if (IsFullyTransparent(surface)) { ReportNothingToCopy(); return; }
        var clipboard = Clipboard;
        if (clipboard is not null) await ClipboardService.SetImageAsync(clipboard, surface);
        StatusMessage.Text = "Copied selection to clipboard.";
    }

    private async void CopyFlattened_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        using var surface = ExtractSelection(_active, merged: true);
        if (surface is null) return;
        if (IsFullyTransparent(surface)) { ReportNothingToCopy(); return; }
        var clipboard = Clipboard;
        if (clipboard is not null) await ClipboardService.SetImageAsync(clipboard, surface);
        StatusMessage.Text = "Copied flattened selection to clipboard.";
    }

    private async void CopyOutline_Click(object? sender, RoutedEventArgs e)
    {
        if (_active is null) return;
        var selection = _active.Document.Selection;
        if (selection.IsEmpty) { StatusMessage.Text = "There is no selection to copy."; return; }
        var clipboard = Clipboard;
        if (clipboard is not null) await ClipboardService.SetTextAsync(clipboard, selection.ToOutlineText());
        StatusMessage.Text = "Selection outline copied. Use Edit › Paste Selection to reuse it.";
    }

    private async void Paste_Click(object? sender, RoutedEventArgs e) => await PasteAsync(newLayer: true);

    private async void PasteLayer_Click(object? sender, RoutedEventArgs e) => await PasteAsync(newLayer: true);

    private async void PasteImage_Click(object? sender, RoutedEventArgs e) => await PasteAsync(newImage: true);

    private async Task PasteAsync(bool newLayer = false, bool newImage = false)
    {
        FinalizePendingTool();
        var clipboard = Clipboard;
        if (clipboard is null) return;
        var surface = await ClipboardService.GetImageAsync(clipboard);
        if (surface is null)
        {
            StatusMessage.Text = "Clipboard does not contain an image.";
            return;
        }
        if (newImage || _active is null)
        {
            var pastedDoc = new Document(surface.Width, surface.Height, "Pasted Image");
            pastedDoc.Layers[0].ReplaceSurface(surface.Clone());
            pastedDoc.MarkDirty();
            AddLoadedDocument(pastedDoc);
            surface.Dispose();
            return;
        }
        var vm = _active;
        var doc = vm.Document;
        var before = DocumentState.Capture(doc);
        bool expanded = false;
        if (surface.Width > doc.Width || surface.Height > doc.Height)
        {
            // Offer to grow the canvas rather than silently cropping the pasted image.
            var ask = new ConfirmDialog("Paste",
                $"The image being pasted ({surface.Width} × {surface.Height}) is larger than the canvas ({doc.Width} × {doc.Height}).\n\nExpand the canvas to fit it?",
                "Expand Canvas", "Keep Canvas Size");
            await ask.ShowDialog<bool>(this);
            if (_active != vm) { surface.Dispose(); return; }
            if (ask.Result)
            {
                doc.ResizeCanvas(Math.Max(doc.Width, surface.Width), Math.Max(doc.Height, surface.Height), 0, 0, _secondary);
                expanded = true;
            }
        }
        var layer = new Layer(doc.Width, doc.Height, "Pasted Layer");
        doc.AddLayer(layer, doc.ActiveLayerIndex + 1);
        PushDocumentStateChange(HistoryNames.PasteLayer, before, vm);
        if (expanded) Canvas.ZoomToWindow();
        // Float the whole pasted image (centred, even if it overhangs the canvas) in Move Pixels, so it can be moved,
        // scaled and rotated without losing the parts that are temporarily off-canvas.
        ActivateTool("move-pixels");
        if (vm.ActiveTool is MovePixelsTool mover)
        {
            mover.BeginFloating(vm.Context, surface, (doc.Width - surface.Width) / 2, (doc.Height - surface.Height) / 2);
            Canvas.Overlay.Clear();
            mover.DrawOverlay(Canvas.Overlay);
            Canvas.RecomposeAll();
        }
        surface.Dispose();
        OnDocumentEdited(vm);
        StatusMessage.Text = "Pasted into a new layer. Drag to move, drag handles to resize (Shift keeps proportions), drag outside to rotate. Enter to finish.";
    }

    /// <summary>
    /// Edit › Paste Selection: combine a selection outline copied with Copy Selection Outline (in this or another
    /// image) with the current selection using the chosen mode. It changes the selection, never pixels.
    /// </summary>
    private async void PasteSelection_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null || sender is not MenuItem item) return;
        var clipboard = Clipboard;
        if (clipboard is null) return;
        var vm = _active;
        var doc = vm.Document;
        string? text = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(clipboard);
        if (!SelectionMask.TryParseOutlineText(text, doc.Width, doc.Height, out var pasted))
        {
            StatusMessage.Text = "The clipboard does not hold a selection outline. Use Edit › Copy Selection Outline first.";
            return;
        }
        var mode = Enum.TryParse<SelectionCombineMode>(item.Tag as string, out var m) ? m : SelectionCombineMode.Replace;
        if (_active != vm) return;
        ApplySelection(doc.Selection.Combine(pasted, mode), $"Paste Selection ({item.Header?.ToString()?.Replace("_", "")})");
        UpdateStatus();
        StatusMessage.Text = $"Pasted selection ({mode}).";
    }

    private static bool IsFullyTransparent(Surface surface)
    {
        foreach (var c in surface.Pixels)
            if (c.A != 0) return false;
        return true;
    }

    // A common slip: after magic-wanding the background and deleting it, the selection is still the (now empty)
    // background. Copying that would silently put a fully transparent image on the clipboard.
    private void ReportNothingToCopy()
        => StatusMessage.Text = "Nothing to copy: the selected area is fully transparent. Invert the selection (Ctrl+I) to select the remaining content.";

    private static Surface? ExtractSelection(DocumentVm vm, bool merged)
    {
        var doc = vm.Document;
        var selection = doc.Selection;
        var bounds = selection.IsEmpty ? doc.BoundsForSelectionOrAll()
            : selection.GetBounds();
        if (bounds.IsEmpty) return null;
        Surface source = merged ? doc.Flatten() : doc.ActiveLayer.Surface;
        try
        {
            var result = new Surface(bounds.Width, bounds.Height);
            for (int y = 0; y < bounds.Height; y++)
            {
                for (int x = 0; x < bounds.Width; x++)
                {
                    int sx = bounds.X + x, sy = bounds.Y + y;
                    byte cov = selection.IsEmpty ? (byte)255 : selection[sx, sy];
                    if (cov == 0) continue;
                    var c = source[sx, sy];
                    result[x, y] = new ColorBgra(c.B, c.G, c.R, (byte)(c.A * cov / 255));
                }
            }
            return result;
        }
        finally
        {
            if (merged) source.Dispose();
        }
    }

    private void SelectAll_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var mask = SelectionMask.FromRectangle(_active.Document.Width, _active.Document.Height,
            RectI.Bounds(_active.Document.Width, _active.Document.Height), SelectionRenderingQuality.Aliased);
        ApplySelection(mask, "Select All");
    }

    private void Deselect_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        ApplySelection(SelectionMask.EmptyFor(_active.Document.Width, _active.Document.Height), "Deselect");
    }

    private void InvertSelection_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        ApplySelection(_active.Document.Selection.Invert(), "Invert Selection");
    }

    private void ApplySelection(SelectionMask mask, string name)
    {
        if (_active is null) return;
        var doc = _active.Document;
        var before = doc.Selection.Clone();
        doc.SetSelection(mask);
        var after = mask.Clone();
        _active.History.Push(new DelegateHistoryCommand(name, () => doc.SetSelection(before), () => doc.SetSelection(after)));
        _active.RefreshHistory();
        Canvas.RecomposeAll();
        UpdateStatus();
    }

    private void EraseSelection_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        EraseSelectionPixels(_active, HistoryNames.EraseSelection);
    }

    private void EraseSelectionPixels(DocumentVm vm, string name)
    {
        var layer = vm.Document.ActiveLayer;
        var before = layer.Surface.Clone();
        var selection = vm.Document.Selection;
        var bounds = selection.IsEmpty ? layer.Surface.Bounds : selection.GetBounds();
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                byte cov = selection.IsEmpty ? (byte)255 : selection[x, y];
                if (cov == 0) continue;
                var c = layer.Surface[x, y];
                layer.Surface[x, y] = c.WithAlpha((byte)(c.A * (255 - cov) / 255));
            }
        }
        var command = new LayerSnapshotCommand(name, layer, before);
        command.Commit();
        vm.History.Push(command);
        vm.Document.MarkDirty();
        Canvas.RecomposeAll();
        RefreshAfterPixelCommand(vm);
    }

    /// <summary>
    /// What a whole-layer pixel command (Erase or Fill Selection) owes the UI besides the canvas: the history list,
    /// the layer thumbnail (it stayed white after erasing the Background, so the Layers panel looked unchanged) and
    /// the tab's unsaved-changes mark.
    /// </summary>
    private void RefreshAfterPixelCommand(DocumentVm vm)
    {
        vm.RefreshLayerDetails();
        vm.RefreshHistory();
        UpdateTab(vm);
        UpdateTitle();
        UpdateStatus();
        ScheduleThumbnails();
    }

    private void FillSelection_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var vm = _active;
        var layer = vm.Document.ActiveLayer;
        var before = layer.Surface.Clone();
        var selection = vm.Document.Selection;
        var bounds = selection.IsEmpty ? layer.Surface.Bounds : selection.GetBounds();
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                byte cov = selection.IsEmpty ? (byte)255 : selection[x, y];
                if (cov == 0) continue;
                // Edit › Fill Selection (Backspace) fills with the primary colour.
                layer.Surface[x, y] = BlendOps.BlendWithCoverage(layer.Surface[x, y], _primary, LayerBlendMode.Normal, 255, cov);
            }
        }
        var command = new LayerSnapshotCommand(HistoryNames.FillSelection, layer, before);
        command.Commit();
        vm.History.Push(command);
        vm.Document.MarkDirty();
        Canvas.RecomposeAll();
        RefreshAfterPixelCommand(vm);
    }

    private void CropToSelection_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var bounds = doc.Selection.GetBounds();
        if (bounds.IsEmpty)
        {
            StatusMessage.Text = "Crop requires a selection.";
            return;
        }
        var before = DocumentState.Capture(doc);
        var selection = doc.Selection;
        for (int i = 0; i < doc.LayerCount; i++)
        {
            var layer = doc.Layers[i];
            var cropped = ImageOps.Crop(layer.Surface, bounds);
            // A non-rectangular selection keeps only what it covers: pixels outside it become transparent
            // (partially, along anti-aliased edges).
            for (int y = 0; y < cropped.Height; y++)
            {
                for (int x = 0; x < cropped.Width; x++)
                {
                    byte cov = selection[bounds.X + x, bounds.Y + y];
                    if (cov == 255) continue;
                    var c = cropped[x, y];
                    cropped[x, y] = c.WithAlpha((byte)(c.A * cov / 255));
                }
            }
            layer.ReplaceSurface(cropped);
        }
        doc.SetSize(bounds.Width, bounds.Height);
        doc.SetSelection(SelectionMask.EmptyFor(doc.Width, doc.Height));
        PushDocumentStateChange(HistoryNames.Crop, before, _active);
        Canvas.ZoomToWindow();
        UpdateStatus();
    }

    private async void ImportLayer_Click(object? sender, RoutedEventArgs e)
    {
        if (_active is null) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Layer From File",
            AllowMultiple = false,
            FileTypeFilter = PickerTypes(),
        });
        if (files.Count == 0) return;
        await ImportPathAsLayerAsync(files[0].Path.LocalPath);
    }

    private async Task ImportPathAsLayerAsync(string path)
    {
        FinalizePendingTool();
        if (_active is null) return;
        try
        {
            var loaded = await Task.Run(() => ImageIO.Load(path));
            var doc = _active.Document;
            var before = DocumentState.Capture(doc);
            var layer = new Layer(doc.Width, doc.Height, Path.GetFileNameWithoutExtension(path));
            layer.Surface.CopyFrom(loaded.Document.Layers[0].Surface);
            doc.AddLayer(layer, doc.ActiveLayerIndex + 1);
            loaded.Document.Dispose();
            PushDocumentStateChange(HistoryNames.ImportLayer, before, _active);
            StatusMessage.Text = $"Imported {Path.GetFileName(path)} as a layer.";
        }
        catch (Exception ex)
        {
            ShowMessage("Import Layer", $"Could not import the image:\n{ex.Message}");
        }
    }

    // ---------------------------------------------------------------- Image

    private async void Resize_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var dialog = new ResizeDialog(doc.Width, doc.Height, SettingsMapper.ParseResampling(App.Settings.DefaultResampling));
        if (!await dialog.ShowDialog<bool>(this)) return;
        int w = dialog.NewWidth, h = dialog.NewHeight;
        if (w == doc.Width && h == doc.Height) return;
        var before = DocumentState.Capture(doc);
        for (int i = 0; i < doc.LayerCount; i++)
        {
            var layer = doc.Layers[i];
            layer.ReplaceSurface(Resampler.Resample(layer.Surface, w, h, dialog.Algorithm, dialog.GammaCorrect));
        }
        doc.SetSize(w, h);
        doc.SetSelection(SelectionMask.EmptyFor(w, h));
        PushDocumentStateChange(HistoryNames.Resize, before, _active);
        Canvas.ZoomToWindow();
        UpdateStatus();
    }

    private async void CanvasSize_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var dialog = new CanvasSizeDialog(doc.Width, doc.Height);
        if (!await dialog.ShowDialog<bool>(this)) return;
        int w = dialog.NewWidth, h = dialog.NewHeight;
        if (w == doc.Width && h == doc.Height) return;
        int anchor = dialog.AnchorIndex;
        int ax = anchor % 3, ay = anchor / 3;
        int offsetX = ax switch { 0 => 0, 1 => (w - doc.Width) / 2, _ => w - doc.Width };
        int offsetY = ay switch { 0 => 0, 1 => (h - doc.Height) / 2, _ => h - doc.Height };
        ColorBgra fill = dialog.FillIndex switch { 0 => ColorBgra.White, 1 => ColorBgra.Transparent, _ => _secondary };
        var before = DocumentState.Capture(doc);
        doc.ResizeCanvas(w, h, offsetX, offsetY, fill);
        PushDocumentStateChange(HistoryNames.CanvasSize, before, _active);
        Canvas.ZoomToWindow();
        UpdateStatus();
    }

    private void FlipImageH_Click(object? sender, RoutedEventArgs e) => TransformAllLayers(HistoryNames.FlipHorizontal, ImageOps.FlipHorizontal);

    private void FlipImageV_Click(object? sender, RoutedEventArgs e) => TransformAllLayers(HistoryNames.FlipVertical, ImageOps.FlipVertical);

    private void RotateImageCw_Click(object? sender, RoutedEventArgs e) => RotateDocument(clockwise: true);

    private void RotateImageCcw_Click(object? sender, RoutedEventArgs e) => RotateDocument(clockwise: false);

    private void RotateImage180_Click(object? sender, RoutedEventArgs e) => TransformAllLayers(HistoryNames.Rotate180, ImageOps.Rotate180);

    private void TransformAllLayers(string name, Func<Surface, Surface> transform)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var before = DocumentState.Capture(doc);
        foreach (var layer in doc.Layers)
        {
            layer.ReplaceSurface(transform(layer.Surface));
            layer.IsDirty = true;
        }
        PushDocumentStateChange(name, before, _active);
        Canvas.RecomposeAll();
        UpdateStatus();
    }

    private void RotateDocument(bool clockwise)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var before = DocumentState.Capture(doc);
        int w = doc.Width, h = doc.Height;
        foreach (var layer in doc.Layers)
        {
            layer.ReplaceSurface(ImageOps.Rotate90(layer.Surface, clockwise));
            layer.IsDirty = true;
        }
        doc.SetSize(h, w);
        doc.SetSelection(SelectionMask.EmptyFor(doc.Width, doc.Height));
        PushDocumentStateChange(clockwise ? HistoryNames.Rotate90Cw : HistoryNames.Rotate90Ccw, before, _active);
        Canvas.ZoomToWindow();
        UpdateStatus();
    }

    private void Flatten_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var before = DocumentState.Capture(doc);
        using var flat = doc.Flatten();
        var layer = new Layer(flat.Clone(), "Flattened") { IsBackground = true };
        doc.ReplaceLayers(new[] { layer });
        doc.ActiveLayerIndex = 0;
        PushDocumentStateChange(HistoryNames.Flatten, before, _active);
        Canvas.RecomposeAll();
        UpdateStatus();
    }

    // ---------------------------------------------------------------- View

    private void ZoomIn_Click(object? sender, RoutedEventArgs e) => Canvas.SetZoom(Canvas.Zoom * 1.25);

    private void ZoomOut_Click(object? sender, RoutedEventArgs e) => Canvas.SetZoom(Canvas.Zoom / 1.25);

    private void ZoomWindow_Click(object? sender, RoutedEventArgs e) => Canvas.ZoomToWindow();

    private void ZoomSelection_Click(object? sender, RoutedEventArgs e) => Canvas.ZoomToSelection();

    private void ActualSize_Click(object? sender, RoutedEventArgs e) => Canvas.SetZoom(1.0);

    private void PixelGrid_Click(object? sender, RoutedEventArgs e)
    {
        Canvas.ShowPixelGrid = PixelGridMenu.IsChecked;
        App.Settings.ShowPixelGrid = PixelGridMenu.IsChecked;
        App.SettingsService.Save(App.Settings);
        Canvas.InvalidateVisual();
    }

    private void Rulers_Click(object? sender, RoutedEventArgs e)
    {
        bool visible = RulersMenu.IsChecked;
        App.Settings.ShowRulers = visible;
        RulerCornerHost.IsVisible = visible;
        HRulerHost.IsVisible = visible;
        VRulerHost.IsVisible = visible;
        App.SettingsService.Save(App.Settings);
    }

    private void FullScreen_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
    }

    private void NextImage_Click(object? sender, RoutedEventArgs e)
    {
        if (_documents.Count < 2 || _active is null) return;
        int index = (_documents.IndexOf(_active) + 1) % _documents.Count;
        SetActiveDocument(_documents[index]);
    }

    private void PreviousImage_Click(object? sender, RoutedEventArgs e)
    {
        if (_documents.Count < 2 || _active is null) return;
        int index = (_documents.IndexOf(_active) - 1 + _documents.Count) % _documents.Count;
        SetActiveDocument(_documents[index]);
    }

    // ---------------------------------------------------------------- Help / settings

    private async void Settings_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new SettingsDialog();
        if (!await dialog.ShowDialog<bool>(this)) return;
        dialog.Apply();
        var unit = SettingsMapper.ParseUnit(App.Settings.Units);
        foreach (var doc in _documents) doc.Document.Unit = unit;
        Canvas.ShowPixelGrid = App.Settings.ShowPixelGrid;
        PixelGridMenu.IsChecked = App.Settings.ShowPixelGrid;
        RulersMenu.IsChecked = App.Settings.ShowRulers;
        RulerCornerHost.IsVisible = App.Settings.ShowRulers;
        HRulerHost.IsVisible = App.Settings.ShowRulers;
        VRulerHost.IsVisible = App.Settings.ShowRulers;
        Canvas.SetCheckerboard(App.Settings.CheckerboardBrightness);
        Canvas.AnchorTopLeft = SettingsMapper.IsTopLeft(App.Settings.CanvasPosition);
        Canvas.ApplyPlacement();
        Canvas.RecomposeAll();
        UpdateStatus();
        BuildDynamicMenus();
    }

    private async void About_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new AboutDialog(typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.2.10");
        await dialog.ShowDialog(this);
    }

    private void Documentation_Click(object? sender, RoutedEventArgs e)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "docs", "FEATURES.md");
        if (!File.Exists(path))
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "FEATURES.md"))) dir = dir.Parent;
            if (dir is not null) path = Path.Combine(dir.FullName, "docs", "FEATURES.md");
        }
        if (File.Exists(path))
        {
            try { Process.Start(new ProcessStartInfo("xdg-open", path) { UseShellExecute = false }); return; }
            catch (Exception) { }
        }
        ShowMessage("Documentation", "docs/FEATURES.md and docs/ARCHITECTURE.md are included with the source distribution.");
    }

    private async void Plugins_Click(object? sender, RoutedEventArgs e)
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine($"Loaded plugins: {_plugins.Plugins.Count}");
        foreach (var plugin in _plugins.Plugins) text.AppendLine($"• {plugin.Name} {plugin.Version} ({plugin.Author})");
        if (_plugins.Errors.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Errors:");
            foreach (var error in _plugins.Errors) text.AppendLine($"• {Path.GetFileName(error.Path)}: {error.Message}");
        }
        text.AppendLine();
        text.AppendLine("Plugin folders:");
        text.AppendLine(App.SettingsService.PluginEffectDirectory);
        text.AppendLine(App.SettingsService.PluginFileTypeDirectory);
        var dialog = new ConfirmDialog("Plugins", text.ToString(), "OK", "Close");
        await dialog.ShowDialog(this);
    }

    private async void ShowMessage(string title, string message)
    {
        var dialog = new ConfirmDialog(title, message, "OK", "Close");
        await dialog.ShowDialog(this);
    }
}

internal static class DocumentSelectionExtensions
{
    public static RectI BoundsForSelectionOrAll(this Document document)
    {
        var bounds = document.Selection.GetBounds();
        return bounds.IsEmpty ? RectI.Bounds(document.Width, document.Height) : bounds;
    }
}
