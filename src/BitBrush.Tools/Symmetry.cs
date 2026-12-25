namespace BitBrush.Tools;

public enum SymmetryMode
{
    Off,
    LeftRight,
    TopBottom,
    Quarters,
    Radial,
}

/// <summary>One of the copies a symmetric stroke consists of: where a point of the original stroke goes in it.</summary>
public readonly record struct SymmetryCopy(double M11, double M12, double M21, double M22, double Dx, double Dy)
{
    public static readonly SymmetryCopy Identity = new(1, 0, 0, 1, 0, 0);

    public (double X, double Y) Apply(double x, double y) => (M11 * x + M12 * y + Dx, M21 * x + M22 * y + Dy);

    /// <summary>All copies for an image of the given size, the original stroke first.</summary>
    public static IReadOnlyList<SymmetryCopy> For(ToolOptions options, int width, int height)
    {
        var flipX = new SymmetryCopy(-1, 0, 0, 1, width, 0);
        var flipY = new SymmetryCopy(1, 0, 0, -1, 0, height);
        switch (options.Symmetry)
        {
            case SymmetryMode.LeftRight: return new[] { Identity, flipX };
            case SymmetryMode.TopBottom: return new[] { Identity, flipY };
            case SymmetryMode.Quarters: return new[] { Identity, flipX, flipY, new SymmetryCopy(-1, 0, 0, -1, width, height) };
            case SymmetryMode.Radial:
                int count = Math.Clamp(options.SymmetrySegments, 2, 32);
                var copies = new SymmetryCopy[count];
                double cx = width / 2.0, cy = height / 2.0;
                for (int i = 0; i < count; i++)
                {
                    var (sin, cos) = Math.SinCos(2 * Math.PI * i / count);
                    copies[i] = i == 0 ? Identity : new SymmetryCopy(cos, -sin, sin, cos, cx - cos * cx + sin * cy, cy - sin * cx - cos * cy);
                }
                return copies;
            default: return new[] { Identity };
        }
    }

    /// <summary>The lines the image is mirrored or divided at, as ends of segments that cross the whole image.</summary>
    public static IReadOnlyList<(double X1, double Y1, double X2, double Y2)> Axes(ToolOptions options, int width, int height)
    {
        double cx = width / 2.0, cy = height / 2.0;
        var vertical = (cx, 0.0, cx, (double)height);
        var horizontal = (0.0, cy, (double)width, cy);
        switch (options.Symmetry)
        {
            case SymmetryMode.LeftRight: return new[] { vertical };
            case SymmetryMode.TopBottom: return new[] { horizontal };
            case SymmetryMode.Quarters: return new[] { vertical, horizontal };
            case SymmetryMode.Radial:
                int count = Math.Clamp(options.SymmetrySegments, 2, 32);
                return Enumerable.Range(0, count).Select(i =>
                {
                    var (sin, cos) = Math.SinCos(2 * Math.PI * i / count - Math.PI / 2);
                    // Up to the edge of the image in this direction.
                    double reach = Math.Min(Math.Abs(cos) < 1e-9 ? double.MaxValue : cx / Math.Abs(cos), Math.Abs(sin) < 1e-9 ? double.MaxValue : cy / Math.Abs(sin));
                    return (cx, cy, cx + cos * reach, cy + sin * reach);
                }).ToList();
            default: return Array.Empty<(double, double, double, double)>();
        }
    }
}
