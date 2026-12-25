using Avalonia;
using Avalonia.Headless;
using Xunit;

namespace BitBrush.App.Tests;

internal static class Headless
{
    private static readonly object Gate = new();
    private static Thread? _uiThread;

    /// <summary>
    /// Builds the headless Avalonia application on a single dedicated thread that stays alive for
    /// the whole test run. Avalonia objects remember the thread that created them and refuse
    /// access from any other, so a setup that ran on whichever thread xUnit happened to schedule
    /// first would break later tests that run on a different thread.
    /// </summary>
    public static void Ensure()
    {
        lock (Gate)
        {
            if (_uiThread is not null) return;

            // Portable mode keeps settings, recovery files and cache next to the test binaries instead of in the
            // user's real ~/.config/BitBrushLX, which closing a MainWindow would otherwise overwrite. Starting from an
            // empty config folder also makes every run see the default settings, whatever the developer has chosen.
            string baseDir = AppContext.BaseDirectory;
            File.WriteAllText(Path.Combine(baseDir, "BitBrushLX.portable"), string.Empty);
            foreach (var dir in new[] { "config", "cache" })
            {
                string path = Path.Combine(baseDir, dir);
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            }

            using var ready = new ManualResetEventSlim(false);
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    AppBuilder.Configure<App>()
                        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true })
                        .SetupWithoutStarting();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
                finally
                {
                    ready.Set();
                }

                if (failure is null)
                {
                    Avalonia.Threading.Dispatcher.UIThread.MainLoop(CancellationToken.None);
                }
            })
            {
                IsBackground = true,
                Name = "Avalonia headless UI",
            };
            thread.Start();
            ready.Wait(TimeSpan.FromSeconds(60));
            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure); // keeps the stack trace

            _uiThread = thread;
        }
    }

    /// <summary>Runs UI work on the headless UI thread and returns its result.</summary>
    public static void Run(Action action)
    {
        Ensure();
        Exception? failure = null;
        var done = new ManualResetEventSlim(false);
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            try
            {
                App.Settings = new(); // a closing window saves its tool options; the next test must not start from them
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                done.Set();
            }
        });
        if (!done.Wait(TimeSpan.FromSeconds(60)))
        {
            throw new TimeoutException("Timed out waiting for the UI thread.");
        }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure); // keeps the stack trace
    }

    public static T Run<T>(Func<T> func)
    {
        T result = default!;
        Run(() => { result = func(); });
        return result;
    }
}

public sealed class ShellSmokeTests
{
    [Fact]
    public void MainWindow_ConstructsWithDefaultDocument()
    {
        Headless.Run(() =>
        {
            var window = new MainWindow();
            Assert.NotNull(window);
            Assert.Contains("BitBrushLX", window.Title);
            window.Close();
        });
    }
}

public sealed class EffectDialogSmokeTests
{
    [Fact]
    public void EffectDialogs_ConstructForEveryRegisteredEffect()
    {
        Headless.Run(() =>
        {
            using var source = new BitBrush.Core.Surface(8, 8, new BitBrush.Core.ColorBgra(1, 2, 3, 255));
            foreach (var effect in BitBrush.Imaging.EffectRegistry.All)
            {
                var dialog = new BitBrush.App.Dialogs.EffectDialog(effect, source, null);
                Assert.Equal(effect.Name, dialog.Title);
                dialog.Close();
            }
        });
    }
}

public sealed class SaveAsBehaviorTests
{
    [Fact]
    public void ResolveSaveTarget_AppendsSelectedExtensionWhenMissing()
    {
        var png = BitBrush.IO.FileTypeRegistry.Find("png")!;
        var (path, type, appended) = MainWindow.ResolveSaveTarget("/tmp/Untitled 1", png);
        Assert.Equal("/tmp/Untitled 1.png", path);
        Assert.Equal("png", type?.Id);
        Assert.True(appended);

        var jpeg = BitBrush.IO.FileTypeRegistry.Find("jpeg")!;
        var (jPath, jType, jAppended) = MainWindow.ResolveSaveTarget("/tmp/photo.v2", jpeg);
        Assert.Equal("/tmp/photo.v2.jpg", jPath);
        Assert.Equal("jpeg", jType?.Id);
        Assert.True(jAppended);
    }

    [Fact]
    public void ResolveSaveTarget_RespectsExplicitExtensionTypedByUser()
    {
        var bblx = BitBrush.IO.FileTypeRegistry.Find("bblx")!;
        var (path, type, appended) = MainWindow.ResolveSaveTarget("/tmp/export.webp", bblx);
        Assert.Equal("/tmp/export.webp", path);
        Assert.Equal("webp", type?.Id);
        Assert.False(appended);
    }

    [Fact]
    public void SaveOptionsDialog_ConstructsForAllWritableFileTypes()
    {
        Headless.Run(() =>
        {
            var doc = new BitBrush.Core.Document(16, 16);
            foreach (var fileType in BitBrush.IO.FileTypeRegistry.All.Where(t => t.CanWrite))
            {
                var dialog = new BitBrush.App.Dialogs.SaveOptionsDialog(fileType, doc);
                Assert.Contains(fileType.Name, dialog.Title);
                Assert.Equal(BitBrush.IO.SaveBitDepth.ThirtyTwo, dialog.Options.BitDepth);
                dialog.Close();
            }
        });
    }
}

public sealed class PendingToolTests
{
    private static T Field<T>(object o, string name)
        => (T)o.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(o)!;

    private static void Invoke(object o, string name, params object?[] args)
        => o.GetType().GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(o, args);

    private static (MainWindow Window, DocumentVm Vm) StartShapeEdit()
    {
        var window = new MainWindow();
        var vm = Field<DocumentVm>(window, "_active");
        Invoke(window, "ActivateTool", "shapes");
        var ctx = vm.Context;
        ctx.PrimaryColor = BitBrush.Core.ColorBgra.Black;
        ctx.SecondaryColor = new BitBrush.Core.ColorBgra(0, 0, 255, 255); // the interior fill of a "Both" shape
        ctx.Options.ShapeDrawType = BitBrush.Core.ShapeDrawType.Both;
        var tool = vm.ActiveTool!;
        tool.Begin(ctx, new BitBrush.Tools.PointerInput(20, 20, BitBrush.Tools.PointerButton.Left));
        tool.Move(ctx, new BitBrush.Tools.PointerInput(120, 90, BitBrush.Tools.PointerButton.Left));
        tool.End(ctx, new BitBrush.Tools.PointerInput(120, 90, BitBrush.Tools.PointerButton.Left));
        Assert.True(tool.IsActive);
        Assert.NotEqual(BitBrush.Core.ColorBgra.White, vm.Document.Layers[0].Surface[60, 50]);
        return (window, vm);
    }

    [Fact]
    public void Undo_WithPendingShape_DiscardsShapeWithoutTouchingHistory()
    {
        Headless.Run(() =>
        {
            var (window, vm) = StartShapeEdit();
            int index = vm.History.CurrentIndex;
            Invoke(window, "Undo_Click", null, new Avalonia.Interactivity.RoutedEventArgs());
            Assert.False(vm.ActiveTool!.IsActive);
            Assert.Equal(index, vm.History.CurrentIndex);
            Assert.Equal(BitBrush.Core.ColorBgra.White, vm.Document.Layers[0].Surface[60, 50]);
            window.Close();
        });
    }

    [Fact]
    public void DocumentCommand_CommitsPendingShapeAsItsOwnStepFirst()
    {
        Headless.Run(() =>
        {
            var (window, vm) = StartShapeEdit();
            int index = vm.History.CurrentIndex;
            var layer = vm.Document.Layers[0];
            Invoke(window, "FlipImageH_Click", null, new Avalonia.Interactivity.RoutedEventArgs());
            Assert.Equal(index + 2, vm.History.CurrentIndex);       // shape, then flip

            Assert.True(vm.History.Undo());                          // undo the flip only
            Assert.NotEqual(BitBrush.Core.ColorBgra.White, vm.Document.Layers[0].Surface[60, 50]);
            Assert.True(vm.History.Undo());                          // then the shape
            Assert.Equal(BitBrush.Core.ColorBgra.White, vm.Document.Layers[0].Surface[60, 50]);
            window.Close();
        });
    }
}

public sealed class LevelsEditorTests
{
    [Fact]
    public void Auto_StretchesANarrowChannelToTheFullRange()
    {
        Headless.Run(() =>
        {
            var config = BitBrush.Imaging.EffectRegistry.CreateConfig(new BitBrush.Imaging.LevelsEffect());
            int changes = 0;
            var editor = new BitBrush.App.Controls.LevelsEditor(config, () => changes++);
            // Every channel occupies 60..180 only.
            var hist = Enumerable.Range(0, 3).Select(_ => Enumerable.Range(0, 256).Select(i => i is >= 60 and <= 180 ? 10L : 0L).ToArray()).ToArray();
            editor.SetHistogram(hist);
            var auto = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(editor).OfType<Avalonia.Controls.Button>().First(b => (b.Content as string) == "Auto");
            auto.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Assert.Equal(1, changes);
            Assert.Equal(60, config.GetColor("InputBlack").R);
            Assert.Equal(180, config.GetColor("InputWhite").G);
            Assert.InRange(config.GetDouble("GammaBlue"), 0.9, 1.1);
        });
    }
}
