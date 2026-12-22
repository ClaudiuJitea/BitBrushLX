using BitBrush.Core;
using BitBrush.History;
using Xunit;

namespace BitBrush.Tools.Tests;

public sealed class PencilToolTests
{
    private readonly Document _doc = new(32, 32);
    private readonly ToolContext _context;
    private readonly HistoryStack _history = new(4 * 1024 * 1024);
    private readonly PencilTool _tool = new();

    public PencilToolTests()
    {
        _doc.Layers[0].ReplaceSurface(new Surface(32, 32, ColorBgra.White));
        _context = new ToolContext { Document = _doc, Options = new ToolOptions(), History = _history, ViewZoom = 8 };
    }

    private static PointerInput At(int x, int y, bool shift = false, PointerButton button = PointerButton.Left)
        => new(x + 0.5, y + 0.5, button, Shift: shift);

    private void Stroke(params PointerInput[] points)
    {
        _tool.Begin(_context, points[0]);
        foreach (var p in points.Skip(1)) _tool.Move(_context, p);
        _tool.End(_context, points[^1]);
    }

    private (int X, int Y)[] Painted(ColorBgra? color = null)
    {
        var s = _doc.Layers[0].Surface;
        return (from y in Enumerable.Range(0, 32)
                from x in Enumerable.Range(0, 32)
                where color is { } c ? s[x, y] == c : s[x, y] != ColorBgra.White
                select (x, y)).ToArray();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PixelPerfect_DropsCornerPixels(bool enabled)
    {
        _context.Options.PencilPixelPerfect = enabled;
        Stroke(At(5, 5), At(6, 5), At(6, 6), At(7, 6), At(7, 7));
        var expected = enabled
            ? new[] { (5, 5), (6, 6), (7, 7) }
            : new[] { (5, 5), (6, 5), (6, 6), (7, 6), (7, 7) };
        Assert.Equal(expected, Painted());
    }

    [Fact]
    public void PixelPerfect_KeepsPixelsAnEarlierPartOfTheStrokePainted()
    {
        // The return trip turns a corner on (6, 5), which the outward line needs.
        Stroke(At(4, 5), At(9, 5), At(9, 8), At(6, 8), At(6, 5), At(5, 5), At(5, 4));
        for (int x = 4; x <= 8; x++) Assert.Contains((x, 5), Painted());
    }

    [Theory]
    [InlineData(1, PencilTip.Square, 1)]
    [InlineData(2, PencilTip.Square, 4)]
    [InlineData(5, PencilTip.Square, 25)]
    [InlineData(1, PencilTip.Round, 1)]
    [InlineData(2, PencilTip.Round, 4)]
    [InlineData(3, PencilTip.Round, 5)]
    [InlineData(4, PencilTip.Round, 12)]
    [InlineData(5, PencilTip.Round, 21)]
    public void Tip_PaintsExactPixels(int size, PencilTip tip, int count)
    {
        _context.Options.PencilSize = size;
        _context.Options.PencilTip = tip;
        Stroke(At(16, 16));
        Assert.Equal(count, Painted().Length);
        Assert.Contains((16, 16), Painted());
    }

    [Fact]
    public void Tip_IsClippedAtTheImageEdge()
    {
        _context.Options.PencilSize = 5;
        Stroke(At(0, 0));
        Assert.Equal(9, Painted().Length);
    }

    [Fact]
    public void ShiftClick_JoinsToTheLastPoint()
    {
        Stroke(At(2, 2));
        Stroke(At(10, 2, shift: true));
        Assert.Equal(Enumerable.Range(2, 9).Select(x => (x, 2)), Painted());
        Assert.Equal(2, _history.Items.Count());
        _history.Undo();
        Assert.Equal(new[] { (2, 2) }, Painted());
    }

    [Fact]
    public void ShiftDrag_AfterAnEarlierStroke_StartsAtThePressPoint()
    {
        Stroke(At(2, 20));
        Stroke(At(10, 5, shift: true), At(20, 6, shift: true));
        Assert.Equal(Enumerable.Range(10, 11).Select(x => (x, 5)).Append((2, 20)), Painted());
    }

    [Theory]
    [InlineData(20, 6, 15, 0)]
    [InlineData(6, 20, 0, 15)]
    [InlineData(16, 15, 11, 11)]
    public void ShiftDrag_SnapsToStraightAndDiagonal(int x, int y, int dx, int dy)
    {
        Stroke(At(5, 5, shift: true), At(12, 30, shift: true), At(x, y, shift: true));
        var expected = Enumerable.Range(0, Math.Max(dx, dy) + 1).Select(i => (5 + Math.Min(i, dx), 5 + Math.Min(i, dy)));
        Assert.Equal(expected, Painted());
    }

    [Fact]
    public void ShiftDrag_TwoToOne_HasEvenSteps()
    {
        Stroke(At(5, 5, shift: true), At(16, 10, shift: true));
        var rows = Painted().GroupBy(p => p.Y).ToArray();
        Assert.True(rows.Length > 3);
        Assert.All(rows, r => Assert.Equal(2, r.Count()));
    }

    [Fact]
    public void ShiftDuringAStroke_KeepsTheFreehandPart()
    {
        Stroke(At(2, 2), At(6, 2), At(6, 9, shift: true), At(12, 2, shift: true));
        Assert.Equal(Enumerable.Range(2, 11).Select(x => (x, 2)), Painted());
    }

    [Theory]
    [InlineData(PointerButton.Left)]
    [InlineData(PointerButton.Right)]
    public void AutoErase_SwapsColorWhenStartingOnTheDrawingColor(PointerButton button)
    {
        var red = ColorBgra.FromArgb(255, 255, 0, 0);
        var blue = ColorBgra.FromArgb(255, 0, 0, 255);
        _context.PrimaryColor = red;
        _context.SecondaryColor = blue;
        var (own, other) = button == PointerButton.Left ? (red, blue) : (blue, red);
        _context.Options.PencilAutoErase = true;
        Stroke(At(5, 5, button: button), At(8, 5, button: button));
        Assert.Equal(4, Painted(own).Length);
        Stroke(At(6, 5, button: button), At(7, 5, button: button));
        Assert.Equal(new[] { (6, 5), (7, 5) }, Painted(other));
    }

    [Fact]
    public void Cancel_RestoresTheLayer()
    {
        _tool.Begin(_context, At(3, 3));
        _tool.Move(_context, At(12, 9, shift: true));
        _tool.Cancel(_context);
        Assert.Empty(Painted());
        Assert.Empty(_history.Items);
    }
}
