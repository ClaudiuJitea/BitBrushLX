using Avalonia.Controls;
using BitBrush.App.Dialogs;
using BitBrush.App.Services;
using BitBrush.Core;
using BitBrush.History;
using BitBrush.Imaging;
using BitBrush.IO;

namespace BitBrush.App;

public sealed partial class MainWindow
{
    private IEffect? _lastEffect;
    private EffectConfig? _lastConfig;

    /// <summary>True while an effect dialog is pushing unapplied preview pixels into a layer.</summary>
    private bool _effectPreviewActive;

    private async Task ShowEffectAsync(IEffect effect)
    {
        FinalizePendingTool();
        if (_active is null || RefuseFolder()) return;

        var vm = _active;
        // Effects that default to the palette colours (Outline Object, Gradient Bars…) read them here.
        EffectEnvironment.PrimaryColor = vm.Context.PrimaryColor;
        EffectEnvironment.SecondaryColor = vm.Context.SecondaryColor;
        var doc = vm.Document;
        var selection = doc.Selection.IsEmpty ? null : doc.Selection.Clone();
        var context = await CreateEffectContextAsync(effect, doc, selection);

        // Like Paint.NET, an effect with nothing to configure runs immediately: a dialog would only show
        // a preview and an Apply button. Repeat (Ctrl+F) and undo work as for any other effect.
        if (effect.Properties.Count == 0)
        {
            var immediateConfig = EffectRegistry.CreateConfig(effect);
            _lastEffect = effect;
            _lastConfig = new EffectConfig(immediateConfig);
            BuildDynamicMenus();
            await ApplyEffectAsync(effect, immediateConfig, context);
            return;
        }

        var layer = doc.EditTarget;
        // The layer's own surface is used for the on-canvas preview, so the effect works from a private copy.
        var original = layer.Surface.Clone();
        var previewed = RectI.Empty;

        // Interactive tools (Liquify and friends) are painted on a canvas instead of configured by
        // sliders, so they get their own dialog and produce their final image directly.
        if (effect is IInteractiveEffect interactive)
        {
            var toolDialog = new InteractiveEffectDialog(interactive, original, selection);
            bool toolOk = await toolDialog.ShowDialog<bool>(this);
            var warped = toolOk ? toolDialog.TakeResult() : null;
            original.Dispose();
            if (!toolOk || warped is null)
            {
                StatusMessage.Text = $"{effect.Name} cancelled.";
                return;
            }
            if (selection is not null)
            {
                var masked = new Surface(layer.Surface.Width, layer.Surface.Height);
                masked.CopyFrom(layer.Surface);
                EffectRenderer.ApplyMasked(masked, warped, selection);
                warped.Dispose();
                warped = masked;
            }
            // There is no pointer stroke to replay, so do not offer "Repeat last effect".
            _lastEffect = null;
            _lastConfig = null;
            BuildDynamicMenus();
            CommitEffectResult(vm, layer, effect.Name, warped);
            return;
        }

        void ShowOnCanvas(Surface? result, RectI region)
        {
            if (_active != vm || !ReferenceEquals(doc.EditTarget, layer)) return;
            var damage = previewed.Union(region);
            layer.Surface.CopyPixelsFrom(result ?? original, damage);
            if (layer.LockTransparency) layer.Surface.RestoreAlpha(original, damage);
            previewed = result is null ? RectI.Empty : region;
            Canvas.Recompose(damage);
        }

        var dialog = new EffectDialog(effect, new EffectPreviewContext
        {
            Original = original,
            Selection = selection,
            Layers = doc.Layers.ToList(),
            ActiveIndex = doc.ActiveLayerIndex,
            Clipboard = context.Clipboard,
            LoadImage = context.LoadImage,
            ShowOnCanvas = ShowOnCanvas,
        });

        bool ok;
        Surface? finalResult;
        _effectPreviewActive = true;
        try
        {
            ok = await dialog.ShowDialog<bool>(this);
            finalResult = ok ? dialog.TakeFinalResult() : null;
        }
        finally
        {
            // Always put the real pixels back before anything else sees the layer (history, autosave, apply).
            if (!previewed.IsEmpty)
            {
                layer.Surface.CopyPixelsFrom(original, previewed);
                Canvas.Recompose(previewed);
            }
            _effectPreviewActive = false;
        }

        if (!ok)
        {
            original.Dispose();
            StatusMessage.Text = $"{effect.Name} cancelled.";
            return;
        }
        var config = new EffectConfig(dialog.Config);
        _lastEffect = effect;
        _lastConfig = new EffectConfig(config);
        BuildDynamicMenus();
        original.Dispose();
        if (finalResult is not null)
        {
            // The live preview already rendered these exact settings at full resolution: commit it directly.
            CommitEffectResult(vm, layer, effect.Name, finalResult);
            return;
        }
        await ApplyEffectAsync(effect, config, context);
    }

    private async Task RepeatLastEffectAsync()
    {
        FinalizePendingTool();
        if (_active is null || _lastEffect is null || _lastConfig is null || RefuseFolder()) return;
        var doc = _active.Document;
        var selection = doc.Selection.IsEmpty ? null : doc.Selection.Clone();
        var context = await CreateEffectContextAsync(_lastEffect, doc, selection);
        await ApplyEffectAsync(_lastEffect, new EffectConfig(_lastConfig), context);
    }

    /// <summary>Compose the document context an effect can use; the clipboard is read on the UI thread only when needed.</summary>
    private async Task<EffectContext> CreateEffectContextAsync(IEffect effect, Document doc, SelectionMask? selection)
    {
        Surface? clipboard = null;
        if (effect is IClipboardAwareEffect && Clipboard is { } clipboardHandle)
        {
            try { clipboard = await ClipboardService.GetImageAsync(clipboardHandle); }
            catch { clipboard = null; }
        }
        return new EffectContext
        {
            Layers = doc.Layers.Select(l => new EffectLayerSource
            {
                Name = l.Name,
                Surface = l.Surface,
                Visible = l.IsShown,
                Opacity = l.Opacity,
                BlendMode = l.BlendMode,
            }).ToArray(),
            ActiveLayerIndex = doc.ActiveLayerIndex,
            Selection = selection,
            Clipboard = clipboard,
            LoadImage = LoadEffectImage,
        };
    }

    private static Surface? LoadEffectImage(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            return ImageIO.LoadPicture(path);
        }
        catch
        {
            return null;
        }
    }

    private async Task ApplyEffectAsync(IEffect effect, EffectConfig config, EffectContext? context = null)
    {
        if (_active is null) return;
        var vm = _active;
        var layer = vm.Document.EditTarget;
        var selection = vm.Document.Selection.IsEmpty ? null : vm.Document.Selection;
        context ??= await CreateEffectContextAsync(effect, vm.Document, selection?.Clone());
        selection = EffectRenderer.ClipFor(effect, selection);
        var progressDialog = new ProgressDialog(effect.Name, $"Rendering {effect.Name}…");
        SetBusy(true);
        try
        {
            var progress = new Progress<double>(progressDialog.Report);
            var source = layer.Surface;
            var rendering = Task.Run(() =>
            {
                using var rendered = EffectRenderer.Render(effect, source, config, selection?.GetBounds(), progressDialog.Token, progress, context);
                var full = source.Clone();
                EffectRenderer.ApplyMasked(full, rendered, selection);
                return full;
            }, progressDialog.Token);
            // Most effects are done at once; a window that only flashes up would be a nuisance.
            if (await Task.WhenAny(rendering, Task.Delay(200)) != rendering) _ = progressDialog.ShowDialog(this);
            var result = await rendering;
            if (progressDialog.Token.IsCancellationRequested)
            {
                result.Dispose();
                return;
            }
            CommitEffectResult(vm, layer, effect.Name, result);
        }
        catch (OperationCanceledException)
        {
            StatusMessage.Text = $"{effect.Name} cancelled.";
        }
        catch (Exception ex)
        {
            ShowMessage(effect.Name, $"The effect could not be applied:\n{ex.Message}");
        }
        finally
        {
            SetBusy(false);
            if (progressDialog.IsVisible) progressDialog.Close();
        }
    }

    /// <summary>Swap a rendered layer result in as one history step.</summary>
    /// <summary>
    /// While pixels are computed in the background nothing may edit the image, or that edit would be overwritten by
    /// the result. Input is ignored rather than the window disabled, which would gray it out for a moment.
    /// </summary>
    private void SetBusy(bool busy)
    {
        _busy = busy;
        if (Content is Control content) content.IsHitTestVisible = !busy;
    }

    private bool _busy;

    private void CommitEffectResult(DocumentVm vm, Layer layer, string name, Surface result)
    {
        // Written into the layer's own surface: structural history steps refer to that surface (see DocumentState).
        var before = layer.Surface.Clone();
        layer.Surface.CopyPixelsFrom(result);
        if (layer.LockTransparency) layer.Surface.RestoreAlpha(before, before.Bounds);
        result.Dispose();
        layer.IsDirty = true;
        var command = new LayerSnapshotCommand(name, layer, before);
        command.Commit();
        vm.History.Push(command);
        vm.Document.MarkDirty();
        Canvas.RecomposeAll();
        vm.RefreshHistory();
        vm.RefreshThumbnails();
        UpdateStatus();
        StatusMessage.Text = $"{name} applied.";
    }
}
