using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BitBrush.App.Dialogs;
using BitBrush.App.Services;
using BitBrush.Core;
using BitBrush.IO;
using BitBrush.Tools;
using Xunit;

namespace BitBrush.App.Tests;

/// <summary>Masks, text layers, guides, brush tips, save options and error handling in the real window.</summary>
public sealed partial class WorkflowTests
{
    private static ColorBgra Shown(Document doc, int x, int y)
    {
        using var flat = doc.Flatten();
        return flat[x, y];
    }

    private static string Status(Driver d) => d.Window.FindControl<TextBlock>("StatusMessage")!.Text ?? "";

    private static void TypeText(Driver d, string text, double x, double y)
    {
        d.Drag("text", x, y, x, y);
        ((TextTool)d.Vm.ActiveTool!).InsertText(d.Vm.Context, text);
        d.Call("CommitCurrentTool");
    }

    // ---- Masks ----

    [Fact]
    public void MaskButton_MakesAMaskOfTheSelection_ThatCanBePaintedOn() => Run(d =>
    {
        d.NewImage(60, 40);
        d.Click("AddLayer_Click");
        d.Doc.ActiveLayer.Surface.Fill(d.Doc.ActiveLayer.Surface.Bounds, Red);
        d.Drag("rect-select", 10, 10, 30, 30);
        d.Click("AddMask_Click");
        Assert.True(d.Doc.Selection.IsEmpty);
        Assert.Equal(Red, Shown(d.Doc, 20, 20));
        Assert.Equal(ColorBgra.White, Shown(d.Doc, 45, 20));
        var row = d.Vm.Layers[0];
        Assert.True(row is { HasMask: true, IsEditingMask: true, IsEditingPicture: false });
        Assert.NotNull(row.MaskThumbnail);

        // White paint on the mask uncovers more of the layer; the picture itself stays as it is.
        d.Call("SetPrimary", ColorBgra.White, true);
        d.Options.BrushWidth = 8;
        d.Drag("paintbrush", 40, 20, 50, 20);
        Assert.Equal(Red, Shown(d.Doc, 45, 20));
        Assert.All(d.Doc.ActiveLayer.Surface.Pixels, c => Assert.Equal(Red, c));

        d.Click("Undo_Click");
        Assert.Equal(ColorBgra.White, Shown(d.Doc, 45, 20));
        d.Click("Undo_Click");
        Assert.Null(d.Doc.ActiveLayer.Mask);
        Assert.False(d.Vm.Layers[0].HasMask);
        Assert.Equal(new RectI(10, 10, 20, 20), d.Doc.Selection.GetBounds());
    });

    [Fact]
    public void ApplyingAMask_LooksTheSame_AndDeletingItShowsEverything() => Run(d =>
    {
        d.NewImage(40, 30);
        d.Click("AddLayer_Click");
        d.Doc.ActiveLayer.Surface.Fill(d.Doc.ActiveLayer.Surface.Bounds, Red);
        d.Drag("ellipse-select", 5, 5, 30, 25);
        d.Click("AddMask_Click");
        using var before = d.Doc.Flatten();
        d.Click("ApplyMask_Click");
        Assert.Null(d.Doc.ActiveLayer.Mask);
        using (var after = d.Doc.Flatten()) Assert.Equal(before.Pixels, after.Pixels);
        d.Click("Undo_Click");
        d.Click("DeleteMask_Click");
        Assert.Equal(Red, Shown(d.Doc, 1, 1));
    });

    // ---- Locked transparency ----

    [Fact]
    public void LockedTransparency_HoldsForCommandsAndEffects() => Run(d =>
    {
        d.NewImage(40, 30);
        d.Click("AddLayer_Click");
        var layer = d.Doc.ActiveLayer;
        layer.Surface.Fill(new RectI(5, 5, 10, 10), Red);
        d.Click("LockTransparency_Click");
        Assert.True(d.Vm.Layers[0].IsLocked);

        d.Click("SelectAll_Click");
        d.Click("EraseSelection_Click");
        Assert.Equal(Red, layer.Surface[8, 8]);
        Assert.Contains("locked", Status(d), StringComparison.Ordinal);

        var blue = ColorBgra.FromArgb(255, 10, 20, 230);
        d.Call("SetPrimary", blue, true);
        d.Click("FillSelection_Click");
        Assert.Equal(blue, layer.Surface[8, 8]);
        Assert.Equal(0, layer.Surface[25, 25].A);

        d.Call("CommitEffectResult", d.Vm, layer, "Test", new Surface(40, 30, ColorBgra.White));
        Assert.Equal(ColorBgra.White, layer.Surface[8, 8]);
        Assert.Equal(0, layer.Surface[25, 25].A);

        while (layer.LockTransparency) d.Click("Undo_Click");
        Assert.Equal(Red, layer.Surface[8, 8]);
        d.Click("EraseSelection_Click");
        Assert.Equal(0, layer.Surface[8, 8].A);
    });

    // ---- Text layers ----

    [Fact]
    public void Text_AppearsAsALayer_AndUndoRemovesItsRow() => Run(d =>
    {
        d.NewImage(200, 80);
        TypeText(d, "Hello", 20, 20);
        Assert.Equal(2, d.Vm.Layers.Count);
        Assert.True(d.Vm.Layers[0] is { IsText: true, Name: "Hello" });
        Assert.Equal(0, d.Window.FindControl<ListBox>("LayerList")!.SelectedIndex);
        d.Click("Undo_Click");
        Assert.Single(d.Vm.Layers);
        d.Click("Redo_Click");
        Assert.Equal("Hello", d.Vm.Layers[0].Name);
        d.Click("RasterizeText_Click");
        Assert.False(d.Vm.Layers[0].IsText);
    });

    /// <summary>
    /// After the image has been turned, cropped or enlarged, opening the text draws it anew from its description.
    /// That has to look like the pixels that were transformed, or the text would jump when it is edited.
    /// </summary>
    [Theory]
    [InlineData("right")]
    [InlineData("left")]
    [InlineData("half")]
    [InlineData("crop")]
    [InlineData("double")]
    [InlineData("shrunk by hand")]
    [InlineData("turned by hand")]
    public void TransformedText_ReopensInTheSamePlace(string change) => Run(d =>
    {
        d.NewImage(220, 140);
        d.Options.FontSize = 40;
        d.Options.BrushTip = BrushTip.Round;
        TypeText(d, "Rag", 40, 30);
        switch (change)
        {
            case "right": d.Click("RotateImageCw_Click"); break;
            case "left": d.Click("RotateImageCcw_Click"); break;
            case "half": d.Click("RotateImage180_Click"); break;
            case "crop":
                d.Doc.SetSelection(SelectionMask.FromRectangle(220, 140, new RectI(20, 10, 180, 120), SelectionRenderingQuality.Aliased));
                d.Click("CropToSelection_Click");
                break;
            case "shrunk by hand":
                Assert.Equal(1, d.Doc.ActiveLayerIndex);
                d.Drag("move-pixels", 220, 140, 220 * 0.7, 140 * 0.7);
                d.Call("CommitCurrentTool");
                Assert.Equal(28, d.Doc.Layers[1].Text!.FontSize, 1);
                break;
            case "turned by hand":
                d.Drag("move-pixels", 160, 70, 150, 95, PointerButton.Right);
                d.Call("CommitCurrentTool");
                Assert.InRange(d.Doc.Layers[1].Text!.AngleDegrees, 30, 33);
                break;
            default:
                DocumentTransforms.ApplyResize(d.Doc, 440, 280, DocumentTransforms.Resample(
                    d.Doc.Layers.Select(l => (l.Surface, l.Mask?.Surface)), s => Resampler.Resample(s, 440, 280, ResamplingAlgorithm.AdaptiveBestQuality)));
                break;
        }
        var layer = d.Doc.Layers[1];
        Assert.NotNull(layer.Text);
        var transformed = layer.Surface.Clone();
        d.Call("ActivateTool", "text");
        ((TextTool)d.Vm.ActiveTool!).Edit(d.Vm.Context, layer);
        // Compared by place and extent: resized pixels are softer than newly drawn letters, so they never match exactly.
        var (was, now) = (Place(transformed), Place(layer.Surface));
        string moved = $"\"{change}\": {was} became {now}";
        Assert.True(was.Ink > 100, "There is no text to compare.");
        Assert.True(Math.Abs(was.X - now.X) < 0.6 && Math.Abs(was.Y - now.Y) < 0.6, moved);
        Assert.InRange(now.Ink / was.Ink, 0.9, 1.1); // fonts draw thinner stems at small sizes
        Assert.True(Math.Abs(was.Box.X - now.Box.X) <= 1 && Math.Abs(was.Box.Y - now.Box.Y) <= 1
            && Math.Abs(was.Box.Right - now.Box.Right) <= 1 && Math.Abs(was.Box.Bottom - now.Box.Bottom) <= 1, moved);
        d.Call("CancelCurrentTool");
    });

    /// <summary>Center of gravity, amount and outline of what is on a surface.</summary>
    private static (double X, double Y, double Ink, RectI Box) Place(Surface s)
    {
        double sx = 0, sy = 0, ink = 0;
        int left = s.Width, top = s.Height, right = 0, bottom = 0;
        for (int y = 0; y < s.Height; y++)
        {
            for (int x = 0; x < s.Width; x++)
            {
                double a = s[x, y].A / 255.0;
                (sx, sy, ink) = (sx + a * x, sy + a * y, ink + a);
                if (a < 0.3) continue;
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x + 1), Math.Max(bottom, y + 1));
            }
        }
        return (sx / ink, sy / ink, ink, RectI.FromLtrb(left, top, right, bottom));
    }

    // ---- Guides ----

    private static void Raise(object source, string name, params object[] arguments)
        => (source.GetType().GetField(name, Any)!.GetValue(source) as Delegate)?.DynamicInvoke(arguments);

    [Fact]
    public void Guides_AreDraggedOutOfTheRuler_Moved_AndThrownAway() => Run(d =>
    {
        d.NewImage(200, 100);
        var canvas = d.Window.FindControl<Controls.CanvasControl>("Canvas")!;
        var ruler = d.Window.FindControl<Controls.RulerControl>("HRuler")!;
        Point At(double x, double y) { var (sx, sy) = canvas.ImageToScreen(x, y); return new Point(sx, sy); }
        void Drag(Point from, Point to)
        {
            Raise(ruler, "GuidePressed", from);
            Raise(ruler, "GuideMoved", to);
            Raise(ruler, "GuideReleased");
        }
        Drag(new Point(At(50, 0).X, -5), At(50, 40));
        Assert.Equal(new[] { new Guide(false, 40) }, d.Doc.Guides);
        Assert.True(d.Doc.IsDirty);
        d.Click("CenterGuides_Click");
        Assert.Equal(3, d.Doc.Guides.Count);

        // The upright guide has its mark on this ruler.
        Drag(new Point(At(100, 0).X, -5), new Point(At(60, 0).X, -5));
        Assert.Contains(new Guide(true, 60), d.Doc.Guides);
        Assert.DoesNotContain(new Guide(true, 100), d.Doc.Guides);
        Drag(new Point(At(60, 0).X, -5), new Point(At(-30, 0).X, -5));
        Assert.DoesNotContain(d.Doc.Guides, g => g.Vertical);
        d.Click("Undo_Click");
        Assert.Contains(new Guide(true, 60), d.Doc.Guides);

        // Tools align to it, unless that is switched off.
        d.Drag("rect-select", 10, 10, 62, 38);
        Assert.Equal(new RectI(10, 10, 50, 30), d.Doc.Selection.GetBounds());
        d.Window.FindControl<MenuItem>("SnapGuidesMenu")!.IsChecked = false;
        d.Click("Snapping_Click");
        d.Drag("rect-select", 10, 10, 62, 38);
        Assert.Equal(new RectI(10, 10, 52, 28), d.Doc.Selection.GetBounds());
        d.Window.FindControl<MenuItem>("SnapGuidesMenu")!.IsChecked = true;
        d.Click("Snapping_Click");
        d.Click("ClearGuides_Click");
        Assert.Empty(d.Doc.Guides);
    });

    // ---- Brush tips and symmetry ----

    [Fact]
    public void ABrushTip_BringsAngleAndSpacing_InPlaceOfHardness() => Run(d =>
    {
        string[] Labels() => d.Window.FindControl<Panel>("OptionsBar")!.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
        d.Call("ActivateTool", "paintbrush");
        d.Window.UpdateLayout();
        Assert.Contains("Hardness", Labels());
        d.Options.BrushTip = "chalk";
        d.Options.Symmetry = SymmetryMode.Radial;
        d.Call("BuildOptionsBar");
        d.Window.UpdateLayout();
        Assert.DoesNotContain("Hardness", Labels());
        Assert.Contains("Angle", Labels());
        Assert.Contains("Parts", Labels());
    });

    [Fact]
    public void OwnBrushTips_AreKeptInAFolder() => Headless.Run(() =>
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "tips-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var picture = new Surface(30, 30);
            picture.Fill(new RectI(5, 5, 12, 20), Red);
            var store = new BrushTipStore(folder);
            var tip = store.Add("My/tip..", picture)!;
            Assert.Equal("My tip", tip.Name);
            Assert.Equal("My tip 2", store.Add("My tip", picture)!.Name);
            using var nothing = new Surface(30, 30);
            Assert.Null(store.Add("Nothing", nothing));

            File.WriteAllText(Path.Combine(folder, "broken.png"), "this is no picture");
            var later = new BrushTipStore(folder);
            Assert.Equal(tip.Mask, later.Find(tip.Id)!.Mask);
            Assert.Equal(2, later.All.Count(t => BrushTipStore.IsOwn(t.Id)));
            later.Delete(tip.Id);
            Assert.Null(later.Find(tip.Id));
            Assert.False(File.Exists(Path.Combine(folder, "My tip.png")));
            later.Delete("chalk"); // those of the app stay
            Assert.NotNull(later.Find("chalk"));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public void ANewSession_DoesNotStartWithSymmetryOrDistortion()
    {
        var store = new Dictionary<string, string>();
        ToolOptionsStore.Save(new ToolOptions { Symmetry = SymmetryMode.Quarters, MoveHandles = MoveHandleAction.Distort, BrushTip = "star", BrushSpacing = 40 }, store);
        store["SymmetrySegments"] = "9999";
        var loaded = new ToolOptions();
        ToolOptionsStore.Load(loaded, store);
        Assert.Equal((SymmetryMode.Off, MoveHandleAction.Resize), (loaded.Symmetry, loaded.MoveHandles));
        Assert.Equal(("star", 40, 32), (loaded.BrushTip, loaded.BrushSpacing, loaded.SymmetrySegments));
    }

    // ---- Saving ----

    [Fact]
    public void GifOptions_OfferAnAnimation_AndChooseItForFrames() => Headless.Run(() =>
    {
        var gif = FileTypeRegistry.Find("gif")!;
        using var doc = new Document(20, 10);
        Assert.False((bool)typeof(MainWindow).GetMethod("HasSaveOptions", Any)!.Invoke(null, new object[] { gif, doc })!);
        doc.AddLayer(new Layer(20, 10, "two", Red), 1);
        Assert.True((bool)typeof(MainWindow).GetMethod("HasSaveOptions", Any)!.Invoke(null, new object[] { gif, doc })!);
        Assert.False(new SaveOptionsDialog(gif, doc).Options.Animate);

        (doc.Layers[0].FrameDelay, doc.Layers[1].FrameDelay) = (250, 80);
        var options = new SaveOptionsDialog(gif, doc).Options;
        Assert.True(options is { Animate: true, Loop: true, SameDelay: false, FrameDelay: 250 });
        using var file = new MemoryStream();
        gif.Write(file, doc, options);
        file.Position = 0;
        using var back = gif.Read(file).Document;
        Assert.Equal(new[] { 250, 80 }, back.Layers.Select(l => l.FrameDelay));
        // Opened as an animation, it is saved as one again without choosing anything.
        Assert.True(new SaveOptionsDialog(gif, back).Options.Animate);
        // Only a GIF can hold one.
        Assert.False(new SaveOptionsDialog(FileTypeRegistry.Find("png")!, back).Options.Animate);
    });

    // ---- Unexpected errors ----

    [Fact]
    public void AnUnexpectedError_IsLogged_AndTheImageIsSavedForRecovery() => Run(d =>
    {
        Assert.StartsWith(AppContext.BaseDirectory, CrashLog.Folder, StringComparison.Ordinal);
        typeof(MainWindow).GetField("_errorShown", Any)!.SetValue(d.Window, true); // no message box in the test
        d.Drag("paintbrush", 20, 20, 60, 50);
        Assert.True(d.Window.HandleUnexpectedError(new InvalidOperationException("test error 4711")));
        string log = File.ReadAllText(CrashLog.FilePath);
        Assert.Contains("test error 4711", log, StringComparison.Ordinal);
        Assert.Contains("BitBrushLX", log, StringComparison.Ordinal);
        using (var recovered = ImageIO.Load(d.Vm.RecoveryPath!).Document)
            Assert.Equal(d.Doc.ActiveLayer.Surface.Pixels, recovered.ActiveLayer.Surface.Pixels);

        // An error that comes back at once every time must not keep a broken app alive for ever.
        int survived = 0;
        while (survived < 20 && d.Window.HandleUnexpectedError(new InvalidOperationException("again"))) survived++;
        Assert.InRange(survived, 3, 6);
        d.Call("DeleteRecovery", d.Vm);
    });

    [Fact]
    public void TheErrorLog_DoesNotGrowForEver() => Headless.Run(() =>
    {
        string old = CrashLog.Folder;
        CrashLog.Folder = Path.Combine(AppContext.BaseDirectory, "log-" + Guid.NewGuid().ToString("N"));
        try
        {
            for (int i = 0; i < 12; i++) CrashLog.Write(new InvalidOperationException(new string('x', 40_000)), $"round {i}");
            string log = File.ReadAllText(CrashLog.FilePath);
            Assert.InRange(log.Length, 40_000, 400_000);
            Assert.Contains("round 11", log, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(CrashLog.Folder, recursive: true);
            CrashLog.Folder = old;
        }
    });
}
