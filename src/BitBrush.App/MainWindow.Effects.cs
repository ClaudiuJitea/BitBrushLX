using Avalonia;
using Avalonia.Interactivity;
using BitBrush.App.Dialogs;
using BitBrush.Core;
using BitBrush.History;
using BitBrush.Imaging;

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
        var layer = doc.ActiveLayer;
        var selection = doc.Selection.IsEmpty ? null : doc.Selection.Clone();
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
        await ApplyEffectAsync(effect, config);
    }

    private async Task RepeatLastEffectAsync()
    {
        FinalizePendingTool();
        if (_lastEffect is null || _lastConfig is null) return;
        await ApplyEffectAsync(_lastEffect, new EffectConfig(_lastConfig));
    }

    private async Task ApplyEffectAsync(IEffect effect, EffectConfig config)
    {
        if (_active is null) return;
        var vm = _active;
        var layer = vm.Document.ActiveLayer;
        var selection = vm.Document.Selection.IsEmpty ? null : vm.Document.Selection;
        var progressDialog = new ProgressDialog(effect.Name, $"Rendering {effect.Name}…");
        progressDialog.Show(this);
        try
        {
            var progress = new Progress<double>(progressDialog.Report);
            var source = layer.Surface;
            var result = await Task.Run(() =>
            {
                using var rendered = EffectRenderer.Render(effect, source, config, selection?.GetBounds(), progressDialog.Token, progress);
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
