namespace BitBrush.Tools;

/// <summary>
/// The lines that a dragged point or box is drawn to when it comes near: guides, and the edges and the middle of the
/// image. Remembers which lines were last hit, so that the canvas can show them.
/// </summary>
public sealed class SnapLines(IReadOnlyList<double> x, IReadOnlyList<double> y, double tolerance)
{
    public double? HitX { get; private set; }
    public double? HitY { get; private set; }

    public (double X, double Y) Point(double px, double py)
    {
        HitX = Nearest(x, px);
        HitY = Nearest(y, py);
        return (HitX ?? px, HitY ?? py);
    }

    /// <summary>How far to move a box so that one of its edges or its middle lies on a line.</summary>
    public (double Dx, double Dy) Box(double left, double top, double right, double bottom)
    {
        (double dx, HitX) = Align(x, left, right);
        (double dy, HitY) = Align(y, top, bottom);
        return (dx, dy);
    }

    private double? Nearest(IReadOnlyList<double> lines, double at)
    {
        double? best = null;
        double reach = tolerance;
        foreach (double line in lines)
        {
            if (Math.Abs(line - at) > reach) continue;
            reach = Math.Abs(line - at);
            best = line;
        }
        return best;
    }

    private (double Offset, double? Hit) Align(IReadOnlyList<double> lines, double from, double to)
    {
        (double Offset, double? Hit) best = (0, null);
        foreach (double at in new[] { from, to, (from + to) / 2 })
        {
            if (Nearest(lines, at) is { } line && (best.Hit is null || Math.Abs(line - at) < Math.Abs(best.Offset))) best = (line - at, line);
        }
        return best;
    }
}
