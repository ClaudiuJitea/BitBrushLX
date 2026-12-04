using Avalonia;
using Avalonia.Headless;
using Avalonia.VisualTree;
using BitBrush.App.Controls;
using BitBrush.App.Dialogs;
using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins.Ports.Liquify;
using Xunit;

namespace BitBrush.App.Tests;

public sealed class LiquifyPortTests
{
    private static Surface MakeSource(int width = 96, int height = 96)
    {
        var surface = new Surface(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                surface[x, y] = new ColorBgra(
                    (byte)(x * 7 + y * 3),
                    (byte)(y * 5 + 20),
                    (byte)(x * 11 + 40),
                    255);
            }
        }
        return surface;
    }

    private static EffectConfig Configure(LiquifyEffect effect, int size, double pressure = 1.0, double density = 1.0)
    {
        var config = new EffectConfig(effect.Properties);
        config["Size"] = size;
        config["Pressure"] = pressure;
        config["Density"] = density;
        return config;
    }

    private static int ChangedPixels(Surface before, Surface after)
    {
        int changed = 0;
        for (int i = 0; i < before.Pixels.Length; i++)
        {
            if (!before.Pixels[i].Equals(after.Pixels[i])) changed++;
        }
        return changed;
    }

    [Fact]
    public void Liquify_RegistersTheOriginalToolSetAndSettings()
    {
        var effect = new LiquifyEffect();
        Assert.IsAssignableFrom<IInteractiveEffect>(effect);
        var layout = effect.Interaction;
        Assert.Equal("Liquify by pyrochild", layout.Title);
        Assert.Equal(
            new[] { "push", "twistleft", "twistright", "bloat", "pucker", "reconstruct", "freeze", "thaw" },
            layout.Modes.Select(m => m.Id).ToArray());
        Assert.All(layout.Modes, m => Assert.StartsWith("warp-", m.IconId));
        Assert.Equal(new[] { "Size", "Pressure", "Density" }, effect.Properties.Select(p => p.Name).ToArray());
        Assert.NotNull(layout.Size);
        Assert.Equal(30, layout.Size!.Presets.Count);
        Assert.Equal(2, layout.Size.Presets[0]);
        Assert.Equal(300, layout.Size.Presets[^1]);
        Assert.True(layout.SupportsStateFiles);
        Assert.Equal("msh", layout.StateFileExtension);
    }

    [Fact]
    public void PushStroke_WarpsInsideTheBrushAndLeavesDistantPixelsAlone()
    {
        using var source = MakeSource();
        var effect = new LiquifyEffect();
        using var session = effect.CreateSession(source);
        session.Configure(Configure(effect, 20));
        session.ModeId = "push";

        session.PointerMove(48, 48);
        RectI first = session.PointerDown(48, 48);
        RectI moved = session.PointerMove(72, 48);
        session.PointerUp();

        Assert.False(first.IsEmpty);
        Assert.False(moved.IsEmpty);

        using var output = new Surface(source.Width, source.Height);
        session.Render(output, output.Bounds, showFrozenTint: false);
        Assert.True(ChangedPixels(source, output) > 100);
        Assert.Equal(source[0, 0], output[0, 0]);
        Assert.Equal(source[95, 95], output[95, 95]);
    }

    [Fact]
    public void UndoAndRedo_RestoreTheExactWarp()
    {
        using var source = MakeSource();
        var effect = new LiquifyEffect();
        using var session = effect.CreateSession(source);
        session.Configure(Configure(effect, 24));
        session.ModeId = "twistright";

        session.PointerMove(48, 48);
        session.PointerDown(48, 48);
        session.PointerMove(52, 48);
        session.PointerHold();
        session.PointerUp();

        using var warped = new Surface(source.Width, source.Height);
        session.Render(warped, warped.Bounds, showFrozenTint: false);
        Assert.True(session.CanUndo);
        Assert.False(session.CanRedo);

        Assert.False(session.Undo().IsEmpty);
        using var undone = new Surface(source.Width, source.Height);
        session.Render(undone, undone.Bounds, showFrozenTint: false);
        Assert.Equal(source.Pixels, undone.Pixels);

        Assert.False(session.Redo().IsEmpty);
        using var redone = new Surface(source.Width, source.Height);
        session.Render(redone, redone.Bounds, showFrozenTint: false);
        Assert.Equal(warped.Pixels, redone.Pixels);
    }

    [Fact]
    public void FreezeProtectsPixelsFromALaterPush()
    {
        using var source = MakeSource();
        var effect = new LiquifyEffect();
        using var session = effect.CreateSession(source);
        session.Configure(Configure(effect, 20));

        session.ModeId = "freeze";
        session.PointerMove(48, 48);
        session.PointerDown(48, 48);
        session.PointerHold();
        session.PointerUp();

        session.ModeId = "push";
        session.PointerMove(48, 48);
        session.PointerDown(48, 48);
        session.PointerMove(72, 48);
        session.PointerUp();

        using var output = new Surface(source.Width, source.Height);
        session.Render(output, output.Bounds, showFrozenTint: false);
        Assert.Equal(source[48, 48], output[48, 48]);
        Assert.True(ChangedPixels(source, output) > 0);

        using var tinted = new Surface(source.Width, source.Height);
        session.Render(tinted, tinted.Bounds, showFrozenTint: true);
        Assert.NotEqual(output[48, 48], tinted[48, 48]);
    }

    [Fact]
    public void MeshFile_RoundTripsThroughTheOriginalFormat()
    {
        using var source = MakeSource();
        var effect = new LiquifyEffect();
        using var session = effect.CreateSession(source);
        session.Configure(Configure(effect, 18));
        session.ModeId = "bloat";
        session.PointerMove(40, 40);
        session.PointerDown(40, 40);
        session.PointerMove(55, 44);
        session.PointerUp();

        byte[] mesh = session.SaveState();
        Assert.True(mesh.Length > 24);
        Assert.Equal(new byte[] { 0, 0, 0, 2 }, mesh[..4]);
        Assert.Equal("yfqLhseM", System.Text.Encoding.ASCII.GetString(mesh, 4, 8));

        using var restored = effect.CreateSession(source);
        restored.Configure(Configure(effect, 18));
        Assert.False(restored.LoadState(mesh).IsEmpty);

        using var expected = new Surface(source.Width, source.Height);
        session.Render(expected, expected.Bounds, showFrozenTint: false);
        using var actual = new Surface(source.Width, source.Height);
        restored.Render(actual, actual.Bounds, showFrozenTint: false);
        Assert.Equal(expected.Pixels, actual.Pixels);
    }

    [Fact]
    public void TinyBrush_DoesNotStallTheDabLoop()
    {
        using var source = MakeSource(32, 32);
        var effect = new LiquifyEffect();
        using var session = effect.CreateSession(source);
        session.Configure(Configure(effect, 2));
        session.ModeId = "push";
        session.PointerMove(16, 16);
        session.PointerDown(16, 16);
        session.PointerMove(30, 16);
        session.PointerUp();
        Assert.True(session.CanUndo);
    }


    [Fact]
    public void InteractiveDialog_RoutesADragThroughTheSessionAndAppliesIt()
    {
        Headless.Run(() =>
        {
            using var source = MakeSource(120, 80);
            var dialog = new InteractiveEffectDialog(new LiquifyEffect(), source, null);
            dialog.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            var canvas = dialog.GetVisualDescendants().OfType<ToolEffectCanvas>().First();
            var origin = canvas.TranslatePoint(new Point(0, 0), dialog) ?? default;
            double left = origin.X + (canvas.Bounds.Width - source.Width) / 2.0;
            double top = origin.Y + (canvas.Bounds.Height - source.Height) / 2.0;

            var sizeBox = (Avalonia.Controls.TextBox)typeof(InteractiveEffectDialog)
                .GetField("_sizeBox", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .GetValue(dialog)!;
            sizeBox.Text = "24";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            var start = new Point(left + 30, top + 40);
            dialog.MouseMove(start);
            dialog.MouseDown(start, Avalonia.Input.MouseButton.Left);
            for (int i = 1; i <= 12; i++)
            {
                dialog.MouseMove(new Point(start.X + i * 4, start.Y));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }
            dialog.MouseUp(new Point(start.X + 48, start.Y), Avalonia.Input.MouseButton.Left);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            typeof(InteractiveEffectDialog)
                .GetMethod("Apply", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(dialog, null);
            using var result = dialog.TakeResult();
            Assert.NotNull(result);
            Assert.True(ChangedPixels(source, result!) > 50);
        });
    }

    [Fact]
    public void InteractiveDialog_ConstructsWithTheOriginalTitle()
    {
        Headless.Run(() =>
        {
            using var source = MakeSource(32, 32);
            var dialog = new InteractiveEffectDialog(new LiquifyEffect(), source, null);
            Assert.Equal("Liquify by pyrochild", dialog.Title);
            dialog.Show();
            dialog.Close();
        });
    }
}

public sealed class LiquifyPluginLoadingTests
{
    [Fact]
    public void PluginDll_LoadsAsAnInteractiveEffect()
    {
        string folder = Directory.CreateTempSubdirectory("bitbrush-liquify-").FullName;
        try
        {
            string source = typeof(LiquifyEffect).Assembly.Location;
            File.Copy(source, Path.Combine(folder, Path.GetFileName(source)));
            var result = new BitBrush.Plugins.PluginLoader().LoadFromDirectories(new[] { folder });
            Assert.Empty(result.Errors);
            var plugin = Assert.IsAssignableFrom<BitBrush.Plugins.IEffectPlugin>(Assert.Single(result.Plugins));
            var effect = Assert.Single(plugin.CreateEffects());
            var interactive = Assert.IsAssignableFrom<IInteractiveEffect>(effect);
            Assert.Equal("Liquify by pyrochild", interactive.Interaction.Title);
            Assert.Equal(8, interactive.Interaction.Modes.Count);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

public sealed class LiquifyHostIntegrationTests
{
    private static object? Field(object instance, string name) =>
        instance.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(instance);

    private static object? Invoke(object instance, string name, params object?[] args) =>
        instance.GetType().GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.Invoke(instance, args);

    [Fact]
    public void MainWindow_OpensTheInteractiveDialogAndCommitsOneHistoryStep()
    {
        using var done = new ManualResetEventSlim(false);
        BitBrush.App.MainWindow? window = null;
        Exception? failure = null;

        Headless.Run(() =>
        {
            try
            {
                window = new BitBrush.App.MainWindow();
                window.Show();
                // Use this project's effect directly, not whatever copy happens to be installed in
                // ~/.local/share/BitBrushLX/Effects, so the test cannot pick up a stale plugin binary.
                var effect = new LiquifyEffect();

                var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                timer.Tick += (_, _) =>
                {
                    try
                    {
                        var dialog = window.OwnedWindows.FirstOrDefault();
                        if (dialog is null) return;
                        timer.Stop();
                        // Apply creates the full-resolution result and closes with true.
                        Invoke(dialog, "Apply");
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                        timer.Stop();
                        done.Set();
                    }
                };
                timer.Start();

                var task = (Task)Invoke(window, "ShowEffectAsync", effect)!;
                task.ContinueWith(t =>
                {
                    if (t.Exception is not null) failure = t.Exception;
                    done.Set();
                }, TaskScheduler.Default);
            }
            catch (Exception ex)
            {
                failure = ex;
                done.Set();
            }
        });

        try
        {
            Assert.True(done.Wait(TimeSpan.FromSeconds(20)), "The interactive effect dialog did not finish.");
            Assert.Null(failure);
            Headless.Run(() =>
            {
                var vm = (DocumentVm)Field(window!, "_active")!;
                Assert.True(vm.History.CurrentIndex >= 1);
                Assert.Null(Field(window!, "_lastEffect"));
                window!.Close();
            });
        }
        finally
        {
            done.Wait(0);
        }
    }
}
