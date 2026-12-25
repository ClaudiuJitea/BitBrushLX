using Avalonia.Interactivity;
using BitBrush.App.Dialogs;
using BitBrush.App.Services;
using BitBrush.Core;
using BitBrush.History;
using BitBrush.Tools;

namespace BitBrush.App;

/// <summary>Layer masks, locked transparency and text layers.</summary>
public sealed partial class MainWindow
{
    /// <summary>A change of the active layer that undo takes back as a whole.</summary>
    private void ChangeActiveLayer(string name, Action<Document, Layer> change)
    {
        FinalizePendingTool();
        if (_active is not { } vm) return;
        var before = DocumentState.Capture(vm.Document);
        change(vm.Document, vm.Document.ActiveLayer);
        PushDocumentStateChange(name, before, vm);
    }

    private bool HasMask()
    {
        if (RefuseFolder()) return false;
        if (_active?.Document.ActiveLayer.Mask is not null) return true;
        StatusMessage.Text = "The layer has no mask. Add one with Layers > Layer Mask.";
        return false;
    }

    /// <summary>The button of the Layers panel: a mask from the selection if there is one, else one that shows everything.</summary>
    private void AddMask_Click(object? sender, RoutedEventArgs e)
    {
        if (_active is null || RefuseFolder()) return;
        if (_active.Document.ActiveLayer.Mask is not null) { SetEditMask(!_active.Document.ActiveLayer.EditMask); return; }
        if (_active.Document.Selection.IsEmpty) AddMaskShowAll_Click(sender, e); else AddMaskFromSelection_Click(sender, e);
    }

    private void AddMaskShowAll_Click(object? sender, RoutedEventArgs e) => AddMask((_, _) => ColorBgra.White);

    private void AddMaskHideAll_Click(object? sender, RoutedEventArgs e) => AddMask((_, _) => ColorBgra.Black);

    private void AddMaskFromSelection_Click(object? sender, RoutedEventArgs e)
    {
        if (_active is null) return;
        FinalizePendingTool();
        var selection = _active.Document.Selection;
        if (selection.IsEmpty) { StatusMessage.Text = "Select something first: the mask will show what is selected."; return; }
        AddMask((x, y) => new ColorBgra(selection[x, y], selection[x, y], selection[x, y], 255), deselect: true);
    }

    private void AddMask(Func<int, int, ColorBgra> shade, bool deselect = false)
    {
        if (_active is null || RefuseFolder()) return;
        if (_active.Document.ActiveLayer.Mask is not null) { StatusMessage.Text = "The layer already has a mask."; return; }
        ChangeActiveLayer("Add Layer Mask", (document, layer) =>
        {
            var mask = new Layer(document.Width, document.Height, "Mask");
            for (int y = 0; y < document.Height; y++)
                for (int x = 0; x < document.Width; x++) mask.Surface[x, y] = shade(x, y);
            layer.Mask = mask;
            layer.EditMask = true;
            if (deselect) document.SetSelection(SelectionMask.EmptyFor(document.Width, document.Height));
        });
        ReportEditTarget();
    }

    private void DeleteMask_Click(object? sender, RoutedEventArgs e)
    {
        if (!HasMask()) return;
        ChangeActiveLayer("Delete Layer Mask", (_, layer) => (layer.Mask, layer.EditMask) = (null, false));
    }

    private void ApplyMask_Click(object? sender, RoutedEventArgs e)
    {
        if (!HasMask()) return;
        ChangeActiveLayer("Apply Layer Mask", (_, layer) =>
        {
            layer.ReplaceSurface(layer.Bake(withOpacity: false));
            (layer.Mask, layer.EditMask, layer.Text) = (null, false, null);
        });
    }

    private void InvertMask_Click(object? sender, RoutedEventArgs e)
    {
        if (!HasMask()) return;
        ChangeActiveLayer("Invert Layer Mask", (_, layer) =>
        {
            var source = layer.Mask!.Surface;
            var inverted = new Surface(source.Width, source.Height);
            for (int i = 0; i < source.Pixels.Length; i++)
            {
                byte v = (byte)(255 - Layer.MaskValue(source.Pixels[i]));
                inverted.Pixels[i] = new ColorBgra(v, v, v, 255);
            }
            layer.Mask.ReplaceSurface(inverted);
        });
    }

    private void EditMask_Click(object? sender, RoutedEventArgs e)
    {
        if (HasMask()) SetEditMask(!_active!.Document.ActiveLayer.EditMask);
    }

    /// <summary>Choose whether tools and effects change the picture of the active layer or its mask.</summary>
    private void SetEditMask(bool mask)
    {
        if (_active is not { } vm || vm.Document.ActiveLayer is not { Mask: not null } layer || layer.EditMask == mask) return;
        FinalizePendingTool();
        layer.EditMask = mask;
        vm.RefreshLayerDetails();
        ReportEditTarget();
    }

    private void ReportEditTarget()
    {
        if (_active?.Document.ActiveLayer is not { } layer) return;
        StatusMessage.Text = layer.EditTarget == layer
            ? $"Painting on \"{layer.Name}\" itself."
            : $"Painting on the mask of \"{layer.Name}\": black hides, white shows, gray is in between.";
    }

    private void LockTransparency_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null || RefuseFolder()) return;
        var layer = _active.Document.ActiveLayer;
        ChangeLayer(_active, layer, "Transparency Lock", LayerValues.Of(layer) with { Locked = !layer.LockTransparency });
        StatusMessage.Text = layer.LockTransparency
            ? $"The transparency of \"{layer.Name}\" is locked: painting only changes what is already there."
            : $"The transparency of \"{layer.Name}\" can be changed again.";
    }

    private void RasterizeText_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null || RefuseFolder()) return;
        if (_active.Document.ActiveLayer.Text is null) { StatusMessage.Text = "The active layer is not a text layer."; return; }
        ChangeActiveLayer("Turn Text into Pixels", (_, layer) => layer.Text = null);
    }

    /// <summary>What a press with a tool is about to do that may not be expected; null for nothing special.</summary>
    private static string? WarningFor(ITool tool, Document document)
    {
        var layer = document.ActiveLayer;
        bool paints = tool is StrokeToolBase and not TextTool;
        if (!paints && tool is not (TextTool or MovePixelsTool)) return null;
        if (!layer.IsShown) return $"\"{layer.Name}\" is {(layer.Visible ? "in a hidden folder" : "hidden")}: changes to it will not be visible.";
        if (paints && layer.EditTarget != layer) return $"This changes the mask of \"{layer.Name}\". Click its picture in the Layers panel to change the layer itself.";
        if (paints && layer.EditTarget == layer && layer.Text is not null) return $"\"{layer.Name}\" was text and is pixels now. Undo makes it text again.";
        if (tool is EraserTool && layer.EditTarget == layer && layer.LockTransparency) return $"The transparency of \"{layer.Name}\" is locked, so nothing can be erased.";
        return null;
    }

    // ---- Unexpected errors ----

    private readonly Queue<DateTime> _recentErrors = new();
    private bool _errorShown;

    /// <summary>
    /// An error that no command expected. The images are saved for recovery and the app goes on, as the error usually
    /// concerns one command only; false when errors keep coming, and the app had better stop.
    /// </summary>
    internal bool HandleUnexpectedError(Exception error)
    {
        CrashLog.Write(error, "While the app was running");
        var now = DateTime.UtcNow;
        _recentErrors.Enqueue(now);
        while (now - _recentErrors.Peek() > TimeSpan.FromSeconds(10)) _recentErrors.Dequeue();
        bool saved = SaveForRecovery();
        if (_recentErrors.Count > 5) return false;
        SetBusy(false);
        if (!_errorShown) ShowUnexpectedError(error, saved);
        return true;
    }

    private async void ShowUnexpectedError(Exception error, bool saved)
    {
        _errorShown = true;
        try
        {
            var dialog = new ConfirmDialog("Something Went Wrong",
                $"The last action failed because of an error in BitBrushLX:\n{error.Message}\n\n"
                + (saved ? "A copy of your unsaved images was stored, in case the app has to be closed. " : "")
                + $"The details are in\n{CrashLog.FilePath}", "Show Log", "Continue", preferNo: true);
            await dialog.ShowDialog(this);
            if (dialog.Result) OpenExternally(CrashLog.FilePath);
        }
        catch (Exception e)
        {
            CrashLog.Write(e, "While an error was being shown");
        }
        finally
        {
            _errorShown = false;
        }
    }

    /// <summary>Write every image with unsaved changes to the recovery folder now.</summary>
    private bool SaveForRecovery()
    {
        bool any = false;
        foreach (var vm in _documents.Where(d => d.Document.IsDirty))
        {
            try
            {
                Directory.CreateDirectory(App.SettingsService.RecoveryDirectory);
                IO.AtomicFile.Write(vm.RecoveryPath ??= NewRecoveryPath(vm.Document), stream => new IO.BblxFileType().Write(stream, vm.Document, new IO.SaveOptions()));
                vm.AutosavedVersion = vm.Document.Version;
                any = true;
            }
            catch (Exception e)
            {
                CrashLog.Write(e, "While an image was being saved for recovery");
            }
        }
        return any;
    }

    private void ErrorLog_Click(object? sender, RoutedEventArgs e)
    {
        if (File.Exists(CrashLog.FilePath)) OpenExternally(CrashLog.FilePath);
        else StatusMessage.Text = "No errors have been recorded.";
    }
}
