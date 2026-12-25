using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BitBrush.App.Dialogs;
using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.IO;
using BitBrush.Tools;
using Xunit;

namespace BitBrush.App.Tests;

/// <summary>Drives the real window's commands the way menus and tools do, and checks the image, history and saved state.</summary>
public sealed partial class WorkflowTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly ColorBgra Red = ColorBgra.FromArgb(255, 220, 20, 20);

    private sealed class Driver : IDisposable
    {
        public readonly MainWindow Window = new();

        public DocumentVm Vm => (DocumentVm)typeof(MainWindow).GetField("_active", Any)!.GetValue(Window)!;
        public Document Doc => Vm.Document;
        public ToolOptions Options => Vm.Options;

        public object? Call(string method, params object?[] args) => typeof(MainWindow).GetMethod(method, Any)!.Invoke(Window, args);
        public void Click(string handler) => Call(handler, null, new RoutedEventArgs());

        public void NewImage(int width, int height)
            => Call("CreateDocument", width, height, ColorBgra.White, 96.0, MeasurementUnit.Pixel, "test", null);

        /// <summary>Press, drag and release with a tool, reporting to the window like the canvas does.</summary>
        public void Drag(string tool, double x0, double y0, double x1, double y1, PointerButton button = PointerButton.Left)
        {
            Call("ActivateTool", tool);
            var canvas = Window.FindControl<Controls.CanvasControl>("Canvas")!;
            Raise(canvas, "ToolPointerDown", new PointerInput(x0, y0, button));
            Raise(canvas, "ToolPointerMove", new PointerInput(x1, y1, button));
            Raise(canvas, "ToolPointerUp", new PointerInput(x1, y1, button));
        }

        private static void Raise(object source, string name, PointerInput input)
            => (source.GetType().GetField(name, Any)!.GetValue(source) as Action<PointerInput>)?.Invoke(input);

        public void Dispose()
        {
            foreach (var vm in ((IEnumerable<DocumentVm>)typeof(MainWindow).GetField("_documents", Any)!.GetValue(Window)!)) vm.Document.MarkSaved();
            Window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Window.Close();
        }
    }

    private static void Run(Action<Driver> test) => Headless.Run(() =>
    {
        using var driver = new Driver();
        test(driver);
    });

    private static string Fingerprint(Document doc)
    {
        var parts = new List<string> { $"{doc.Width}x{doc.Height}", $"active {doc.ActiveLayerIndex} {doc.ActiveFolder?.Name}" };
        foreach (var layer in doc.Layers)
            parts.Add($"{layer.Name}/{layer.Visible}/{layer.Opacity}/{layer.BlendMode}/{layer.Surface.Width}x{layer.Surface.Height}/{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(layer.Surface.AsBytes()))}");
        long selection = 17;
        for (int y = 0; y < doc.Height; y++)
            for (int x = 0; x < doc.Width; x++) selection = selection * 31 + doc.Selection[x, y];
        parts.Add($"selection {selection}");
        foreach (var layer in doc.Layers)
            parts.Add($"{layer.LockTransparency}/{layer.FrameDelay}/{layer.Text}/{(layer.Mask is null ? "no mask" : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(layer.Mask.Surface.AsBytes())))}");
        parts.Add("guides " + string.Join(' ', doc.Guides));
        parts.Add("clipped " + string.Join(' ', doc.Layers.Select(l => l.Clipped)));
        parts.Add("folders " + Tree(doc));
        return string.Join('\n', parts);
    }

    /// <summary>
    /// Snapshots share pixel memory with the live image, which is only right as long as every command follows the rules
    /// (see DocumentState). Mix everything at random and check that each history step still restores exactly.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void History_RestoresEveryStepExactly_AfterRandomEditing(int seed) => Run(d =>
    {
        d.NewImage(48, 36);
        var random = new Random(seed);
        string[] commands =
        {
            "AddLayer_Click", "AddLayer_Click", "DuplicateLayer_Click", "DeleteLayer_Click", "MergeLayerDown_Click", "MoveLayerUp_Click", "MoveLayerDown_Click",
            "FlipImageH_Click", "FlipImageV_Click", "RotateImageCw_Click", "RotateImageCcw_Click", "RotateImage180_Click", "FlipLayerH_Click", "Flatten_Click",
            "SelectAll_Click", "Deselect_Click", "InvertSelection_Click", "FillSelection_Click", "EraseSelection_Click", "LayerViaCopy_Click",
            "SelectLayerPixels_Click", "ToggleLayerVisibility_Click", "CropToSelection_Click",
            "AddMaskShowAll_Click", "AddMaskFromSelection_Click", "AddMask_Click", "InvertMask_Click", "ApplyMask_Click", "DeleteMask_Click", "EditMask_Click",
            "LockTransparency_Click", "RasterizeText_Click", "CenterGuides_Click", "ClearGuides_Click",
            "NewFolder_Click", "NewFolder_Click", "Ungroup_Click", "ClipLayer_Click", "MoveLayerTop_Click", "MoveLayerBottom_Click",
        };
        string[] tools = { "paintbrush", "pencil", "eraser", "gradient", "shapes", "line-curve", "rect-select", "ellipse-select", "move-pixels", "move-selection", "paint-bucket", "text", "text" };
        var states = new Dictionary<int, string> { [0] = Fingerprint(d.Doc) };
        var vm = d.Vm;
        for (int step = 0; step < 90; step++)
        {
            d.Call("SetPrimary", ColorBgra.FromArgb((byte)random.Next(60, 256), (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)), true);
            d.Options.BrushWidth = random.Next(1, 14);
            d.Options.Symmetry = (SymmetryMode)random.Next(5);
            d.Options.BrushTip = random.Next(2) == 0 ? BrushTip.Round : BrushTip.BuiltIn[random.Next(BrushTip.BuiltIn.Count)].Id;
            d.Options.MoveHandles = (MoveHandleAction)random.Next(4);
            d.Options.FontSize = random.Next(6, 14);
            int before = vm.History.CurrentIndex;
            if (random.Next(4) == 0)
            {
                foreach (var folder in d.Doc.Folders) folder.Expanded = random.Next(3) != 0;
                d.Doc.ActiveItem = random.Next(2) == 0 && d.Doc.Folders.Count > 0 ? d.Doc.Folders[random.Next(d.Doc.Folders.Count)] : d.Doc.Layers[random.Next(d.Doc.LayerCount)];
                d.Call("SelectActiveRow");
            }
            if (random.Next(10) == 0 && d.Doc.ActiveFolder is { } active)
                d.Call("ChangeLayer", vm, active, "Opacity", LayerValues.Of(active) with { Opacity = (byte)random.Next(256), Blend = random.Next(2) == 0 ? null : LayerBlendMode.Multiply });
            else if (random.Next(2) == 0)
            {
                d.Click(commands[random.Next(commands.Length)]);
            }
            else
            {
                d.Drag(tools[random.Next(tools.Length)], random.Next(d.Doc.Width), random.Next(d.Doc.Height), random.Next(d.Doc.Width), random.Next(d.Doc.Height));
                if (vm.ActiveTool is TextTool text) text.InsertText(vm.Context, random.Next(4) == 0 ? "" : "ab");
                d.Call("FinalizePendingTool");
            }
            if (d.Doc.Width < 8 || d.Doc.Height < 8) vm.History.Undo();
            // Two quick changes of an opacity are one step.
            if (vm.History.CurrentIndex != before || vm.History.Items.LastOrDefault() is LayerValuesCommand) states[vm.History.CurrentIndex] = Fingerprint(d.Doc);
            // Now and then go back and take another branch.
            if (random.Next(12) == 0 && vm.History.CurrentIndex > 2)
            {
                vm.History.JumpTo(vm.History.CurrentIndex - random.Next(1, 3));
                Assert.Equal(WithoutActive(states[vm.History.CurrentIndex]), WithoutActive(Fingerprint(d.Doc)));
            }
        }
        Assert.True(vm.History.Items.Count > 25, $"only {vm.History.Items.Count} steps");
        // A command that does not make a step (choosing a layer) may still have changed the active layer.
        for (int i = 0; i < 40; i++)
        {
            int target = random.Next(vm.History.Items.Count + 1);
            vm.History.JumpTo(target);
            if (states.TryGetValue(target, out var expected)) Assert.Equal(WithoutActive(expected), WithoutActive(Fingerprint(d.Doc)));
        }
    });

    private static string WithoutActive(string fingerprint) => string.Join('\n', fingerprint.Split('\n').Where(l => !l.StartsWith("active", StringComparison.Ordinal)));

    [Theory]
    [InlineData("zoom")]
    [InlineData("pan")]
    [InlineData("color-picker")]
    [InlineData("rect-select")]
    [InlineData("move-selection")]
    public void ToolsThatDoNotChangeTheImage_LeaveItSaved(string tool) => Run(d =>
    {
        d.Drag(tool, 20, 20, 60, 50);
        Assert.False(d.Doc.IsDirty);
    });

    [Fact]
    public void UndoingBackToTheSavedState_ClearsTheUnsavedMark() => Run(d =>
    {
        d.Drag("paintbrush", 20, 20, 60, 50);
        Assert.True(d.Doc.IsDirty);
        d.Click("Undo_Click");
        Assert.False(d.Doc.IsDirty);
        d.Click("Redo_Click");
        Assert.True(d.Doc.IsDirty);
        d.Call("MarkDocumentSaved", d.Vm);
        d.Click("Undo_Click");
        Assert.True(d.Doc.IsDirty);
    });

    [Fact]
    public void CancelledShape_LeavesTheImageSaved() => Run(d =>
    {
        d.Drag("shapes", 20, 20, 90, 80);
        d.Call("CancelCurrentTool");
        Assert.False(d.Doc.IsDirty);
    });

    [Fact]
    public void Undo_WhileMovingPixels_UndoesTheMove_AndRedoBringsItBack() => Run(d =>
    {
        d.Doc.ActiveLayer.Surface.Fill(new RectI(26, 26, 10, 10), Red);
        d.Click("SelectAll_Click");
        d.Drag("move-pixels", 100, 100, 160, 100);
        Assert.Equal(Red, d.Doc.ActiveLayer.Surface[91, 30]);
        d.Click("Undo_Click");
        Assert.False(d.Vm.ActiveTool!.IsActive);
        Assert.Equal(Red, d.Doc.ActiveLayer.Surface[31, 30]);
        Assert.NotEqual(Red, d.Doc.ActiveLayer.Surface[91, 30]);
        d.Click("Redo_Click");
        Assert.Equal(Red, d.Doc.ActiveLayer.Surface[91, 30]);
    });

    [Fact]
    public void ChoosingAnotherLayer_FinishesThePendingShapeOnItsOwnLayer() => Run(d =>
    {
        d.Click("AddLayer_Click");
        d.Options.ShapeDrawType = ShapeDrawType.Interior;
        d.Drag("shapes", 20, 20, 90, 80);
        d.Window.FindControl<ListBox>("LayerList")!.SelectedIndex = 1; // the background, listed last
        Assert.Equal(0, d.Doc.ActiveLayerIndex);
        Assert.NotEqual(0, d.Doc.Layers[1].Surface[50, 50].A);
        Assert.Equal(ColorBgra.White, d.Doc.Layers[0].Surface[50, 50]);
    });

    [Fact]
    public void ColorPicker_UpdatesThePalette_RightButtonTheSecondaryColor() => Run(d =>
    {
        d.Doc.ActiveLayer.Surface.Fill(d.Doc.ActiveLayer.Surface.Bounds, Red);
        d.Drag("color-picker", 10, 10, 12, 12, PointerButton.Right);
        Assert.Equal(Red, typeof(MainWindow).GetField("_secondary", Any)!.GetValue(d.Window));
        Assert.NotEqual(Red, typeof(MainWindow).GetField("_primary", Any)!.GetValue(d.Window));
        d.Drag("color-picker", 10, 10, 12, 12);
        Assert.Equal(Red, typeof(MainWindow).GetField("_primary", Any)!.GetValue(d.Window));
    });

    [Fact]
    public void LayerOpacityAndVisibility_AreUndoSteps_AndADragIsOneStep() => Run(d =>
    {
        d.Click("AddLayer_Click");
        int steps = d.Vm.History.Items.Count;
        var slider = d.Window.FindControl<Controls.StudioTrackSlider>("LayerOpacitySlider")!;
        foreach (int percent in new[] { 90, 70, 50 }) slider.Value = percent;
        Assert.Equal(128, d.Doc.ActiveLayer.Opacity);
        Assert.Equal(steps + 1, d.Vm.History.Items.Count);
        d.Vm.Layers[0].IsVisible = false;
        Assert.Equal(steps + 2, d.Vm.History.Items.Count);
        Assert.False(d.Doc.ActiveLayer.Visible);
        d.Click("Undo_Click");
        Assert.True(d.Doc.ActiveLayer.Visible);
        d.Click("Undo_Click");
        Assert.Equal(255, d.Doc.ActiveLayer.Opacity);
        Assert.Equal(100, slider.Value);
    });

    [Fact]
    public void FlippingTheImage_TakesTheSelectionAlong() => Run(d =>
    {
        d.NewImage(40, 30);
        d.Drag("rect-select", 0, 0, 10, 10);
        d.Click("FlipImageH_Click");
        Assert.Equal(new RectI(30, 0, 10, 10), d.Doc.Selection.GetBounds());
        d.Click("RotateImageCw_Click");
        Assert.Equal((30, 40), (d.Doc.Width, d.Doc.Height));
        Assert.Equal(new RectI(20, 30, 10, 10), d.Doc.Selection.GetBounds());
    });

    [Fact]
    public void ClosingTheLastImage_ShowsTheStartPage() => Run(d =>
    {
        d.Call("CloseAll_Click", null, new RoutedEventArgs());
        Dispatcher.UIThread.RunJobs();
        Assert.True(d.Window.FindControl<Border>("EmptyState")!.IsVisible);
        Assert.Equal("0", d.Window.FindControl<TextBlock>("LayerCountBadge")!.Text);
        // Commands without an image must do nothing rather than fail.
        foreach (var handler in new[] { "Undo_Click", "Redo_Click", "SelectAll_Click", "AddLayer_Click", "LayerViaCopy_Click", "ToggleLayerVisibility_Click", "SelectLayerPixels_Click", "Flatten_Click" })
            d.Click(handler);
        d.NewImage(20, 20);
        Assert.False(d.Window.FindControl<Border>("EmptyState")!.IsVisible);
    });

    private static IEnumerable<MenuItem> Leaves(MenuItem menu)
        => menu.Items.OfType<MenuItem>().SelectMany(m => m.Items.Count > 0 ? Leaves(m) : new[] { m });

    [Fact]
    public void Menus_ListEveryEffectOnce_WithDistinctNames() => Run(d =>
    {
        foreach (var (menu, effects) in new[] { ("AdjustmentsMenu", EffectRegistry.Adjustments), ("EffectsMenu", EffectRegistry.Effects) })
        {
            var item = d.Window.FindControl<MenuItem>(menu)!;
            var names = Leaves(item).Select(m => (string)m.Header!).Where(h => !h.StartsWith('_')).ToList();
            Assert.Equal(effects.Select(EffectMenuLayout.Label).OrderBy(n => n), names.OrderBy(n => n));
            Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            // No separator at either end, and never two in a row.
            foreach (var parent in new[] { item }.Concat(item.Items.OfType<MenuItem>().Where(m => m.Items.Count > 0)))
            {
                Assert.IsNotType<Separator>(parent.Items[0]);
                Assert.IsNotType<Separator>(parent.Items[^1]);
                for (int i = 1; i < parent.Items.Count; i++) Assert.False(parent.Items[i] is Separator && parent.Items[i - 1] is Separator);
            }
        }
    });

    [Fact]
    public void EffectMenuLayout_NamesEachEffectOnce()
    {
        var ids = EffectMenuLayout.Adjustments.Concat(EffectMenuLayout.Effects).SelectMany(s => s).SelectMany(g => g.Ids).Where(id => id != "-").ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var id in ids.Where(id => !id.StartsWith("pluginsbitbrushlx.", StringComparison.Ordinal))) Assert.NotNull(EffectRegistry.Find(id));
        foreach (var effect in EffectRegistry.All) Assert.Contains(effect.Id, ids);
    }

    [Fact]
    public void FindCommand_FindsCommandsToolsAndEffects() => Run(d =>
    {
        var entries = (List<CommandEntry>)d.Call("CollectCommands")!;
        string First(string query) => FindCommandDialog.Search(entries, query).First().Name;
        Assert.Equal("Gaussian Blur...", First("gauss"));
        Assert.Equal("Crop to Selection", First("crop"));
        Assert.Equal("Magic Wand", First("wand"));
        Assert.Equal("Feather...", First("feather"));
        Assert.Empty(FindCommandDialog.Search(entries, "no such thing"));
        FindCommandDialog.Search(entries, "invert sel").First().Run();
        Assert.False(d.Doc.Selection.IsEmpty);
    });

    [Fact]
    public void Dialogs_Construct() => Run(d =>
    {
        new FindCommandDialog((List<CommandEntry>)d.Call("CollectCommands")!) { Query = "blur" }.Close();
        new ShortcutsDialog((List<(string, IReadOnlyList<(string, string)>)>)d.Call("ShortcutSections")!).Close();
        new AmountDialog("Feather", "Radius", 5, 100, "hint").Close();
    });

    [Fact]
    public void Autosave_KeepsOneFilePerImage_AndRemovesItWhenTheImageCloses() => Run(d =>
    {
        string folder = App.SettingsService.RecoveryDirectory;
        if (Directory.Exists(folder)) foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
        void Autosave()
        {
            typeof(MainWindow).GetField("_lastAutosave", Any)!.SetValue(d.Window, DateTime.MinValue);
            d.Call("RunAutosaveIfDue");
            var running = typeof(MainWindow).GetField("_autosaveRunning", Any)!;
            for (int i = 0; i < 200 && (bool)running.GetValue(d.Window)!; i++)
            {
                Thread.Sleep(10);
                Dispatcher.UIThread.RunJobs();
            }
        }
        d.Drag("paintbrush", 20, 20, 60, 50);
        Autosave();
        d.Drag("paintbrush", 20, 60, 60, 90);
        Autosave();
        string saved = Assert.Single(Directory.GetFiles(folder));
        using (var recovered = ImageIO.Load(saved).Document) Assert.Equal(d.Doc.ActiveLayer.Surface[40, 75], recovered.ActiveLayer.Surface[40, 75]);
        d.Call("RemoveDocument", d.Vm);
        Assert.Empty(Directory.GetFiles(folder));
    });

    private sealed class SlowInvert(ManualResetEventSlim gate) : EffectBase
    {
        public override string Id => "slow-invert";
        public override string Name => "Slow Invert";
        public override string Category => "Test";
        public override void Render(EffectRenderRequest request)
        {
            gate.Wait(TimeSpan.FromSeconds(10));
            var roi = request.Roi;
            for (int y = roi.Y; y < roi.Bottom; y++)
                for (int x = roi.X; x < roi.Right; x++)
                {
                    var c = request.Source[x, y];
                    request.Destination[x, y] = ColorBgra.FromArgb(c.A, (byte)(255 - c.R), (byte)(255 - c.G), (byte)(255 - c.B));
                }
        }
    }

    [Fact]
    public void NothingCanBeEdited_WhileAnEffectIsRendering() => Run(d =>
    {
        d.Window.Show();
        d.Drag("paintbrush", 20, 20, 60, 50);
        var painted = d.Doc.ActiveLayer.Surface[40, 35];
        using var gate = new ManualResetEventSlim();
        var effect = new SlowInvert(gate);
        var applying = (Task)d.Call("ApplyEffectAsync", effect, EffectRegistry.CreateConfig(effect), null)!;
        Dispatcher.UIThread.RunJobs();

        // Undo would be overwritten by the finished effect, and closing would drop it.
        d.Window.KeyPress(Avalonia.Input.Key.Z, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.Z, null);
        d.Window.Close();
        Assert.True(d.Window.IsVisible);
        Assert.Equal(1, d.Vm.History.CurrentIndex);
        Assert.False(((Control)d.Window.Content!).IsHitTestVisible);

        gate.Set();
        for (int i = 0; i < 500 && !applying.IsCompleted; i++)
        {
            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(applying.IsCompletedSuccessfully);
        Assert.Equal(255 - painted.R, d.Doc.ActiveLayer.Surface[40, 35].R);
        Assert.True(((Control)d.Window.Content!).IsHitTestVisible);
        d.Window.KeyPress(Avalonia.Input.Key.Z, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.Z, null);
        Assert.Equal(painted, d.Doc.ActiveLayer.Surface[40, 35]);
    });

    [Fact]
    public void HistoryList_FollowsTheCurrentStep() => Run(d =>
    {
        d.Window.Show();
        var list = d.Window.FindControl<ListBox>("HistoryList")!;
        for (int i = 0; i < 20; i++) d.Drag("pencil", 5, 5 + i, 40, 5 + i);
        d.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(20, list.SelectedIndex);
        Assert.NotNull(list.ContainerFromIndex(20)); // scrolled to: the list only builds the rows in view

        list.SelectedIndex = 3; // a click on an earlier step
        Assert.Equal(3, d.Vm.History.CurrentIndex);
        Assert.Equal(3, list.SelectedIndex);
        d.Click("Undo_Click");
        Assert.Equal(2, list.SelectedIndex);
    });

    [Fact]
    public void HistoryFolders_AreOnlyMadeWhenNeeded_AndOldOnesAreCleared() => Run(d =>
    {
        string folder = App.SettingsService.HistoryDirectory;
        d.Drag("paintbrush", 20, 20, 60, 50);
        Assert.False(Directory.Exists(folder) && Directory.GetDirectories(folder).Length > 0);

        string old = Path.Combine(folder, Guid.NewGuid().ToString("N")), recent = Path.Combine(folder, Guid.NewGuid().ToString("N")), other = Path.Combine(folder, "notes");
        foreach (var path in new[] { old, recent, other }) Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(old, "step.lz4"), "x");
        foreach (var path in new[] { old, other }) Directory.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-8));
        App.SettingsService.DeleteOldHistory();
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(recent));
        Assert.True(Directory.Exists(other));
        Directory.Delete(folder, recursive: true);
    });

    [Fact]
    public void TrimToContent_CutsTheBorder_AndUndoes() => Run(driver =>
    {
        driver.NewImage(60, 40);
        driver.Click("TrimToContent_Click");
        Assert.Equal((60, 40), (driver.Doc.Width, driver.Doc.Height)); // all white: nothing to trim to
        for (int y = 10; y < 25; y++)
            for (int x = 5; x < 35; x++) driver.Doc.Layers[0].Surface[x, y] = Red;
        driver.Click("AddLayer_Click");
        driver.Click("TrimToContent_Click");
        Assert.Equal((30, 15), (driver.Doc.Width, driver.Doc.Height));
        Assert.All(driver.Doc.Layers, l => Assert.Equal((30, 15), (l.Surface.Width, l.Surface.Height)));
        Assert.Equal(Red, driver.Doc.Layers[0].Surface[0, 0]);
        driver.Click("Undo_Click");
        Assert.Equal((60, 40), (driver.Doc.Width, driver.Doc.Height));
    });

    [Fact]
    public void Palette_CanBeLoadedChangedAndReset() => Run(driver =>
    {
        var panel = driver.Window.FindControl<Avalonia.Controls.Primitives.UniformGrid>("PalettePanel")!;
        int standard = panel.Children.Count;
        string path = Path.Combine(Path.GetTempPath(), $"bitbrush-{Guid.NewGuid():N}.hex");
        File.WriteAllText(path, "FF0000\n00FF00\n");
        try { driver.Call("OpenPalette", path); }
        finally { File.Delete(path); }
        Assert.Equal(2, panel.Children.Count);
        driver.Call("SetPrimary", Red, true);
        driver.Click("PaletteAdd_Click");
        driver.Click("PaletteAdd_Click"); // already there
        Assert.Equal(3, panel.Children.Count);
        Assert.Equal(new[] { "FFFF0000", "FF00FF00", Red.ToHex() }, App.SettingsService.Load().Palette);
        void Choose(int swatch, string header) => ((Button)panel.Children[swatch]).ContextMenu!.Items.OfType<MenuItem>().Single(i => (string)i.Header! == header)
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Choose(0, "Remove From Swatches");
        Choose(0, "Use as Secondary Color");
        Assert.Equal(new ColorBgra(0, 255, 0, 255), driver.Vm.Context.SecondaryColor);
        Assert.Equal(2, panel.Children.Count);
        driver.Click("PaletteReset_Click");
        Assert.Equal(standard, panel.Children.Count);
    });

    [Fact]
    public void SelectionSize_ShowsItsNumbersInTheOptionsBar() => Run(driver =>
    {
        driver.Call("ActivateTool", "rect-select");
        int Steppers() => driver.Window.FindControl<Panel>("OptionsBar")!.Children.OfType<StackPanel>().SelectMany(g => g.Children).OfType<Controls.StudioNumberStepper>().Count();
        Assert.Equal(0, Steppers());
        var size = driver.Window.FindControl<Panel>("OptionsBar")!.Children.OfType<StackPanel>().SelectMany(g => g.Children).OfType<ComboBox>().Last();
        size.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(SelectionDrawMode.FixedSize, driver.Options.SelectionDrawMode);
        Assert.Equal(2, Steppers());
        driver.NewImage(400, 400);
        driver.Drag("rect-select", 5, 5, 20, 30);
        Assert.Equal(new RectI(20, 30, 256, 256), driver.Doc.Selection.GetBounds());
    });
}
