using BitBrush.Core;
using BitBrush.History;
using BitBrush.Tools;
using Xunit;

namespace BitBrush.Tools.Tests;

public sealed class SelectionShapeTests
{
    private static RectI Drag(SelectionToolBase tool, double x0, double y0, double x1, double y1, Action<ToolOptions>? set = null, bool shift = false)
    {
        var options = new ToolOptions();
        set?.Invoke(options);
        var document = new Document(200, 150);
        var context = new ToolContext { Document = document, History = new HistoryStack(), Options = options };
        tool.Begin(context, new PointerInput(x0, y0, PointerButton.Left, Shift: shift));
        tool.Move(context, new PointerInput(x1, y1, PointerButton.Left, Shift: shift));
        tool.End(context, new PointerInput(x1, y1, PointerButton.Left, Shift: shift));
        return document.Selection.GetBounds();
    }

    [Theory]
    [InlineData(10.3, 10.6, 30.8, 25)]
    [InlineData(60.5, 70.2, 31.9, 65)]
    [InlineData(20.9, 90.1, 25, 60.4)]
    public void Shift_SelectsAnExactSquare_WhereverTheDragStarts(double x0, double y0, double x1, double y1)
    {
        var box = Drag(new RectangleSelectTool(), x0, y0, x1, y1, shift: true);
        Assert.Equal(box.Width, box.Height);
        var circle = Drag(new EllipseSelectTool(), x0, y0, x1, y1, shift: true);
        Assert.Equal(circle.Width, circle.Height);
        Assert.InRange(circle.Width, box.Width - 1, box.Width);
    }

    [Theory]
    [InlineData(100.4, 40.2)]
    [InlineData(12.5, 80.7)]
    public void FixedRatio_KeepsTheProportion(double x, double y)
    {
        var box = Drag(new RectangleSelectTool(), 10.4, 10.7, x, y, o => { o.SelectionDrawMode = SelectionDrawMode.FixedRatio; o.SelectionRatioWidth = 16; o.SelectionRatioHeight = 9; });
        Assert.Equal((10, 10), (box.X, box.Y));
        Assert.Equal(Math.Round(box.Width * 9 / 16.0), box.Height, 1.0);
    }

    [Fact]
    public void FixedSize_IsPlacedAtThePointer()
    {
        void Set(ToolOptions o) { o.SelectionDrawMode = SelectionDrawMode.FixedSize; o.SelectionFixedWidth = 64; o.SelectionFixedHeight = 32; }
        Assert.Equal(new RectI(50, 60, 64, 32), Drag(new RectangleSelectTool(), 10, 10, 50.6, 60.2, Set));
        // A click is enough.
        Assert.Equal(new RectI(7, 8, 64, 32), Drag(new RectangleSelectTool(), 7, 8, 7, 8, Set));
        Assert.Equal(new RectI(180, 140, 20, 10), Drag(new RectangleSelectTool(), 7, 8, 180, 140, Set));
    }

    [Fact]
    public void AClick_StillDeselects_WithARatio()
        => Assert.True(Drag(new RectangleSelectTool(), 10, 10, 10, 10, o => o.SelectionDrawMode = SelectionDrawMode.FixedRatio).IsEmpty);
}

public sealed class BrushStrokeTests
{
    private readonly Document _document = new(200, 100);
    private readonly HistoryStack _history = new();
    private readonly ToolContext _context;

    public BrushStrokeTests() => _context = new ToolContext
    {
        Document = _document,
        History = _history,
        PrimaryColor = new ColorBgra(0, 0, 255, 255),
        Options = new ToolOptions { BrushWidth = 4, BrushHardness = 100 },
    };

    private static PointerInput At(double x, double y, bool shift = false) => new(x, y, PointerButton.Left, Shift: shift);

    private void Stroke(ITool tool, params PointerInput[] points)
    {
        tool.Begin(_context, points[0]);
        foreach (var p in points[1..]) tool.Move(_context, p);
        tool.End(_context, points[^1]);
    }

    private bool Painted(int x, int y) => _document.Layers[0].Surface[x, y] is { R: > 200, G: < 50, A: 255 };

    [Fact]
    public void ShiftClick_DrawsAStraightLineFromTheLastStroke()
    {
        var brush = new PaintBrushTool();
        Stroke(brush, At(20, 20, shift: true)); // nothing to join to yet: a dab
        Assert.True(Painted(20, 20));
        Assert.False(Painted(60, 40));
        Stroke(brush, At(100, 60, shift: true));
        Assert.True(Painted(60, 40));
        Assert.True(Painted(100, 60));
        Stroke(brush, At(100, 20));
        Assert.False(Painted(100, 40));
    }

    [Fact]
    public void Smoothing_CalmsAShakyLine_AndStillReachesTheEnd()
    {
        // How far from the middle a line that shakes by ±8 pixels gets painted.
        int Spread(int smoothing)
        {
            _document.Layers[0].Surface.Clear(ColorBgra.White);
            _context.Options.BrushSmoothing = smoothing;
            Stroke(new PaintBrushTool(), Enumerable.Range(0, 80).Select(i => At(20 + i * 2, 50 + (i % 2 == 0 ? 8 : -8) * (i is > 0 and < 79 ? 1 : 0))).ToArray());
            Assert.True(Painted(178, 50), $"reaches the end at {smoothing}");
            int spread = 0;
            for (int x = 40; x < 160; x++)
                for (int y = 0; y < 100; y++)
                    if (Painted(x, y)) spread = Math.Max(spread, Math.Abs(y - 50));
            return spread;
        }
        Assert.True(Spread(0) >= 8);
        Assert.True(Spread(60) <= 6);
        Assert.Equal(2, _history.Items.Count);
    }
}
