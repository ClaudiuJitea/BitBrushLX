using BitBrush.Core;
using BitBrush.History;
using Xunit;

namespace BitBrush.Tools.Tests;

public sealed class ToolTests
{
    private static (Document Document, ToolContext Context, HistoryStack History) MakeContext()
    {
        var doc = new Document(32, 32);
        doc.Layers[0].ReplaceSurface(new Surface(32, 32, ColorBgra.White));
        var history = new HistoryStack(4 * 1024 * 1024);
        var context = new ToolContext { Document = doc, Options = new ToolOptions(), History = history };
        return (doc, context, history);
    }

    [Fact]
    public void RectangleSelect_ReplacesSelectionAndPushesHistory()
    {
        var (doc, context, history) = MakeContext();
        var tool = new RectangleSelectTool();
        tool.Begin(context, new PointerInput(2, 2, PointerButton.Left));
        tool.Move(context, new PointerInput(10, 10, PointerButton.Left));
        tool.End(context, new PointerInput(10, 10, PointerButton.Left));
        Assert.Equal(255, doc.Selection[5, 5]);
        Assert.Equal(0, doc.Selection[1, 1]);
        Assert.Single(history.Items);
        Assert.True(history.Undo());
        Assert.True(doc.Selection.IsEmpty);
    }

    [Fact]
    public void PaintBrush_ChangesPixelsAndIsUndoable()
    {
        var (doc, context, history) = MakeContext();
        context.PrimaryColor = ColorBgra.Black;
        var tool = new PaintBrushTool();
        tool.Begin(context, new PointerInput(16, 16, PointerButton.Left));
        tool.Move(context, new PointerInput(20, 16, PointerButton.Left));
        tool.End(context, new PointerInput(20, 16, PointerButton.Left));
        Assert.NotEqual(ColorBgra.White, doc.Layers[0].Surface[16, 16]);
        Assert.Single(history.Items);
        history.Undo();
        Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[16, 16]);
    }

    [Fact]
    public void Eraser_ReducesAlpha()
    {
        var (doc, context, _) = MakeContext();
        doc.Layers[0].Surface[10, 10] = new ColorBgra(1, 2, 3, 255);
        var tool = new EraserTool();
        tool.Begin(context, new PointerInput(10.5, 10.5, PointerButton.Left));
        tool.End(context, new PointerInput(10.5, 10.5, PointerButton.Left));
        Assert.True(doc.Layers[0].Surface[10, 10].A < 255);
    }

    [Fact]
    public void Gradient_FillsAlongAxis()
    {
        var (doc, context, _) = MakeContext();
        context.PrimaryColor = ColorBgra.Black;
        context.SecondaryColor = ColorBgra.White;
        var tool = new GradientTool();
        tool.Begin(context, new PointerInput(0, 0, PointerButton.Left));
        tool.End(context, new PointerInput(31, 0, PointerButton.Left));
        Assert.True(doc.Layers[0].Surface[0, 5].B < doc.Layers[0].Surface[31, 5].B);
    }

    [Fact]
    public void ShapeRenderer_FillsRectanglePolygon()
    {
        using var surface = new Surface(16, 16);
        var polygon = ShapeRenderer.BuildShape("Rectangle", new RectI(2, 2, 10, 10), 0);
        ShapeRenderer.Fill(surface, polygon, ColorBgra.White, LayerBlendMode.Normal, 255, true, null);
        Assert.Equal(ColorBgra.White, surface[5, 5]);
        Assert.Equal(ColorBgra.Transparent, surface[0, 0]);
    }

    [Fact]
    public void PaintBucket_FillsConnectedRegion()
    {
        var (doc, context, _) = MakeContext();
        doc.Layers[0].Surface[5, 5] = ColorBgra.Black;
        var tool = new PaintBucketTool();
        context.PrimaryColor = ColorBgra.Black;
        tool.End(context, new PointerInput(5, 5, PointerButton.Left));
        Assert.Equal(ColorBgra.Black, doc.Layers[0].Surface[5, 5]);
    }

    [Fact]
    public void PaintBucket_FillsEnclosedAreaAndRespectsSelection()
    {
        var (doc, context, history) = MakeContext();
        doc.SetSelection(SelectionMask.FromRectangle(32, 32, new RectI(2, 2, 6, 6), SelectionRenderingQuality.Aliased));
        var tool = new PaintBucketTool();
        context.PrimaryColor = ColorBgra.FromArgb(255, 255, 0, 0);
        tool.End(context, new PointerInput(4, 4, PointerButton.Left));
        Assert.Equal(context.PrimaryColor, doc.Layers[0].Surface[2, 2]);
        Assert.Equal(context.PrimaryColor, doc.Layers[0].Surface[7, 7]);
        Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[1, 1]);
        Assert.Single(history.Items);
    }

    [Fact]
    public void CloneStamp_CopiesPatchPixelsAndClipsSourceBoundsCleanly()
    {
        var (doc, context, _) = MakeContext();
        var s = doc.Layers[0].Surface;
        var red = ColorBgra.FromArgb(255, 255, 0, 0);
        var green = ColorBgra.FromArgb(255, 0, 255, 0);
        var blue = ColorBgra.FromArgb(255, 0, 0, 255);
        s[10, 10] = red;
        s[11, 10] = green;
        s[10, 11] = blue;

        context.Options.BrushWidth = 8;
        context.Options.BrushHardness = 100;
        var tool = new CloneStampTool();
        tool.Begin(context, new PointerInput(10.5, 10.5, PointerButton.Left, Ctrl: true));
        tool.End(context, new PointerInput(10.5, 10.5, PointerButton.Left, Ctrl: true));
        Assert.True(tool.HasSource);

        tool.Begin(context, new PointerInput(20.5, 20.5, PointerButton.Left));
        tool.End(context, new PointerInput(20.5, 20.5, PointerButton.Left));
        Assert.Equal(red, s[20, 20]);
        Assert.Equal(green, s[21, 20]);
        Assert.Equal(blue, s[20, 21]);

        // Straddling source border: source at (0, 0), stamp near (15, 15) and drag across left edge
        tool.Begin(context, new PointerInput(1.5, 1.5, PointerButton.Left, Ctrl: true));
        tool.End(context, new PointerInput(1.5, 1.5, PointerButton.Left, Ctrl: true));
        s[0, 1] = red;
        tool.Begin(context, new PointerInput(15.5, 15.5, PointerButton.Left));
        tool.End(context, new PointerInput(15.5, 15.5, PointerButton.Left));
        Assert.Equal(red, s[14, 15]);
        Assert.Equal(ColorBgra.White, s[12, 15]);
    }

    [Fact]
    public void ShapesTool_SupportsMoveRotateLiveColorAndCommit()
    {
        var (doc, context, history) = MakeContext();
        context.Options.ShapeKind = "Rectangle";
        context.Options.ShapeDrawType = ShapeDrawType.Interior;
        context.PrimaryColor = ColorBgra.Black;

        var tool = new ShapesTool();
        tool.Begin(context, new PointerInput(4, 4, PointerButton.Left));
        tool.Move(context, new PointerInput(12, 12, PointerButton.Left));
        tool.End(context, new PointerInput(12, 12, PointerButton.Left));

        Assert.True(tool.IsActive);
        Assert.Empty(history.Items);
        Assert.Equal(ColorBgra.Black, doc.Layers[0].Surface[8, 8]);

        // Move shape +10,+10 by dragging its interior
        tool.Begin(context, new PointerInput(8, 8, PointerButton.Left));
        tool.Move(context, new PointerInput(18, 18, PointerButton.Left));
        tool.End(context, new PointerInput(18, 18, PointerButton.Left));
        Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[8, 8]);
        Assert.Equal(ColorBgra.Black, doc.Layers[0].Surface[18, 18]);

        // Change color live before committing
        var red = ColorBgra.FromArgb(255, 255, 0, 0);
        context.PrimaryColor = red;
        tool.UpdateColors(context);
        Assert.Equal(red, doc.Layers[0].Surface[18, 18]);

        // Rotate and commit as a single history step
        tool.SetAngleDegrees(context, 45);
        Assert.Equal(45.0, tool.AngleDegrees, 3);
        tool.Commit(context);
        Assert.False(tool.IsActive);
        Assert.Single(history.Items);
    }

    [Fact]
    public void SelectionClip_LimitsPainting()
    {
        var (doc, context, _) = MakeContext();
        doc.SetSelection(SelectionMask.FromRectangle(32, 32, new RectI(0, 0, 8, 8), SelectionRenderingQuality.Aliased));
        context.PrimaryColor = ColorBgra.Black;
        var tool = new PaintBrushTool();
        tool.Begin(context, new PointerInput(4, 4, PointerButton.Left));
        tool.End(context, new PointerInput(4, 4, PointerButton.Left));
        Assert.NotEqual(ColorBgra.White, doc.Layers[0].Surface[4, 4]);
        Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[20, 20]);
    }

    [Fact]
    public void Recolor_OnceMode_SamplesInitialColorOnlyAndPreservesShading()
    {
        var (doc, context, history) = MakeContext();
        var s = doc.Layers[0].Surface;
        var baseRed = ColorBgra.FromArgb(255, 200, 30, 30);
        var darkRed = ColorBgra.FromArgb(255, 140, 20, 20);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                s[x, y] = x < 16 ? baseRed : ColorBgra.Black;
            }
        }
        s[10, 5] = darkRed;

        context.PrimaryColor = ColorBgra.FromArgb(255, 30, 60, 200);
        context.Options.BrushWidth = 10;
        context.Options.BrushHardness = 100;
        context.Options.Tolerance = 25;
        context.Options.RecolorSampling = RecolorToolSamplingMode.Once;

        var tool = new RecolorTool();
        tool.Begin(context, new PointerInput(5.5, 5.5, PointerButton.Left));
        tool.Move(context, new PointerInput(25.5, 5.5, PointerButton.Left));
        tool.End(context, new PointerInput(25.5, 5.5, PointerButton.Left));

        Assert.Equal(context.PrimaryColor, s[5, 5]);
        Assert.True(s[10, 5].B < s[5, 5].B, "Shaded pixel should remain darker than base recolored pixel.");
        Assert.Equal(ColorBgra.Black, s[25, 5]);
        Assert.Single(history.Items);
        Assert.True(history.Undo());
        Assert.Equal(baseRed, s[5, 5]);
        Assert.Equal(darkRed, s[10, 5]);
    }

    [Fact]
    public void Recolor_SecondaryColorMode_ReplacesSecondaryWithPrimary()
    {
        var (doc, context, _) = MakeContext();
        var s = doc.Layers[0].Surface;
        var red = ColorBgra.FromArgb(255, 255, 0, 0);
        var green = ColorBgra.FromArgb(255, 0, 200, 0);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 12; x < 20; x++)
            {
                s[x, y] = red;
            }
        }

        context.PrimaryColor = green;
        context.SecondaryColor = red;
        context.Options.BrushWidth = 10;
        context.Options.BrushHardness = 100;
        context.Options.Tolerance = 10;
        context.Options.RecolorSampling = RecolorToolSamplingMode.SecondaryColor;

        var tool = new RecolorTool();
        tool.Begin(context, new PointerInput(2.5, 10.5, PointerButton.Left));
        tool.Move(context, new PointerInput(28.5, 10.5, PointerButton.Left));
        tool.End(context, new PointerInput(28.5, 10.5, PointerButton.Left));

        Assert.Equal(ColorBgra.White, s[2, 10]);
        Assert.Equal(green, s[16, 10]);
        Assert.Equal(ColorBgra.White, s[28, 10]);
    }

    [Fact]
    public void PaintBrush_OpacityDoesNotCompoundDuringDrag()
    {
        var (doc, context, _) = MakeContext();
        context.PrimaryColor = ColorBgra.Black;
        context.Options.BrushWidth = 10;
        context.Options.BrushHardness = 100;
        context.Options.Opacity = 128;

        var tool = new PaintBrushTool();
        tool.Begin(context, new PointerInput(6.5, 16.5, PointerButton.Left));
        tool.Move(context, new PointerInput(24.5, 16.5, PointerButton.Left));
        tool.End(context, new PointerInput(24.5, 16.5, PointerButton.Left));

        var expected = BlendOps.BlendWithCoverage(ColorBgra.White, ColorBgra.Black, LayerBlendMode.Normal, 128, 255);
        Assert.Equal(expected, doc.Layers[0].Surface[10, 16]);
        Assert.Equal(expected, doc.Layers[0].Surface[15, 16]);
        Assert.Equal(expected, doc.Layers[0].Surface[20, 16]);
    }

    [Fact]
    public void ASoftStroke_IsEven_HoweverFastTheMouseMoves()
    {
        ColorBgra[] Paint(params double[] stops)
        {
            var doc = new Document(200, 80);
            doc.Layers[0].ReplaceSurface(new Surface(200, 80));
            var context = new ToolContext { Document = doc, Options = new ToolOptions(), History = new HistoryStack(4 * 1024 * 1024) };
            (context.Options.BrushWidth, context.Options.BrushHardness, context.PrimaryColor) = (60, 0, ColorBgra.Black);
            var tool = new PaintBrushTool();
            tool.Begin(context, new PointerInput(40.5, 40.5, PointerButton.Left));
            foreach (double x in stops) tool.Move(context, new PointerInput(x, 40.5, PointerButton.Left));
            tool.End(context, new PointerInput(160.5, 40.5, PointerButton.Left));
            return doc.ActiveLayer.Surface.Pixels;
        }
        var fast = Paint(160.5);
        for (int y = 12; y < 70; y++)
            Assert.Single(Enumerable.Range(41, 119).Select(x => fast[y * 200 + x].A).Distinct());
        Assert.True(fast[40 * 200 + 100].A > 240 && fast[25 * 200 + 100].A is > 90 and < 160);
        Assert.Equal(fast, Paint(Enumerable.Range(41, 120).Select(x => x + 0.5).ToArray()));
    }

    [Fact]
    public void PaintBrush_HardnessAndAntialiasing_WorkAcrossAllSettings()
    {
        var (aaDoc, aaCtx, _) = MakeContext();
        aaCtx.PrimaryColor = ColorBgra.Black;
        aaCtx.Options.BrushWidth = 10;
        aaCtx.Options.BrushHardness = 100;
        aaCtx.Options.Antialiasing = true;
        var aaTool = new PaintBrushTool();
        aaTool.Begin(aaCtx, new PointerInput(16.0, 16.0, PointerButton.Left));
        aaTool.End(aaCtx, new PointerInput(16.0, 16.0, PointerButton.Left));
        var edgePixel = aaDoc.Layers[0].Surface[19, 19];
        Assert.InRange(edgePixel.R, 1, 254);

        var (aliasedDoc, aliasedCtx, _) = MakeContext();
        aliasedCtx.PrimaryColor = ColorBgra.Black;
        aliasedCtx.Options.BrushWidth = 10;
        aliasedCtx.Options.BrushHardness = 100;
        aliasedCtx.Options.Antialiasing = false;
        var aliasedTool = new PaintBrushTool();
        aliasedTool.Begin(aliasedCtx, new PointerInput(16.0, 16.0, PointerButton.Left));
        aliasedTool.End(aliasedCtx, new PointerInput(16.0, 16.0, PointerButton.Left));
        foreach (var p in aliasedDoc.Layers[0].Surface.Pixels)
        {
            Assert.True(p == ColorBgra.Black || p == ColorBgra.White);
        }

        var (softDoc, softCtx, _) = MakeContext();
        softCtx.PrimaryColor = ColorBgra.Black;
        softCtx.Options.BrushWidth = 12;
        softCtx.Options.BrushHardness = 0;
        softCtx.Options.Antialiasing = true;
        var softTool = new PaintBrushTool();
        softTool.Begin(softCtx, new PointerInput(8.5, 16.5, PointerButton.Left));
        softTool.Move(softCtx, new PointerInput(24.5, 16.5, PointerButton.Left));
        softTool.End(softCtx, new PointerInput(24.5, 16.5, PointerButton.Left));
        Assert.True(softDoc.Layers[0].Surface[16, 16].R < softDoc.Layers[0].Surface[16, 19].R);
        Assert.True(softDoc.Layers[0].Surface[16, 19].R < softDoc.Layers[0].Surface[16, 21].R);
    }

    [Fact]
    public void PaintBrush_BlendMode_AppliesOncePerStroke()
    {
        var (doc, context, _) = MakeContext();
        doc.Layers[0].ReplaceSurface(new Surface(32, 32, ColorBgra.FromArgb(255, 200, 100, 50)));
        context.PrimaryColor = ColorBgra.FromArgb(255, 60, 120, 240);
        context.Options.BrushWidth = 10;
        context.Options.BrushHardness = 100;
        context.Options.BlendMode = LayerBlendMode.Xor;

        var tool = new PaintBrushTool();
        tool.Begin(context, new PointerInput(6.5, 16.5, PointerButton.Left));
        tool.Move(context, new PointerInput(24.5, 16.5, PointerButton.Left));
        tool.End(context, new PointerInput(24.5, 16.5, PointerButton.Left));

        var expected = BlendOps.Blend(ColorBgra.FromArgb(255, 200, 100, 50), context.PrimaryColor, LayerBlendMode.Xor, 255);
        Assert.Equal(expected, doc.Layers[0].Surface[10, 16]);
        Assert.Equal(expected, doc.Layers[0].Surface[15, 16]);
        Assert.Equal(expected, doc.Layers[0].Surface[20, 16]);
    }

    [Fact]
    public void PaintBrush_SizeOne_DrawsOnIntegerCoordinates()
    {
        var (doc, context, _) = MakeContext();
        context.PrimaryColor = ColorBgra.Black;
        context.Options.BrushWidth = 1;
        context.Options.Antialiasing = false;

        var tool = new PaintBrushTool();
        tool.Begin(context, new PointerInput(10.0, 10.0, PointerButton.Left));
        tool.End(context, new PointerInput(10.0, 10.0, PointerButton.Left));

        Assert.Equal(ColorBgra.Black, doc.Layers[0].Surface[10, 10]);
    }

    [Fact]
    public void Pencil_DrawsSinglePixelAliasedLineWithoutCompounding()
    {
        var (doc, context, _) = MakeContext();
        context.PrimaryColor = ColorBgra.Black;
        context.Options.BrushWidth = 20; // The pencil has its own size
        context.Options.Opacity = 128;

        var tool = new PencilTool();
        tool.Begin(context, new PointerInput(5.2, 10.4, PointerButton.Left));
        tool.Move(context, new PointerInput(12.7, 10.4, PointerButton.Left));
        tool.Move(context, new PointerInput(8.3, 10.4, PointerButton.Left));
        tool.End(context, new PointerInput(8.3, 10.4, PointerButton.Left));

        var expected = BlendOps.BlendWithCoverage(ColorBgra.White, ColorBgra.Black, LayerBlendMode.Normal, 128, 255);
        for (int x = 5; x <= 12; x++)
        {
            Assert.Equal(expected, doc.Layers[0].Surface[x, 10]);
            Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[x, 9]);
            Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[x, 11]);
        }
        Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[4, 10]);
        Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[13, 10]);
    }

    [Fact]
    public void MovePixels_WithSelection_LiftsPixelsAndTranslatesSelectionAndIsUndoable()
    {
        var (doc, context, history) = MakeContext();
        var s = doc.Layers[0].Surface;
        var red = ColorBgra.FromArgb(255, 255, 0, 0);
        s[4, 4] = red;
        s[5, 5] = red;
        doc.SetSelection(SelectionMask.FromRectangle(32, 32, new RectI(2, 2, 6, 6), SelectionRenderingQuality.Aliased));

        var tool = new MovePixelsTool();
        tool.Begin(context, new PointerInput(4, 4, PointerButton.Left));
        tool.Move(context, new PointerInput(14, 14, PointerButton.Left));
        tool.End(context, new PointerInput(14, 14, PointerButton.Left));
        Assert.True(tool.IsActive, "Move Pixels keeps floating after a drag until it is committed.");
        Assert.Empty(history.Items);
        tool.Commit(context);

        Assert.Equal(ColorBgra.Transparent, s[4, 4]);
        Assert.Equal(ColorBgra.Transparent, s[5, 5]);
        Assert.Equal(red, s[14, 14]);
        Assert.Equal(red, s[15, 15]);
        Assert.Equal(255, doc.Selection[14, 14]);
        Assert.Equal(0, doc.Selection[4, 4]);

        Assert.True(history.Undo());
        Assert.Equal(red, s[4, 4]);
        Assert.Equal(ColorBgra.White, s[14, 14]);
        Assert.Equal(255, doc.Selection[4, 4]);
        Assert.Equal(0, doc.Selection[14, 14]);
    }

    [Fact]
    public void MovePixels_DraggingPastTheEdgeAndBackKeepsAllPixels()
    {
        var (doc, context, history) = MakeContext();
        var s = doc.Layers[0].Surface;
        var red = ColorBgra.FromArgb(255, 255, 0, 0);
        for (int y = 10; y < 20; y++) for (int x = 20; x < 30; x++) s[x, y] = red;
        doc.SetSelection(SelectionMask.FromRectangle(32, 32, new RectI(20, 10, 10, 10), SelectionRenderingQuality.Aliased));

        var tool = new MovePixelsTool();
        // First drag pushes half the block off the right edge, second drag brings it back.
        tool.Begin(context, new PointerInput(25, 15, PointerButton.Left));
        tool.Move(context, new PointerInput(32, 15, PointerButton.Left));
        tool.End(context, new PointerInput(32, 15, PointerButton.Left));
        tool.Begin(context, new PointerInput(31, 15, PointerButton.Left));
        tool.Move(context, new PointerInput(17, 15, PointerButton.Left));
        tool.End(context, new PointerInput(17, 15, PointerButton.Left));
        tool.Commit(context);

        // Net move is -7 px: the block now spans x 13..22 completely.
        for (int x = 13; x < 23; x++) Assert.Equal(red, s[x, 15]);
        Assert.Equal(ColorBgra.Transparent, s[25, 15]);
        Assert.Single(history.Items);
    }

    [Fact]
    public void MovePixels_CornerHandleScalesAroundOppositeCorner()
    {
        var (doc, context, _) = MakeContext();
        var s = doc.Layers[0].Surface;
        var red = ColorBgra.FromArgb(255, 255, 0, 0);
        for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) s[x, y] = red;
        doc.SetSelection(SelectionMask.FromRectangle(32, 32, new RectI(0, 0, 8, 8), SelectionRenderingQuality.Aliased));

        var tool = new MovePixelsTool();
        tool.Begin(context, new PointerInput(8, 8, PointerButton.Left)); // bottom-right handle
        tool.Move(context, new PointerInput(16, 16, PointerButton.Left));
        tool.End(context, new PointerInput(16, 16, PointerButton.Left));
        tool.Commit(context);

        Assert.Equal(red, s[1, 1]);
        Assert.Equal(red, s[14, 14]);
        Assert.Equal(ColorBgra.White, s[18, 18]);
        Assert.Equal(255, doc.Selection[14, 14]);
    }

    [Fact]
    public void MovePixels_FloatingPasteLargerThanCanvasCanBeScaledDownWithoutCropping()
    {
        var (doc, context, _) = MakeContext();
        using var big = new Surface(64, 64, ColorBgra.FromArgb(255, 0, 0, 255));
        big[63, 63] = ColorBgra.FromArgb(255, 255, 0, 0);
        var tool = new MovePixelsTool();
        tool.BeginFloating(context, big, -16, -16);
        // Drag bottom-right handle (48,48) to (16,16) with Shift: uniform half size, top-left stays at (-16,-16).
        tool.Begin(context, new PointerInput(48, 48, PointerButton.Left));
        tool.Move(context, new PointerInput(16, 16, PointerButton.Left, Shift: true));
        tool.End(context, new PointerInput(16, 16, PointerButton.Left, Shift: true));
        tool.Commit(context);

        var s = doc.Layers[0].Surface;
        Assert.Equal(ColorBgra.FromArgb(255, 0, 0, 255), s[0, 0]);
        // The red corner pixel that started off-canvas is now visible near (15,15).
        Assert.True(s[15, 15].R > 0, "Off-canvas content must survive the float and appear after scaling down.");
        Assert.True(doc.Selection.IsEmpty, "A finished paste must not leave a selection that clips later tools.");
    }

    [Fact]
    public void MoveSelection_TranslatesMaskWithoutMovingPixels()
    {
        var (doc, context, history) = MakeContext();
        var s = doc.Layers[0].Surface;
        var red = ColorBgra.FromArgb(255, 255, 0, 0);
        s[4, 4] = red;
        doc.SetSelection(SelectionMask.FromRectangle(32, 32, new RectI(2, 2, 6, 6), SelectionRenderingQuality.Aliased));

        var tool = new MoveSelectionTool();
        tool.Begin(context, new PointerInput(4, 4, PointerButton.Left));
        tool.Move(context, new PointerInput(12, 8, PointerButton.Left));
        tool.End(context, new PointerInput(12, 8, PointerButton.Left));

        Assert.Equal(red, s[4, 4]);
        Assert.Equal(0, doc.Selection[4, 4]);
        Assert.Equal(255, doc.Selection[12, 8]);
        Assert.True(history.Undo());
        Assert.Equal(255, doc.Selection[4, 4]);
        Assert.Equal(0, doc.Selection[12, 8]);
    }

    [Fact]
    public void Outline_TranslucentStrokeHasUniformAlphaWithoutCompounding()
    {
        // A 50 % opaque outline on a transparent layer must read 50 % along its whole length; stamping
        // overlapping dabs compounded to near-opaque wherever dabs overlapped.
        using var surface = new Surface(64, 64);
        var color = new ColorBgra(0, 0, 255, 128);
        var square = ShapeRenderer.BuildShape("Rectangle", new RectI(10, 10, 40, 40), 0);
        ShapeRenderer.Outline(surface, square, 4, color, LayerBlendMode.Normal, 255, antialias: true, clip: null);
        Assert.Equal(128, surface[30, 10].A);   // middle of the top edge
        Assert.Equal(128, surface[10, 30].A);   // middle of the left edge
        Assert.Equal(128, surface[10, 10].A);   // corner joint, where dabs used to pile up
        Assert.Equal(0, surface[30, 30].A);     // interior untouched
    }

    [Fact]
    public void Curve_FlatCapStaysFlatOnSampledCurve()
    {
        // Four collinear control points make a Catmull-Rom curve sampled into short segments with round joints;
        // the joints just inside each end used to bulge past the flat cap, so a "Flat" end rendered round.
        using var surface = new Surface(200, 80);
        var pts = new[] { new System.Numerics.Vector2(40, 40), new(80, 40), new(120, 40), new(160, 40) };
        ShapeRenderer.DrawCurve(surface, pts, 30, ColorBgra.Black, LayerBlendMode.Normal, 255, true, null);
        Assert.Equal(255, surface[100, 40].A);
        Assert.Equal(255, surface[40, 27].A);  // full width right at the flat start
        Assert.Equal(0, surface[37, 40].A);    // nothing beyond the start
        Assert.Equal(0, surface[162, 40].A);   // nothing beyond the end
    }

    [Theory]
    [InlineData("Arrow")]
    [InlineData("Stealth Arrow")]
    [InlineData("Open Arrow")]
    [InlineData("Circle")]
    [InlineData("Diamond")]
    [InlineData("Bar")]
    public void Line_DecorativeEndCapIsWiderThanTheLine(string cap)
    {
        using var surface = new Surface(200, 100);
        ShapeRenderer.DrawLine(surface, 20, 50, 170, 50, 6, ColorBgra.Black, LayerBlendMode.Normal, 255, true, null,
            endCap: cap);
        int TopmostPaintedY(int x)
        {
            for (int y = 0; y < surface.Height; y++) if (surface[x, y].A > 128) return y;
            return -1;
        }
        Assert.Equal(47, TopmostPaintedY(60));               // plain 6 px line in the middle
        int capTop = Enumerable.Range(140, 30).Select(TopmostPaintedY).Where(y => y >= 0).Min();
        Assert.True(capTop <= 44, $"{cap}: cap top {capTop} is no wider than the line");
        Assert.Equal(-1, TopmostPaintedY(176));              // the cap ends at the line's end point
        Assert.Equal(47, TopmostPaintedY(25));               // the start stays a plain flat end
    }

    [Fact]
    public void Line_ArrowCapsShorterThanTheHeadsStillDraw()
    {
        using var surface = new Surface(60, 60);
        var dirty = ShapeRenderer.DrawLine(surface, 25, 30, 32, 30, 4, ColorBgra.Black, LayerBlendMode.Normal, 255, true, null,
            startCap: "Arrow", endCap: "Arrow");
        Assert.False(dirty.IsEmpty);
    }

    [Fact]
    public void Shapes_FrameLeavesTheOutlineVisible_AndResizingDoesNotJump()
    {
        var (doc, context, _) = MakeContext();
        var red = ColorBgra.FromArgb(255, 227, 28, 28);
        context.PrimaryColor = red;
        context.ViewZoom = 4;
        context.Options.ShapeKind = "Rectangle";
        context.Options.ShapeDrawType = ShapeDrawType.Outline;
        context.Options.PenWidth = 2;
        var tool = new ShapesTool();
        tool.Begin(context, new PointerInput(8, 8, PointerButton.Left));
        tool.Move(context, new PointerInput(20, 20, PointerButton.Left));
        tool.End(context, new PointerInput(20, 20, PointerButton.Left));
        Assert.Equal(red, doc.Layers[0].Surface[20, 14]);

        // The outline is painted from 19 to 21; the frame must not lie on it.
        var overlay = new ToolOverlay();
        tool.DrawOverlay(overlay);
        Assert.Equal(22, overlay.Points.Max(p => p.Item1), 3);
        Assert.Equal(6, overlay.Points.Min(p => p.Item1), 3);

        // Taking the handle a little off its middle and moving it by 3 moves the edge by exactly 3.
        tool.Begin(context, new PointerInput(22.5, 14, PointerButton.Left));
        tool.Move(context, new PointerInput(22.5, 14, PointerButton.Left));
        Assert.Equal(red, doc.Layers[0].Surface[20, 14]);
        tool.Move(context, new PointerInput(25.5, 14, PointerButton.Left));
        tool.End(context, new PointerInput(25.5, 14, PointerButton.Left));
        Assert.Equal(red, doc.Layers[0].Surface[23, 14]);
        Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[20, 14]);
        Assert.Equal(red, doc.Layers[0].Surface[8, 14]);
    }

    [Fact]
    public void Shapes_ShrinkingPreviewLeavesNoResidue()
    {
        var (doc, context, _) = MakeContext();
        context.PrimaryColor = ColorBgra.Black;
        context.Options.ShapeDrawType = ShapeDrawType.Both;
        context.Options.PenWidth = 3;
        var tool = new ShapesTool();
        tool.Begin(context, new PointerInput(2, 2, PointerButton.Left));
        tool.Move(context, new PointerInput(30, 30, PointerButton.Left));
        tool.Move(context, new PointerInput(9, 9, PointerButton.Left));
        tool.End(context, new PointerInput(9, 9, PointerButton.Left));
        tool.Commit(context);

        // The same final shape drawn in one go on a fresh layer must match pixel for pixel.
        var (doc2, context2, _) = MakeContext();
        context2.PrimaryColor = ColorBgra.Black;
        context2.Options.ShapeDrawType = ShapeDrawType.Both;
        context2.Options.PenWidth = 3;
        var fresh = new ShapesTool();
        fresh.Begin(context2, new PointerInput(2, 2, PointerButton.Left));
        fresh.Move(context2, new PointerInput(9, 9, PointerButton.Left));
        fresh.End(context2, new PointerInput(9, 9, PointerButton.Left));
        fresh.Commit(context2);
        Assert.Equal(doc2.Layers[0].Surface.Pixels, doc.Layers[0].Surface.Pixels);
    }

    [Fact]
    public void LineCurve_DraggingNubLeavesNoResidue()
    {
        var (doc, context, _) = MakeContext();
        context.PrimaryColor = ColorBgra.Black;
        context.Options.PenWidth = 2;
        var tool = new LineCurveTool();
        tool.Begin(context, new PointerInput(2, 16, PointerButton.Left));
        tool.Move(context, new PointerInput(30, 16, PointerButton.Left));
        tool.End(context, new PointerInput(30, 16, PointerButton.Left));
        // Bend via a middle nub far away, then back to straight.
        tool.Begin(context, new PointerInput(11.33, 16, PointerButton.Left));
        tool.Move(context, new PointerInput(11.33, 1, PointerButton.Left));
        tool.Move(context, new PointerInput(11.33, 16, PointerButton.Left));
        tool.End(context, new PointerInput(11.33, 16, PointerButton.Left));
        tool.Commit(context);
        for (int x = 0; x < 32; x++)
        {
            for (int y = 0; y < 10; y++) Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[x, y]);
        }
    }

    [Theory]
    [InlineData(ShapeDrawType.Outline)]
    [InlineData(ShapeDrawType.Interior)]
    public void ShapesTool_DrawsChosenColor_WhateverTheBrushBlendAndOpacity(ShapeDrawType drawType)
    {
        var (doc, context, _) = MakeContext();
        var red = ColorBgra.FromArgb(255, 227, 28, 28);
        context.PrimaryColor = red;
        context.Options.BlendMode = LayerBlendMode.Difference;
        context.Options.Opacity = 128;
        context.Options.ShapeDrawType = drawType;
        context.Options.PenWidth = 6;
        var tool = new ShapesTool();
        tool.Begin(context, new PointerInput(6, 6, PointerButton.Left));
        tool.Move(context, new PointerInput(26, 26, PointerButton.Left));
        tool.End(context, new PointerInput(26, 26, PointerButton.Left));
        tool.Commit(context);
        var (x, y) = drawType == ShapeDrawType.Outline ? (6, 16) : (16, 16);
        Assert.Equal(red, doc.Layers[0].Surface[x, y]);
    }

    [Fact]
    public void LineCurveTool_DrawsChosenColor_WhateverTheBrushBlendAndOpacity()
    {
        var (doc, context, _) = MakeContext();
        var red = ColorBgra.FromArgb(255, 227, 28, 28);
        context.PrimaryColor = red;
        context.Options.BlendMode = LayerBlendMode.Difference;
        context.Options.Opacity = 128;
        context.Options.PenWidth = 6;
        var tool = new LineCurveTool();
        tool.Begin(context, new PointerInput(4, 16, PointerButton.Left));
        tool.Move(context, new PointerInput(28, 16, PointerButton.Left));
        tool.End(context, new PointerInput(28, 16, PointerButton.Left));
        tool.Commit(context);
        Assert.Equal(red, doc.Layers[0].Surface[16, 16]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShapeAndLine_UseTheirOwnBlendAndOpacity_AndUpdateLive(bool line)
    {
        var (doc, context, _) = MakeContext();
        var surface = doc.Layers[0].Surface;
        var red = ColorBgra.FromArgb(255, 227, 28, 28);
        context.PrimaryColor = red;
        context.Options.ShapeDrawType = ShapeDrawType.Interior;
        context.Options.PenWidth = 6;
        ITool tool = line ? new LineCurveTool() : new ShapesTool();
        var (from, to) = line ? ((4, 16), (28, 16)) : ((6, 6), (26, 26));
        tool.Begin(context, new PointerInput(from.Item1, from.Item2, PointerButton.Left));
        tool.Move(context, new PointerInput(to.Item1, to.Item2, PointerButton.Left));
        tool.End(context, new PointerInput(to.Item1, to.Item2, PointerButton.Left));
        void Update() { if (tool is ShapesTool s) s.UpdateOptions(context); else ((LineCurveTool)tool).UpdateOptions(context); }
        Assert.Equal(red, surface[16, 16]);

        context.Options.ShapeBlendMode = LayerBlendMode.Difference;
        Update();
        Assert.Equal(BlendOps.Blend(ColorBgra.White, red, LayerBlendMode.Difference, 255), surface[16, 16]);

        context.Options.ShapeBlendMode = LayerBlendMode.Normal;
        context.Options.ShapeOpacity = 128;
        Update();
        Assert.Equal(BlendOps.BlendWithCoverage(ColorBgra.White, red, LayerBlendMode.Normal, 128, 255), surface[16, 16]);

        context.Options.ShapeOpacity = 255;
        Update();
        Assert.Equal(red, surface[16, 16]);
    }

    private static LineCurveTool DrawHorizontalLine(ToolContext context)
    {
        context.PrimaryColor = ColorBgra.Black;
        context.Options.PenWidth = 2;
        var tool = new LineCurveTool();
        tool.Begin(context, new PointerInput(4, 16, PointerButton.Left));
        tool.Move(context, new PointerInput(28, 16, PointerButton.Left));
        tool.End(context, new PointerInput(28, 16, PointerButton.Left));
        return tool;
    }

    [Fact]
    public void LineCurve_RotateHandleTurnsLineAboutItsCentre()
    {
        var (doc, context, history) = MakeContext();
        var tool = DrawHorizontalLine(context);
        Assert.True(tool.CanRotate);
        Assert.Equal(0, tool.AngleDegrees, 3);

        // The handle sits above the middle of a left-to-right line, 26 px out at 100 % zoom.
        Assert.True(tool.IsOverRotateHandle(16, -10, 1.0));
        Assert.False(tool.IsOverRotateHandle(16, 16, 1.0));
        int angleEvents = 0;
        tool.CurveTransformChanged = () => angleEvents++;
        tool.Begin(context, new PointerInput(16, -10, PointerButton.Left));
        tool.Move(context, new PointerInput(42, 16, PointerButton.Left));
        tool.End(context, new PointerInput(42, 16, PointerButton.Left));
        Assert.Equal(90, tool.AngleDegrees, 2);
        Assert.True(angleEvents > 0);

        tool.Commit(context);
        Assert.Single(history.Items);
        var surface = doc.Layers[0].Surface;
        Assert.NotEqual(ColorBgra.White, surface[16, 8]);
        Assert.NotEqual(ColorBgra.White, surface[16, 24]);
        Assert.Equal(ColorBgra.White, surface[6, 16]);
        Assert.Equal(ColorBgra.White, surface[26, 16]);
    }

    [Fact]
    public void LineCurve_RotateWithShiftSnapsTo15Degrees()
    {
        var (_, context, _) = MakeContext();
        var tool = DrawHorizontalLine(context);
        tool.Begin(context, new PointerInput(16, -10, PointerButton.Left));
        // About 47° of turn; Shift snaps the line to 45°.
        double a = Math.Atan2(-26, 0) + 47 * Math.PI / 180;
        tool.Move(context, new PointerInput(16 + 26 * Math.Cos(a), 16 + 26 * Math.Sin(a), PointerButton.Left, Shift: true));
        Assert.Equal(45, tool.AngleDegrees, 2);
    }

    [Fact]
    public void LineCurve_SetAngleRotatesLineAboutItsCentre()
    {
        var (doc, context, _) = MakeContext();
        var tool = DrawHorizontalLine(context);
        tool.SetAngleDegrees(context, 90);
        Assert.Equal(90, tool.AngleDegrees, 2);
        tool.SetAngleDegrees(context, 180);
        Assert.Equal(180, tool.AngleDegrees, 2);
        tool.Commit(context);
        // A half turn about the centre lands the line back on the same pixels.
        Assert.NotEqual(ColorBgra.White, doc.Layers[0].Surface[8, 16]);
        Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[16, 8]);
    }

    /// <summary>A text context whose "font" draws every string as a solid 20×4 bar, so tests can find it on the canvas.</summary>
    private static (Document Document, ToolContext Context, HistoryStack History) MakeTextContext(bool ownLayer)
    {
        var doc = new Document(32, 32);
        doc.Layers[0].ReplaceSurface(new Surface(32, 32, ColorBgra.White));
        var history = new HistoryStack(4 * 1024 * 1024);
        var context = new ToolContext
        {
            Document = doc,
            Options = new ToolOptions { FontSize = 8, TextOwnLayer = ownLayer },
            History = history,
            TextRasterizer = req => new Surface(20, 4, req.Color),
            TextMeasurer = (_, caret) => new TextMetrics(20, 4, caret, 0, 4),
        };
        context.PrimaryColor = ColorBgra.Black;
        return (doc, context, history);
    }

    private static ColorBgra Shown(Document doc, int x, int y)
    {
        using var flat = doc.Flatten();
        return flat[x, y];
    }

    private static TextTool PlaceText(ToolContext context)
    {
        var tool = new TextTool();
        tool.Begin(context, new PointerInput(6, 6, PointerButton.Left));
        tool.End(context, new PointerInput(6, 6, PointerButton.Left));
        tool.InsertText(context, "x");
        return tool;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Text_RotateHandleTurnsTextAboutTheBoxCentre(bool ownLayer)
    {
        var (doc, context, history) = MakeTextContext(ownLayer);
        var tool = PlaceText(context);
        Assert.Equal(ColorBgra.Black, Shown(doc, 16, 8));

        // The 20×20 box centres on (16, 16); its handle sits 26 px above the middle of the top edge.
        Assert.True(tool.IsOverRotateHandle(16, -20, 1.0));
        int events = 0;
        tool.TextTransformChanged = () => events++;
        tool.Begin(context, new PointerInput(16, -20, PointerButton.Left));
        tool.Move(context, new PointerInput(52, 16, PointerButton.Left));
        tool.End(context, new PointerInput(52, 16, PointerButton.Left));
        Assert.Equal(90, tool.AngleDegrees, 2);
        Assert.True(events > 0);

        tool.Commit(context);
        Assert.Single(history.Items);
        using var surface = doc.Flatten();
        // A quarter turn clockwise carries the bar from the top of the box to its right side.
        Assert.Equal(ColorBgra.Black, surface[24, 16]);
        Assert.Equal(ColorBgra.Black, surface[24, 8]);
        Assert.Equal(ColorBgra.White, surface[16, 8]);
        Assert.Equal(ColorBgra.White, surface[12, 8]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Text_SetAngleRotatesAndKeepsTypingAlongTheTurnedBaseline(bool ownLayer)
    {
        var (doc, context, _) = MakeTextContext(ownLayer);
        var tool = PlaceText(context);
        tool.SetAngleDegrees(context, 180);
        Assert.Equal(180, tool.AngleDegrees, 2);
        // Typing after a turn must not snap the text back upright.
        tool.InsertText(context, "y");
        Assert.Equal(180, tool.AngleDegrees, 2);
        tool.Commit(context);
        using var surface = doc.Flatten();
        // Upside down about the centre, the bar now runs along the bottom of the box.
        Assert.Equal(ColorBgra.Black, surface[16, 24]);
        Assert.Equal(ColorBgra.White, surface[16, 8]);
    }

    [Fact]
    public void Text_RotateWithShiftSnapsTo15Degrees()
    {
        var (_, context, _) = MakeTextContext(ownLayer: true);
        var tool = PlaceText(context);
        tool.Begin(context, new PointerInput(16, -20, PointerButton.Left));
        double a = Math.Atan2(-36, 0) + 37 * Math.PI / 180;
        tool.Move(context, new PointerInput(16 + 36 * Math.Cos(a), 16 + 36 * Math.Sin(a), PointerButton.Left, Shift: true));
        Assert.Equal(30, tool.AngleDegrees, 2);
    }

    private static int SelectedCount(Document doc)
    {
        int n = 0;
        for (int y = 0; y < doc.Height; y++)
            for (int x = 0; x < doc.Width; x++)
                if (doc.Selection[x, y] > 127) n++;
        return n;
    }

    [Theory]
    [InlineData(false, false, 105)]        // Replace: only the second 15×7 rectangle.
    [InlineData(true, false, 18 * 18 + 105 - 35)] // Ctrl adds, with the rectangle exactly as dragged (not forced square).
    [InlineData(false, true, 18 * 18 - 35)] // Alt subtracts the dragged rectangle (not one grown from its centre).
    [InlineData(true, true, 35)]           // Ctrl+Alt keeps only the 5×7 overlap.
    public void RectangleSelect_ModifiersOnlyChooseTheCombineMode(bool ctrl, bool alt, int expected)
    {
        var (doc, context, _) = MakeContext();
        var tool = new RectangleSelectTool();
        tool.Begin(context, new PointerInput(2, 2, PointerButton.Left));
        tool.Move(context, new PointerInput(20, 20, PointerButton.Left));
        tool.End(context, new PointerInput(20, 20, PointerButton.Left));
        tool.Begin(context, new PointerInput(15, 5, PointerButton.Left, Ctrl: ctrl, Alt: alt));
        tool.Move(context, new PointerInput(30, 12, PointerButton.Left, Ctrl: ctrl, Alt: alt));
        tool.End(context, new PointerInput(30, 12, PointerButton.Left, Ctrl: ctrl, Alt: alt));
        Assert.Equal(expected, SelectedCount(doc));
    }

    [Fact]
    public void EllipseSelect_CtrlAddsWithoutForcingACircle()
    {
        var (doc, context, _) = MakeContext();
        var tool = new EllipseSelectTool();
        tool.Begin(context, new PointerInput(2, 12, PointerButton.Left, Ctrl: true));
        tool.Move(context, new PointerInput(30, 20, PointerButton.Left, Ctrl: true));
        tool.End(context, new PointerInput(30, 20, PointerButton.Left, Ctrl: true));
        // A 28×8 ellipse stays flat: nothing selected well above or below it.
        Assert.True(doc.Selection[16, 16] > 127);
        Assert.Equal(0, doc.Selection[16, 6]);
        Assert.Equal(0, doc.Selection[16, 26]);
    }

    [Fact]
    public void Gradient_CoversTheWholeLayer_StaysEditable_AndIsOneStep()
    {
        var (doc, context, history) = MakeContext();
        var surface = doc.Layers[0].Surface;
        context.PrimaryColor = ColorBgra.Black;
        context.SecondaryColor = ColorBgra.FromArgb(255, 0, 0, 255);
        var tool = new GradientTool();
        tool.Begin(context, new PointerInput(8, 8, PointerButton.Left));
        tool.End(context, new PointerInput(20, 8, PointerButton.Left));
        Assert.Equal(context.PrimaryColor, surface[0, 0]);
        Assert.Equal(context.SecondaryColor, surface[31, 0]);
        Assert.True(tool.IsActive);
        Assert.Empty(history.Items);

        // Drag the end handle, then change a color: both show at once.
        tool.Begin(context, new PointerInput(20, 8, PointerButton.Left));
        tool.End(context, new PointerInput(12, 8, PointerButton.Left));
        Assert.Equal(context.SecondaryColor, surface[13, 0]);
        context.SecondaryColor = ColorBgra.FromArgb(255, 0, 255, 0);
        tool.Update(context);
        Assert.Equal(context.SecondaryColor, surface[13, 0]);

        tool.Commit(context);
        Assert.Single(history.Items);
        history.Undo();
        Assert.Equal(ColorBgra.White, surface[13, 0]);
    }

    [Fact]
    public void Gradient_ReflectedStartsWithThePrimaryColor_AndTransparencyOnlyFades()
    {
        using var surface = new Surface(40, 4, ColorBgra.White);
        GradientEngine.Render(surface, 0, 0, 10, 0, ColorBgra.Black, ColorBgra.White, GradientType.LinearClamped, GradientRepeatType.RepeatReflected, false, null);
        Assert.True(surface[0, 0].R < 20 && surface[9, 0].R > 235 && surface[10, 0].R > 235 && surface[19, 0].R < 20);

        using var fade = new Surface(40, 4, ColorBgra.FromArgb(255, 200, 100, 50));
        GradientEngine.Render(fade, 0, 0, 40, 0, ColorBgra.Black, ColorBgra.White, GradientType.LinearClamped, GradientRepeatType.NoRepeat, true, null);
        Assert.Equal(200, fade[20, 0].R);
        Assert.True(fade[0, 0].A > 245 && fade[39, 0].A < 10);
    }

    [Fact]
    public void CloneStamp_OpacityDoesNotBuildUp_AndAlignedKeepsTheDistance()
    {
        var (doc, context, _) = MakeContext();
        var surface = doc.Layers[0].Surface;
        surface.Fill(new RectI(0, 0, 32, 10), ColorBgra.Black);
        context.Options.BrushWidth = 4;
        context.Options.BrushHardness = 100;
        context.Options.Opacity = 128;
        var tool = new CloneStampTool();
        tool.Begin(context, new PointerInput(5.5, 5.5, PointerButton.Left, Ctrl: true));
        tool.Begin(context, new PointerInput(5.5, 20.5, PointerButton.Left));
        for (int x = 6; x < 20; x++) tool.Move(context, new PointerInput(x + 0.5, 20.5, PointerButton.Left));
        tool.End(context, new PointerInput(19.5, 20.5, PointerButton.Left));
        Assert.InRange(surface[12, 20].R, 125, 130);

        // The next stroke copies from the same distance, 15 px above: white, not the source point again.
        context.Options.Opacity = 255;
        surface.Fill(new RectI(0, 24, 32, 8), ColorBgra.FromArgb(255, 9, 9, 9));
        tool.Begin(context, new PointerInput(28.5, 28.5, PointerButton.Left));
        tool.End(context, new PointerInput(28.5, 28.5, PointerButton.Left));
        Assert.Equal(ColorBgra.White, surface[28, 28]);
    }

    [Fact]
    public void ColorPicker_SamplesWhileDragging_AndIgnoresTheOutside()
    {
        var (doc, context, history) = MakeContext();
        var red = ColorBgra.FromArgb(255, 255, 0, 0);
        doc.Layers[0].Surface[10, 10] = red;
        var tool = new ColorPickerTool();
        tool.Begin(context, new PointerInput(2, 2, PointerButton.Right));
        tool.Move(context, new PointerInput(10.5, 10.5, PointerButton.Right));
        Assert.Equal(red, context.SecondaryColor);
        tool.End(context, new PointerInput(-50, 10, PointerButton.Right));
        Assert.Equal(red, context.SecondaryColor);
        Assert.Empty(history.Items);
        Assert.False(doc.IsDirty);
    }
}
