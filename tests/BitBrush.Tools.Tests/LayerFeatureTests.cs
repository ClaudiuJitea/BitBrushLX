using BitBrush.Core;
using BitBrush.History;
using Xunit;

namespace BitBrush.Tools.Tests;

/// <summary>Locked transparency, masks, text layers, snapping, distortion, symmetry and brush tips.</summary>
public sealed class LayerFeatureTests
{
    private static readonly ColorBgra Red = ColorBgra.FromArgb(255, 220, 20, 20);
    private static readonly ColorBgra Blue = ColorBgra.FromArgb(255, 20, 40, 220);
    private static readonly ColorBgra Green = ColorBgra.FromArgb(255, 20, 160, 40);
    private static readonly ColorBgra Yellow = ColorBgra.FromArgb(255, 230, 210, 30);

    private static (Document Document, ToolContext Context, HistoryStack History) Make(int size = 64, ColorBgra? fill = null, SnapLines? snap = null)
    {
        var doc = new Document(size, size);
        doc.Layers[0].ReplaceSurface(new Surface(size, size, fill ?? ColorBgra.White));
        var history = new HistoryStack(16 * 1024 * 1024);
        var context = new ToolContext
        {
            Document = doc,
            Options = new ToolOptions { FontSize = 8, BrushHardness = 100 },
            History = history,
            SnapLines = () => snap,
            FindBrushTip = id => BrushTip.BuiltIn.FirstOrDefault(t => t.Id == id),
            TextRasterizer = r => new Surface(r.Text.Length * 5, 6, r.Color),
            TextMeasurer = (r, caret) => new TextMetrics(Math.Max(1, r.Text.Length * 5), 6, caret * 5, 0, 6),
            PrimaryColor = Red,
        };
        return (doc, context, history);
    }

    private static void Drag(ITool tool, ToolContext context, double x0, double y0, double x1, double y1, bool ctrl = false, bool shift = false)
    {
        tool.Begin(context, new PointerInput(x0, y0, PointerButton.Left, Shift: shift, Ctrl: ctrl));
        for (int i = 1; i <= 4; i++)
            tool.Move(context, new PointerInput(x0 + (x1 - x0) * i / 4, y0 + (y1 - y0) * i / 4, PointerButton.Left, Shift: shift, Ctrl: ctrl));
        tool.End(context, new PointerInput(x1, y1, PointerButton.Left, Shift: shift, Ctrl: ctrl));
    }

    private static ITool Tool(string id) => id switch
    {
        "brush" => new PaintBrushTool(),
        "pencil" => new PencilTool(),
        "eraser" => new EraserTool(),
        "bucket" => new PaintBucketTool(),
        "gradient" => new GradientTool(),
        "clone" => new CloneStampTool(),
        "recolor" => new RecolorTool(),
        "shapes" => new ShapesTool(),
        "line" => new LineCurveTool(),
        _ => throw new ArgumentException(id),
    };

    // ---- Locked transparency ----

    /// <summary>A picture with every kind of transparency: none, all and a soft edge in between.</summary>
    private static void FillWithSoftDisc(Surface s)
    {
        for (int y = 0; y < s.Height; y++)
            for (int x = 0; x < s.Width; x++)
                s[x, y] = Blue.WithAlpha((byte)Math.Clamp((22 - Math.Sqrt((x - 32) * (x - 32) + (y - 32) * (y - 32))) * 25, 0, 255));
    }

    [Theory]
    [InlineData("brush", true)]
    [InlineData("pencil", true)]
    [InlineData("eraser", false)]
    [InlineData("bucket", true)]
    [InlineData("gradient", true)]
    [InlineData("clone", false)]
    [InlineData("recolor", false)]
    [InlineData("shapes", true)]
    [InlineData("line", true)]
    public void LockedTransparency_NeverChanges_WithAnyTool(string id, bool paints)
    {
        var (doc, context, history) = Make();
        var layer = doc.ActiveLayer;
        FillWithSoftDisc(layer.Surface);
        layer.LockTransparency = true;
        context.Options.BrushWidth = 14;
        context.Options.ShapeDrawType = ShapeDrawType.Both;
        context.Options.PenWidth = 5;
        using var before = layer.Surface.Clone();
        var tool = Tool(id);
        if (id == "clone") tool.Begin(context, new PointerInput(20, 20, PointerButton.Left, Ctrl: true));
        Drag(tool, context, 4, 28, 60, 40);
        (tool as IPendingCommitTool)?.Commit(context);

        bool colored = false;
        for (int i = 0; i < before.Pixels.Length; i++)
        {
            Assert.Equal(before.Pixels[i].A, layer.Surface.Pixels[i].A);
            // Nothing of the paint may hide in invisible pixels either: it would appear once they are unlocked.
            if (before.Pixels[i].A == 0) Assert.Equal(before.Pixels[i], layer.Surface.Pixels[i]);
            colored |= before.Pixels[i].A > 0 && before.Pixels[i] != layer.Surface.Pixels[i];
        }
        if (paints) Assert.True(colored, "The tool painted nothing at all.");
        while (history.Undo()) { }
        Assert.Equal(before.Pixels, layer.Surface.Pixels);
    }

    // ---- Masks ----

    [Fact]
    public void PaintingOnAMask_HidesTheLayer_AndLeavesItsPixelsAlone()
    {
        var (doc, context, history) = Make();
        doc.AddLayer(new Layer(64, 64, "top", Blue), 1);
        var layer = doc.ActiveLayer;
        layer.Mask = new Layer(64, 64, "Mask", ColorBgra.White);
        layer.EditMask = true;
        context.PrimaryColor = ColorBgra.Black;
        context.Options.BrushWidth = 10;
        Drag(new PaintBrushTool(), context, 10, 32, 50, 32);

        using (var flat = doc.Flatten())
        {
            Assert.Equal(ColorBgra.White, flat[30, 32]); // what is below shows through
            Assert.Equal(Blue, flat[30, 10]);
        }
        Assert.All(layer.Surface.Pixels, c => Assert.Equal(Blue, c));
        history.Undo();
        using (var flat = doc.Flatten()) Assert.Equal(Blue, flat[30, 32]);
    }

    // ---- Text layers ----

    private static TextTool Type(ToolContext context, string text, double x = 10, double y = 20)
    {
        var tool = new TextTool();
        tool.Begin(context, new PointerInput(x, y, PointerButton.Left));
        tool.End(context, new PointerInput(x, y, PointerButton.Left));
        tool.InsertText(context, text);
        return tool;
    }

    [Fact]
    public void Text_GetsItsOwnLayer_WhichUndoTakesAway()
    {
        var (doc, context, history) = Make();
        Type(context, "Hello").Commit(context);
        Assert.Equal(2, doc.LayerCount);
        Assert.Equal(1, doc.ActiveLayerIndex);
        Assert.Equal("Hello", doc.ActiveLayer.Name);
        Assert.Equal("Hello", doc.ActiveLayer.Text!.Content);
        Assert.Equal((10, 20), (doc.ActiveLayer.Text.X, doc.ActiveLayer.Text.Y));
        Assert.Equal(Red, doc.ActiveLayer.Surface[12, 22]);
        Assert.All(doc.Layers[0].Surface.Pixels, c => Assert.Equal(ColorBgra.White, c));
        Assert.Single(history.Items);

        history.Undo();
        Assert.Equal((1, 0), (doc.LayerCount, doc.ActiveLayerIndex));
        history.Redo();
        Assert.Equal("Hello", doc.ActiveLayer.Text!.Content);
    }

    [Fact]
    public void CancelledOrEmptyText_LeavesNoLayerAndNoHistory()
    {
        var (doc, context, history) = Make();
        Type(context, "Hello").Cancel(context);
        Assert.Equal((1, 0), (doc.LayerCount, doc.ActiveLayerIndex));
        var empty = new TextTool();
        empty.Begin(context, new PointerInput(5, 5, PointerButton.Left));
        empty.End(context, new PointerInput(5, 5, PointerButton.Left));
        empty.Commit(context);
        Assert.Equal(1, doc.LayerCount);
        Assert.Empty(history.Items);
    }

    /// <summary>Light text on the light mask one has just added would be invisible.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TextWhileAMaskIsEdited_GetsItsOwnLayer_UnlessThatIsSwitchedOff(bool ownLayer)
    {
        var (doc, context, _) = Make();
        doc.ActiveLayer.Mask = new Layer(64, 64, "Mask", ColorBgra.White);
        doc.ActiveLayer.EditMask = true;
        context.Options.TextOwnLayer = ownLayer;
        Type(context, "Hello").Cancel(context);
        Assert.True(doc.ActiveLayer.EditMask); // back to what one was doing
        Type(context, "Hello").Commit(context);
        Assert.Equal(ownLayer ? 2 : 1, doc.LayerCount);
        Assert.Equal(ownLayer ? ColorBgra.White : Red, doc.Layers[0].Mask!.Surface[12, 22]);
        using var flat = doc.Flatten();
        Assert.Equal(ownLayer, flat[12, 22] == Red);
    }

    [Fact]
    public void ClickingAText_OpensItAgain_WithItsOwnStyle()
    {
        var (doc, context, history) = Make();
        context.Options.FontBold = true;
        context.Options.FontSize = 9;
        Type(context, "One").Commit(context);
        // Something else in between, with other settings.
        doc.ActiveLayerIndex = 0;
        context.Options.FontBold = false;
        context.Options.FontSize = 30;
        context.PrimaryColor = Blue;

        var tool = new TextTool();
        bool styleLoaded = false;
        tool.StyleLoaded = () => styleLoaded = true;
        tool.Begin(context, new PointerInput(12, 22, PointerButton.Left));
        tool.End(context, new PointerInput(12, 22, PointerButton.Left));
        Assert.True(styleLoaded);
        Assert.Equal(("One", true, 9.0), (context.Options.TextContent, context.Options.FontBold, context.Options.FontSize));
        Assert.Equal(1, doc.ActiveLayerIndex);
        tool.InsertText(context, "s");
        tool.Commit(context);

        Assert.Equal(2, doc.LayerCount);
        Assert.Equal("Ones", doc.ActiveLayer.Text!.Content);
        Assert.Equal("Ones", doc.ActiveLayer.Name);
        Assert.Equal(Red, doc.ActiveLayer.Surface[28, 22]); // the fourth letter, in the color of the text
        Assert.Equal(2, history.Items.Count);
        history.Undo();
        Assert.Equal(("One", "One"), (doc.Layers[1].Text!.Content, doc.Layers[1].Name));
        Assert.Equal(0, doc.Layers[1].Surface[28, 22].A);
    }

    [Fact]
    public void LookingAtAText_WithoutAChange_IsNoHistoryStep()
    {
        var (doc, context, history) = Make();
        Type(context, "Hello").Commit(context);
        using var before = doc.ActiveLayer.Surface.Clone();
        var tool = new TextTool();
        tool.Edit(context, doc.ActiveLayer);
        tool.Commit(context);
        Assert.Single(history.Items);
        Assert.NotNull(doc.ActiveLayer.Text);
        Assert.Equal(before.Pixels, doc.ActiveLayer.Surface.Pixels);
    }

    [Fact]
    public void PaintingOnAText_MakesItPixels_AndUndoMakesItTextAgain()
    {
        var (doc, context, history) = Make();
        Type(context, "Hello").Commit(context);
        Drag(new PaintBrushTool(), context, 10, 40, 40, 40);
        Assert.Null(doc.ActiveLayer.Text);
        history.Undo();
        Assert.Equal("Hello", doc.ActiveLayer.Text!.Content);
        history.Redo();
        Assert.Null(doc.ActiveLayer.Text);
    }

    [Fact]
    public void MovedText_IsStillText_AtItsNewPlace()
    {
        var (doc, context, history) = Make();
        Type(context, "Hello").Commit(context);
        var move = new MovePixelsTool();
        Drag(move, context, 32, 32, 37, 25);
        move.Commit(context);
        var text = doc.ActiveLayer.Text!;
        Assert.Equal((15, 13, 0), (text.X, text.Y, text.AngleDegrees));
        Assert.Equal(Red, doc.ActiveLayer.Surface[15, 13]);
        // Opened again, it must not jump.
        using var before = doc.ActiveLayer.Surface.Clone();
        new TextTool().Edit(context, doc.ActiveLayer);
        Assert.Equal(before.Pixels, doc.ActiveLayer.Surface.Pixels);
        history.Undo();
        Assert.Equal((10, 20), (doc.ActiveLayer.Text!.X, doc.ActiveLayer.Text.Y));
    }

    [Fact]
    public void MovingASelectionOverNothing_LeavesTheTextAlone()
    {
        var (doc, context, history) = Make();
        Type(context, "Hello").Commit(context);
        doc.SetSelection(SelectionMask.FromRectangle(64, 64, new RectI(2, 40, 10, 10), SelectionRenderingQuality.Aliased));
        var move = new MovePixelsTool();
        Drag(move, context, 6, 44, 20, 50);
        move.Commit(context);
        Assert.NotNull(doc.ActiveLayer.Text);
        history.Undo();
        Assert.NotNull(doc.ActiveLayer.Text);

        // With letters in it, a part of the text goes elsewhere: these are pixels then, until the step is undone.
        doc.SetSelection(SelectionMask.FromRectangle(64, 64, new RectI(8, 18, 10, 10), SelectionRenderingQuality.Aliased));
        Drag(move, context, 12, 22, 20, 50);
        move.Commit(context);
        Assert.Null(doc.ActiveLayer.Text);
        history.Undo();
        Assert.NotNull(doc.ActiveLayer.Text);
    }

    // ---- Snapping ----

    [Fact]
    public void SnapLines_TakeTheNearestLineWithinReach()
    {
        var lines = new SnapLines(new double[] { 10, 13 }, new double[] { 50 }, 4);
        Assert.Equal((13, 20), lines.Point(12, 20));
        Assert.Equal((13.0, null), (lines.HitX, lines.HitY));
        Assert.Equal((10, 50), lines.Point(10.5, 47));
        Assert.Equal((20, 20), lines.Point(20, 20));
        Assert.Null(lines.HitX);
        // A box can meet a line with either side or its middle: here the middle, at 11, is nearest to 10.
        Assert.Equal((-1, 0), lines.Box(1, 100, 21, 120));
        // The right side, at 11, is nearer to 10 than to 13; the top moves up to 50.
        Assert.Equal((-1, -3), lines.Box(-9, 53, 11, 73));
    }

    [Fact]
    public void Selections_AndShapes_AlignToAGuide()
    {
        var (doc, context, _) = Make(snap: new SnapLines(new double[] { 20 }, new double[] { 40 }, 3));
        Drag(new RectangleSelectTool(), context, 4, 4, 18, 42);
        Assert.Equal(new RectI(4, 4, 16, 36), doc.Selection.GetBounds());

        doc.SetSelection(SelectionMask.EmptyFor(64, 64));
        context.Options.ShapeDrawType = ShapeDrawType.Interior;
        context.Options.Antialiasing = false;
        var shapes = new ShapesTool();
        Drag(shapes, context, 4, 4, 18, 42);
        shapes.Commit(context);
        Assert.Equal(Red, doc.ActiveLayer.Surface[19, 39]);
        Assert.Equal(ColorBgra.White, doc.ActiveLayer.Surface[20, 39]);
        Assert.Equal(ColorBgra.White, doc.ActiveLayer.Surface[19, 40]);
    }

    [Fact]
    public void MovedPixels_AlignToAGuide_AndStayOnTheGrid()
    {
        var (doc, context, _) = Make(snap: new SnapLines(new[] { 40.0 }, Array.Empty<double>(), 3));
        doc.ActiveLayer.Surface.Fill(new RectI(4, 4, 10, 10), Blue);
        doc.SetSelection(SelectionMask.FromRectangle(64, 64, new RectI(4, 4, 10, 10), SelectionRenderingQuality.Aliased));
        var move = new MovePixelsTool();
        Drag(move, context, 8, 8, 32, 8); // the right side would end at 38
        move.Commit(context);
        Assert.Equal(new RectI(30, 4, 10, 10), doc.Selection.GetBounds());
        Assert.Equal(Blue, doc.ActiveLayer.Surface[39, 8]);
        Assert.Equal(ColorBgra.White, doc.ActiveLayer.Surface[40, 8]);
    }

    // ---- Distorting ----

    /// <summary>Four colored quarters at (16, 16)-(48, 48), selected.</summary>
    private static Surface Quarters(Document doc)
    {
        var s = doc.ActiveLayer.Surface;
        s.Fill(new RectI(16, 16, 16, 16), Red);
        s.Fill(new RectI(32, 16, 16, 16), Blue);
        s.Fill(new RectI(16, 32, 16, 16), Green);
        s.Fill(new RectI(32, 32, 16, 16), Yellow);
        doc.SetSelection(SelectionMask.FromRectangle(64, 64, new RectI(16, 16, 32, 32), SelectionRenderingQuality.Aliased));
        return s;
    }

    [Fact]
    public void CtrlDraggingACorner_TakesOnlyThatCornerAlong()
    {
        var (doc, context, history) = Make();
        var s = Quarters(doc);
        using var before = s.Clone();
        var move = new MovePixelsTool();
        Drag(move, context, 48, 48, 60, 60, ctrl: true);
        move.Commit(context);
        Assert.Equal(Red, s[17, 17]);
        Assert.Equal(Blue, s[46, 17]);
        Assert.Equal(Green, s[17, 46]);
        Assert.Equal(Yellow, s[57, 57]);
        Assert.Equal(ColorBgra.White, s[56, 20]);
        // In perspective the quarters meet where the diagonals of the new shape cross, x = y and x + y = 64: at (32, 32).
        // Simply stretched they would meet at the average of the corners, (35, 35).
        Assert.Equal(Red, s[30, 30]);
        Assert.Equal(Yellow, s[33, 33]);
        Assert.Equal(255, doc.Selection[57, 57]);
        Assert.Equal(0, doc.Selection[56, 20]);
        history.Undo();
        Assert.Equal(before.Pixels, s.Pixels);
    }

    [Fact]
    public void CtrlDraggingAnEdge_Skews()
    {
        var (doc, context, _) = Make();
        var s = Quarters(doc);
        var move = new MovePixelsTool();
        Drag(move, context, 32, 16, 42, 20, ctrl: true); // sideways only: the 4 px down do not count
        move.Commit(context);
        Assert.Equal(Red, s[27, 17]);
        Assert.Equal(Blue, s[56, 17]);
        Assert.NotEqual(Red, s[18, 17]);
        Assert.Equal(Green, s[17, 47]);
        Assert.Equal(Yellow, s[46, 47]);
        Assert.Equal(ColorBgra.White, s[30, 14]);
    }

    [Fact]
    public void Perspective_NarrowsOneSideEvenly()
    {
        var (doc, context, _) = Make();
        var s = Quarters(doc);
        context.Options.MoveHandles = MoveHandleAction.Perspective;
        var move = new MovePixelsTool();
        Drag(move, context, 16, 16, 24, 16);
        move.Commit(context);
        for (int y = 17; y < 47; y++)
        {
            double inset = 8 * (48 - (y + 0.5)) / 32;
            Assert.Equal(0, doc.Selection[(int)(16 + inset) - 2, y]);
            Assert.Equal(255, doc.Selection[(int)(16 + inset) + 2, y]);
            // Left and right are mirror images.
            for (int x = 14; x < 32; x++) Assert.InRange(doc.Selection[x, y] - doc.Selection[63 - x, y], -1, 1);
        }
        Assert.Equal(Red, s[28, 18]);
        Assert.Equal(Blue, s[35, 18]);
    }

    [Fact]
    public void DistortingBeyondItsOwnEdge_KeepsTheLastPossibleShape()
    {
        var (doc, context, _) = Make();
        var s = Quarters(doc);
        var move = new MovePixelsTool();
        Drag(move, context, 48, 48, 2, 2, ctrl: true);
        move.Commit(context);
        Assert.Equal(Blue, s[44, 18]);
        Assert.False(doc.Selection.IsEmpty);
    }

    // ---- Symmetry ----

    [Theory]
    [InlineData("brush", SymmetryMode.LeftRight)]
    [InlineData("brush", SymmetryMode.TopBottom)]
    [InlineData("brush", SymmetryMode.Quarters)]
    [InlineData("brush", SymmetryMode.Radial)]
    [InlineData("eraser", SymmetryMode.Quarters)]
    [InlineData("eraser", SymmetryMode.Radial)]
    [InlineData("pencil", SymmetryMode.LeftRight)]
    [InlineData("pencil", SymmetryMode.TopBottom)]
    [InlineData("pencil", SymmetryMode.Quarters)]
    [InlineData("pencil", SymmetryMode.Radial)]
    [InlineData("tip", SymmetryMode.LeftRight)]
    [InlineData("tip", SymmetryMode.Quarters)]
    public void SymmetricStrokes_LookTheSameMirroredOrTurned(string id, SymmetryMode mode)
    {
        var (doc, context, history) = Make();
        context.Options.Symmetry = mode;
        context.Options.SymmetrySegments = 4;
        context.Options.BrushWidth = 7;
        context.Options.PencilSize = 2;
        if (id == "tip") (id, context.Options.BrushTip, context.Options.BrushAngle) = ("brush", "calligraphy", 20);
        Drag(Tool(id), context, 8, 12, 24, 27);
        var s = doc.ActiveLayer.Surface;
        Assert.NotEqual(ColorBgra.White, s[16, 19]);
        const int N = 64;
        int worst = 0;
        for (int y = 0; y < N; y++)
        {
            for (int x = 0; x < N; x++)
            {
                if (mode is SymmetryMode.LeftRight or SymmetryMode.Quarters) Compare(N - 1 - x, y);
                if (mode is SymmetryMode.TopBottom or SymmetryMode.Quarters) Compare(x, N - 1 - y);
                if (mode == SymmetryMode.Radial) Compare(N - 1 - y, x);

                void Compare(int ox, int oy)
                    => worst = Math.Max(worst, Math.Max(Math.Abs(s[x, y].A - s[ox, oy].A), Math.Abs(s[x, y].G - s[ox, oy].G)));
            }
        }
        Assert.InRange(worst, 0, 3);
        Assert.Single(history.Items);
        history.Undo();
        Assert.All(s.Pixels, c => Assert.Equal(ColorBgra.White, c));
    }

    // ---- Brush tips ----

    public static IEnumerable<object[]> Tips => BrushTip.BuiltIn.Select(t => new object[] { t.Id });

    [Theory]
    [MemberData(nameof(Tips))]
    public void EveryTip_PaintsWithinItsSize_AndUndoes(string id)
    {
        var (doc, context, history) = Make();
        context.Options.BrushTip = id;
        context.Options.BrushWidth = 24;
        var brush = new PaintBrushTool();
        brush.Begin(context, new PointerInput(32, 32, PointerButton.Left));
        brush.End(context, new PointerInput(32, 32, PointerButton.Left));
        var s = doc.ActiveLayer.Surface;
        double reach = 24 * Math.Sqrt(2) / 2 + 1.5, painted = 0;
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                if (s[x, y] == ColorBgra.White) continue;
                painted += (255 - s[x, y].G) / 235.0;
                Assert.True(Math.Sqrt((x + 0.5 - 32) * (x + 0.5 - 32) + (y + 0.5 - 32) * (y + 0.5 - 32)) <= reach, $"{id} painted at {x},{y}");
            }
        }
        Assert.InRange(painted, 8, 24 * 24 + 1);
        history.Undo();
        Assert.All(s.Pixels, c => Assert.Equal(ColorBgra.White, c));
    }

    [Fact]
    public void UnknownTip_FallsBackToTheRoundBrush()
    {
        ColorBgra[] Paint(string id)
        {
            var (doc, context, _) = Make();
            context.Options.BrushTip = id;
            Drag(new PaintBrushTool(), context, 10, 10, 50, 40);
            return doc.ActiveLayer.Surface.Pixels;
        }
        Assert.Equal(Paint(BrushTip.Round), Paint("own:deleted long ago"));
    }

    [Fact]
    public void TipFromAPicture_UsesTransparency_OrElseDarkness()
    {
        using var white = new Surface(20, 20, ColorBgra.White);
        Assert.Null(BrushTip.FromImage("a", "a", white));
        using var empty = new Surface(20, 20);
        Assert.Null(BrushTip.FromImage("a", "a", empty));

        white.Fill(new RectI(4, 6, 8, 5), ColorBgra.Black);
        var dark = BrushTip.FromImage("a", "a", white)!;
        Assert.Equal(8, dark.Size); // cut to the mark, and square
        empty.Fill(new RectI(4, 6, 8, 5), Yellow);
        var opaque = BrushTip.FromImage("a", "a", empty)!;
        Assert.Equal(dark.Mask, opaque.Mask);
        Assert.Equal(40, dark.Mask.Count(v => v == 255));

        using var stored = dark.ToSurface(ColorBgra.Black);
        Assert.Equal(dark.Mask, BrushTip.FromImage("a", "a", stored)!.Mask);
    }

    // ---- Folders ----

    [Fact]
    public void MovePixels_MovesAWholeFolder_WithMasksAndTexts()
    {
        var (doc, context, history) = Make();
        doc.AddLayer(new Layer(64, 64, "red"), 1);
        doc.AddLayer(new Layer(64, 64, "blue"), 2);
        doc.AddLayer(new Layer(64, 64, "outside"), 3);
        var (red, blue) = (doc.Layers[1], doc.Layers[2]);
        red.Surface.Fill(new RectI(10, 10, 8, 8), Red);
        blue.Surface.Fill(new RectI(30, 20, 6, 6), Blue);
        doc.Layers[3].Surface.Fill(new RectI(50, 50, 4, 4), Green);
        red.Mask = new Layer(64, 64, "Mask", ColorBgra.White);
        red.Mask.Surface.Fill(new RectI(10, 10, 4, 8), ColorBgra.Black);
        blue.Text = new LayerText("x", "Sans", 8, false, false, false, "Left", TextRenderingMode.Smooth, Blue, 30, 20, 0);
        doc.ActiveFolder = doc.Group(new ILayerItem[] { red, blue }, "F");
        doc.SetSelection(SelectionMask.FromRectangle(64, 64, new RectI(0, 0, 5, 5), SelectionRenderingQuality.Aliased)); // has no say here
        using var before = doc.Flatten();

        var tool = new MovePixelsTool();
        Drag(tool, context, 20, 20, 20 + 40, 20 + 5); // partly over the edge
        Assert.True(tool.IsFloating && tool.HasChanges && history.Items.Count == 0);
        Drag(tool, context, 60, 25, 60 - 20, 25);     // and back
        tool.Nudge(context, 1, 1);
        tool.Commit(context);
        Assert.False(tool.IsActive || tool.IsFloating);
        Assert.Equal(new RectI(31, 16, 8, 8), Bounds(red.Surface));
        Assert.Equal(new RectI(51, 26, 6, 6), Bounds(blue.Surface));
        Assert.Equal(new RectI(50, 50, 4, 4), Bounds(doc.Layers[3].Surface));
        Assert.Equal((51.0, 26.0), (blue.Text!.X, blue.Text.Y));
        using (var flat = doc.Flatten()) Assert.Equal((ColorBgra.White, Red), (flat[32, 20], flat[37, 20])); // the mask went along

        Assert.Single(history.Items);
        history.Undo();
        using (var flat = doc.Flatten()) Assert.Equal(before.Pixels, flat.Pixels);
        Assert.Equal(30, blue.Text!.X);
        history.Redo();
        Assert.Equal(new RectI(31, 16, 8, 8), Bounds(red.Surface));

        Drag(tool, context, 20, 20, 25, 25);
        tool.Cancel(context);
        Assert.Equal(new RectI(31, 16, 8, 8), Bounds(red.Surface));
        Assert.Single(history.Items);
        // Pressing without dragging is no step.
        Drag(tool, context, 20, 20, 20, 20);
        tool.Commit(context);
        Assert.Single(history.Items);
    }

    [Fact]
    public void AMovedFolder_AlignsAsAWhole()
    {
        var (doc, context, _) = Make(snap: new SnapLines(new double[] { 40 }, Array.Empty<double>(), 4));
        foreach (var (x, name) in new[] { (5, "a"), (15, "b") })
        {
            doc.AddLayer(new Layer(64, 64, name), 1);
            doc.ActiveLayer.Surface.Fill(new RectI(x, 10, 5, 5), Red);
        }
        doc.Group(new ILayerItem[] { doc.Layers[1], doc.Layers[2] }, "F");
        var tool = new MovePixelsTool();
        Drag(tool, context, 10, 10, 10 + 18, 10); // the right edge comes to 38
        tool.Commit(context);
        Assert.Equal(new[] { 35, 25 }, doc.Layers.Skip(1).Select(l => Bounds(l.Surface).X));
    }

    private static RectI Bounds(Surface s)
    {
        var points = Enumerable.Range(0, s.Pixels.Length).Where(i => s.Pixels[i].A != 0).Select(i => (X: i % s.Width, Y: i / s.Width)).ToList();
        return points.Count == 0 ? RectI.Empty : RectI.FromLtrb(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X) + 1, points.Max(p => p.Y) + 1);
    }

    [Fact]
    public void PickingAColor_SeesFoldersAsTheyAreShown()
    {
        var (doc, context, _) = Make();
        doc.AddLayer(new Layer(64, 64, "red", Red), 1);
        var folder = doc.Group(new ILayerItem[] { doc.Layers[1] }, "F");
        Assert.Equal(Red, context.Sample(5, 5, allLayers: true));
        folder.Visible = false;
        Assert.Equal(ColorBgra.White, context.Sample(5, 5, allLayers: true));
        Assert.Equal(ColorBgra.White, context.SampleMerged(5, 5));
    }
}
