using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BitBrush.App.Controls;
using BitBrush.App.Dialogs;
using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Tools;
using Xunit;

namespace BitBrush.App.Tests;

/// <summary>Layer folders and clipped layers in the real window.</summary>
public sealed partial class WorkflowTests
{
    /// <summary>The layer list as text, from bottom to top: "a F(b c) d".</summary>
    private static string Tree(Document doc, LayerFolder? folder = null) => string.Join(' ', doc.ItemsIn(folder).Select(i => i is LayerFolder f
        ? $"{f.Name}/{f.Visible}/{f.Opacity}/{f.BlendMode}({Tree(doc, f)})" : i.Name));

    private static string Names(Document doc, LayerFolder? folder = null) => string.Join(' ', doc.ItemsIn(folder).Select(i => i is LayerFolder f ? $"{f.Name}({Names(doc, f)})" : i.Name));

    private static ListBox Rows(Driver d) => d.Window.FindControl<ListBox>("LayerList")!;

    private static string RowNames(Driver d) => string.Join(' ', d.Vm.Layers.Select(r => new string('>', r.Depth) + r.Name));

    /// <summary>An image with layers of these names, from bottom to top.</summary>
    private static void NewLayers(Driver d, string names)
    {
        d.NewImage(40, 30);
        var list = names.Split(' ');
        d.Doc.Layers[0].Name = list[0];
        foreach (string name in list.Skip(1))
        {
            d.Click("AddLayer_Click");
            d.Doc.ActiveLayer.Name = name;
        }
        d.Call("RefreshAfterStructuralChange", d.Vm);
    }

    private static void Select(Driver d, params string[] names)
    {
        var selection = Rows(d).Selection;
        selection.Clear();
        foreach (string name in names) selection.Select(d.Vm.Layers.ToList().FindIndex(r => r.Name == name));
        Dispatcher.UIThread.RunJobs();
    }

    private static Point RowAt(Driver d, string name, double part = 0.5)
    {
        d.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var row = Rows(d).ContainerFromIndex(d.Vm.Layers.ToList().FindIndex(r => r.Name == name))!;
        return row.TranslatePoint(new Point(row.Bounds.Width * 0.6, row.Bounds.Height * part), d.Window)!.Value;
    }

    [Fact]
    public void SelectedLayers_GoIntoAFolder_AndUndoTakesItApart() => Run(d =>
    {
        NewLayers(d, "a b c d");
        Select(d, "d", "b");
        Assert.Equal("d", d.Doc.ActiveLayer.Name); // the first one selected is painted on
        d.Click("NewFolder_Click");
        Assert.Equal("a c Folder 1(b d)", Names(d.Doc));
        Assert.Equal("Folder 1 >d >b c a", RowNames(d));
        Assert.Equal((0, 1), (Rows(d).SelectedIndex, Rows(d).Selection.Count));
        Assert.Equal("2 layers", d.Vm.Layers[0].Detail);
        d.Click("Undo_Click");
        Assert.Equal("d c b a", RowNames(d));
        d.Click("Redo_Click");
        Assert.Equal("Folder 1 >d >b c a", RowNames(d));
        d.Click("Ungroup_Click");
        Assert.Equal("a c b d", Names(d.Doc));
        d.Click("Ungroup_Click");
        Assert.Contains("not in a folder", Status(d), StringComparison.Ordinal);
    });

    [Fact]
    public void BlendModeAndOpacity_ApplyToTheSelectedFolder() => Run(d =>
    {
        NewLayers(d, "a b");
        d.Doc.ActiveLayer.Surface.Fill(d.Doc.ActiveLayer.Surface.Bounds, Red);
        d.Click("NewFolder_Click");
        var folder = d.Doc.ActiveFolder!;
        var blend = d.Window.FindControl<ComboBox>("LayerBlendCombo")!;
        Assert.Equal("Pass Through", blend.SelectedItem);
        d.Window.FindControl<StudioTrackSlider>("LayerOpacitySlider")!.Value = 50;
        Assert.Equal(128, folder.Opacity);
        Assert.Equal(255, d.Doc.ActiveLayer.Opacity);
        blend.SelectedItem = "Multiply";
        Assert.Equal(LayerBlendMode.Multiply, folder.BlendMode);
        Assert.Equal("1 layer · Multiply · 50%", d.Vm.Layers[0].Detail);
        d.Vm.Layers[0].IsVisible = false;
        Assert.Equal(ColorBgra.White, Shown(d.Doc, 5, 5));
        Assert.True(d.Vm.Layers[1].RowOpacity < 1 && d.Vm.Layers[1].IsVisible);
        for (int i = 0; i < 3; i++) d.Click("Undo_Click");
        Assert.Equal((true, 255, null), (folder.Visible, (int)folder.Opacity, folder.BlendMode));
        Assert.Equal("Pass Through", blend.SelectedItem);
        // A layer has no such mode.
        Select(d, "b");
        Assert.DoesNotContain("Pass Through", blend.ItemsSource!.Cast<string>());
        Assert.Equal("Normal", blend.SelectedItem);
    });

    [Fact]
    public void WhileAFolderIsSelected_NothingIsPainted_ButNewLayersGoIntoIt() => Run(d =>
    {
        NewLayers(d, "a b c");
        Select(d, "b");
        d.Click("NewFolder_Click");
        int steps = d.Vm.History.Items.Count;
        string before = Fingerprint(d.Doc);
        var window = d.Window.FindControl<TextBlock>("StatusMessage")!;
        void Refused(Action action)
        {
            window.Text = "";
            action();
            Assert.Contains("is a folder", window.Text, StringComparison.Ordinal);
            Assert.Equal(before, Fingerprint(d.Doc));
        }
        foreach (string tool in new[] { "paintbrush", "pencil", "eraser", "paint-bucket", "gradient", "shapes", "line-curve", "recolor" })
            Refused(() => d.Drag(tool, 5, 5, 20, 20));
        foreach (string command in new[] { "FillSelection_Click", "EraseSelection_Click", "Cut_Click", "AddMask_Click", "AddMaskShowAll_Click", "InvertMask_Click", "LockTransparency_Click", "ClipLayer_Click", "RasterizeText_Click" })
            Refused(() => d.Click(command));
        Refused(() => d.Call("ShowEffectAsync", EffectRegistry.All.First(e => e.Properties.Count == 0)));
        Assert.Equal(steps, d.Vm.History.Items.Count);
        Assert.False(d.Window.FindControl<Button>("MaskLayerBtn")!.IsEnabled);

        // Selecting and picking colors is fine, and text brings a layer of its own.
        d.Drag("rect-select", 5, 5, 20, 20);
        Assert.False(d.Doc.Selection.IsEmpty);
        d.Click("Deselect_Click");
        TypeText(d, "Hi", 3, 3);
        Assert.Equal("a Folder 1(b Hi) c", Names(d.Doc));
        d.Doc.ActiveFolder = d.Doc.Folders[0];
        d.Click("AddLayer_Click");
        Assert.Equal("a Folder 1(b Hi Layer 5) c", Names(d.Doc));
        d.Drag("paintbrush", 5, 5, 20, 20);
        Assert.NotEqual(0, d.Doc.ActiveLayer.Surface[10, 10].A);
    });

    [Fact]
    public void AClosedFolder_IsSelectedInPlaceOfItsLayer_AndOpensWhenThatIsNeeded() => Run(d =>
    {
        NewLayers(d, "a b c d");
        Select(d, "b", "c");
        d.Click("NewFolder_Click");
        Select(d, "b");
        void Toggle() => d.Call("ToggleFolder_Click", new Border { DataContext = d.Vm.Layers.First(r => r.IsFolder) }, new Avalonia.Interactivity.RoutedEventArgs());
        var thumbnail = d.Vm.Layers.First(r => r.Name == "a").Thumbnail;
        Toggle();
        Assert.Equal("d Folder 1 a", RowNames(d));
        Assert.Same(d.Doc.Folders[0], d.Doc.ActiveFolder);
        Assert.Equal(1, Rows(d).SelectedIndex);
        Assert.Same(thumbnail, d.Vm.Layers.First(r => r.Name == "a").Thumbnail); // not drawn again
        d.Click("GoToLayerBelow_Click");
        Assert.Equal("a", d.Doc.ActiveItem.Name);
        d.Click("GoToTopLayer_Click");
        Assert.Equal("d", d.Doc.ActiveItem.Name);
        d.Click("MoveLayerDown_Click"); // past it, not into it
        Assert.Equal("a d Folder 1(b c)", Names(d.Doc));
        d.Click("Undo_Click");
        Toggle();
        d.Click("MoveLayerDown_Click");
        Assert.Equal("a Folder 1(b c d)", Names(d.Doc));
        d.Click("MoveLayerBottom_Click");
        Assert.Equal("a Folder 1(d b c)", Names(d.Doc));
        d.Click("MoveLayerBottom_Click");
        Assert.Equal("d a Folder 1(b c)", Names(d.Doc));

        // Something in a closed folder that becomes active opens it.
        d.Doc.Folders[0].Expanded = false;
        d.Doc.ActiveItem = d.Doc.Layers.First(l => l.Name == "b");
        d.Call("SelectActiveRow");
        Assert.Equal("Folder 1 >c >b a d", RowNames(d));
        Assert.Equal(2, Rows(d).SelectedIndex);
    });

    [Fact]
    public void LayerCommands_TakeTheWholeFolder_OrAllSelectedLayers() => Run(d =>
    {
        NewLayers(d, "a b c d");
        d.Doc.Layers[1].Surface.Fill(new RectI(0, 0, 10, 10), Red);
        d.Doc.Layers[2].Surface.Fill(new RectI(10, 0, 10, 10), Red);
        Select(d, "b", "c");
        d.Click("NewFolder_Click");
        d.Click("DuplicateLayer_Click");
        Assert.Equal("a Folder 1(b c) Folder 1 copy(b c) d", Names(d.Doc));
        d.Click("DeleteLayer_Click");
        Assert.Equal("a Folder 1(b c) d", Names(d.Doc));
        Select(d, "Folder 1");
        d.Click("FlipLayerH_Click");
        Assert.Equal((Red, Red, ColorBgra.White), (Shown(d.Doc, 35, 5), Shown(d.Doc, 25, 5), Shown(d.Doc, 5, 5)));
        d.Click("SelectLayerPixels_Click");
        Assert.Equal(new RectI(20, 0, 20, 10), d.Doc.Selection.GetBounds());
        d.Click("LayerViaCopy_Click"); // a picture of all of it
        Assert.Equal("a Folder 1(b c Folder 1 copy) d", Names(d.Doc));
        Assert.Equal((Red, Red), (d.Doc.ActiveLayer.Surface[25, 5], d.Doc.ActiveLayer.Surface[35, 5]));
        d.Click("Undo_Click");
        d.Drag("move-pixels", 20, 20, 20, 27);
        d.Call("CommitCurrentTool");
        Assert.Equal((ColorBgra.White, Red, Red), (Shown(d.Doc, 25, 5), Shown(d.Doc, 25, 12), Shown(d.Doc, 35, 12)));
        Assert.Same(d.Doc.Folders[0], d.Doc.ActiveFolder);
        d.Click("MergeLayerDown_Click");
        Assert.Equal("a Folder 1 d", Names(d.Doc));
        Assert.Empty(d.Doc.Folders);
        Assert.Equal(Red, Shown(d.Doc, 35, 12));
        Select(d, "d", "Folder 1");
        d.Click("MergeLayerDown_Click");
        Assert.Equal("a d", Names(d.Doc));
        Select(d, "d", "a");
        d.Click("DeleteLayer_Click");
        Assert.Contains("at least one layer", Status(d), StringComparison.Ordinal);
        for (int i = 0; d.Vm.History.CanUndo; i++) d.Click("Undo_Click");
        Assert.Equal("a", Names(d.Doc));
    });

    [Fact]
    public void RowsAreDraggedIntoAndOutOfFolders_WithTheMouse() => Run(d =>
    {
        d.Window.Show();
        d.Window.Width = 1400;
        d.Window.Height = 1300;
        NewLayers(d, "a b c d");
        void Click(string name, RawInputModifiers keys = RawInputModifiers.None)
        {
            var at = RowAt(d, name);
            d.Window.MouseDown(at, MouseButton.Left, keys);
            d.Window.MouseUp(at, MouseButton.Left, keys);
            Dispatcher.UIThread.RunJobs();
        }
        void DragRow(string name, string onto, double part)
        {
            var (from, to) = (RowAt(d, name), RowAt(d, onto, part));
            d.Window.MouseDown(from, MouseButton.Left);
            d.Window.MouseMove(from + new Point(0, 8 * Math.Sign(to.Y - from.Y)), RawInputModifiers.LeftMouseButton);
            d.Window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            d.Window.MouseUp(to, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        Click("b");
        Assert.Equal("b", d.Doc.ActiveItem.Name);
        Click("c", RawInputModifiers.Control);
        Assert.Equal(2, Rows(d).Selection.Count);
        d.Click("NewFolder_Click");
        Assert.Equal("a Folder 1(b c) d", Names(d.Doc));

        DragRow("a", "Folder 1", 0.5);
        Assert.Equal("Folder 1(b c a) d", Names(d.Doc));
        DragRow("a", "Folder 1", 0.1);
        Assert.Equal("Folder 1(b c) a d", Names(d.Doc));
        DragRow("d", "b", 0.9);
        Assert.Equal("Folder 1(d b c) a", Names(d.Doc));
        DragRow("Folder 1", "a", 0.2);
        Assert.Equal("a Folder 1(d b c)", Names(d.Doc));
        DragRow("Folder 1", "b", 0.2); // not into itself
        Assert.Equal("a Folder 1(d b c)", Names(d.Doc));
        // Two at once.
        Click("c");
        Click("d", RawInputModifiers.Control);
        DragRow("d", "a", 0.9);
        Assert.Equal("c d a Folder 1(b)".Split(' ').Order(), Names(d.Doc).Split(' ').Order());
        Assert.EndsWith("a Folder 1(b)", Names(d.Doc), StringComparison.Ordinal);
        Assert.False(d.Window.FindControl<Border>("LayerDropLine")!.IsVisible);
        // Ctrl+click on the only selected row must not leave nothing selected.
        Click("a");
        Click("a", RawInputModifiers.Control);
        Assert.Equal("a", d.Doc.ActiveItem.Name);
        Assert.Equal(1, Rows(d).Selection.Count);
    });

    [Fact]
    public void Clipping_IsSwitchedByTheMenu_AndNeedsSomethingBelow() => Run(d =>
    {
        NewLayers(d, "a b c");
        d.Doc.Layers[1].Surface.Fill(new RectI(5, 5, 10, 10), ColorBgra.Black);
        d.Doc.Layers[2].Surface.Fill(d.Doc.Layers[2].Surface.Bounds, Red);
        d.Click("ClipLayer_Click");
        Assert.True(d.Vm.Layers[0].IsClipped);
        Assert.Equal((Red, ColorBgra.White), (Shown(d.Doc, 8, 8), Shown(d.Doc, 30, 8)));
        d.Click("Undo_Click");
        Assert.Equal(Red, Shown(d.Doc, 30, 8));
        Select(d, "a");
        d.Click("ClipLayer_Click");
        Assert.False(d.Doc.Layers[0].Clipped);
        Assert.Contains("nothing below", Status(d), StringComparison.Ordinal);
    });

    [Fact]
    public void ThePropertiesOfAFolder_ComeWithPassThrough() => Headless.Run(() =>
    {
        var folder = new LayerFolder("Trees") { Opacity = 51, Visible = false };
        var dialog = new LayerPropertiesDialog(folder, animation: true);
        Assert.Equal(("Folder Properties", "Trees", null, (byte)51, false), (dialog.Title, dialog.LayerName, dialog.BlendMode, dialog.ResultOpacity, dialog.ResultVisible));
        folder.BlendMode = LayerBlendMode.Screen;
        Assert.Equal(LayerBlendMode.Screen, new LayerPropertiesDialog(folder).BlendMode);
        var layer = new Layer(4, 4, "x") { BlendMode = LayerBlendMode.Xor, Clipped = true };
        Assert.Equal((LayerBlendMode.Xor, true), (new LayerPropertiesDialog(layer).BlendMode!.Value, new LayerPropertiesDialog(layer).Clipped));
    });
}
