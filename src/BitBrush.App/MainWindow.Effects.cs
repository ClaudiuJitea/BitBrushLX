using Avalonia;
using Avalonia.Interactivity;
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
        if (_active is null) return;

        var vm = _active;
        // Effects that default to the palette colours (Outline Object, Gradient Bars…) read them here.
        EffectEnvironment.PrimaryColor = vm.Context.PrimaryColor;
        EffectEnvironment.SecondaryColor = vm.Context.SecondaryColor;
        var doc = vm.Document;
        var selection = doc.Selection.IsEmpty ? null : doc.Selection.Clone();
        var context = await CreateEffectContextAsync(effect, doc, selection);

        // Like Paint.NET, an effect with nothing to configure runs immediately: a dialog would only show
        // a preview and an Apply button. Repeat (Ctrl+F) and undo work as for any other effect.
        if (effect.Properties.Count == 0 && effect is not CurvesEffect)
        {
            var immediateConfig = EffectRegistry.CreateConfig(effect);
            _lastEffect = effect;
            _lastConfig = new EffectConfig(immediateConfig);
            BuildDynamicMenus();
            await ApplyEffectAsync(effect, immediateConfig, context);
            return;
        }

        var layer = doc.ActiveLayer;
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
            if (_active != vm || !ReferenceEquals(doc.ActiveLayer, layer)) return;
            var damage = previewed.Union(region);
            layer.Surface.CopyPixelsFrom(result ?? original, damage);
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
        if (_active is null || _lastEffect is null || _lastConfig is null) return;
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
                Visible = l.Visible,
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
            using var document = ImageIO.Load(path).Document;
            return document.Flatten();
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
        var layer = vm.Document.ActiveLayer;
        var selection = vm.Document.Selection.IsEmpty ? null : vm.Document.Selection;
        context ??= await CreateEffectContextAsync(effect, vm.Document, selection?.Clone());
        selection = EffectRenderer.ClipFor(effect, selection);
        var progressDialog = new ProgressDialog(effect.Name, $"Rendering {effect.Name}…");
        progressDialog.Show(this);
        try
        {
            var progress = new Progress<double>(progressDialog.Report);
            var source = layer.Surface;
            var result = await Task.Run(() =>
            {
                using var rendered = EffectRenderer.Render(effect, source, config, selection?.GetBounds(), progressDialog.Token, progress, context);
                var full = source.Clone();
                EffectRenderer.ApplyMasked(full, rendered, selection);
                return full;
            }, progressDialog.Token);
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
            if (progressDialog.IsVisible) progressDialog.Close();
        }
    }

    /// <summary>Swap a rendered layer result in as one history step.</summary>
    private void CommitEffectResult(DocumentVm vm, Layer layer, string name, Surface result)
    {
        var before = layer.Surface.Clone();
        layer.ReplaceSurface(result);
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
