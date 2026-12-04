namespace BitBrush.Imaging;

/// <summary>
/// Natural cubic spline through sorted control points, transcribed from pyrochild's SplineInterpolator
/// (Numerical Recipes' spline/splint with zero second derivatives at both ends).
/// </summary>
public sealed class SplineInterpolator
{
    private readonly SortedList<double, double> _points = new();
    private double[]? _y2;

    public int Count => _points.Count;

    public void Add(double x, double y)
    {
        _points[x] = y;
        _y2 = null;
    }

    public double Interpolate(double x)
    {
        _y2 ??= PreCompute();
        var keys = _points.Keys;
        var values = _points.Values;
        int lo = 0;
        int hi = values.Count - 1;
        if (hi < 1) return hi == 0 ? values[0] : 0;
        while (hi - lo > 1)
        {
            int mid = (hi + lo) >> 1;
            if (keys[mid] > x) hi = mid;
            else lo = mid;
        }
        double h = keys[hi] - keys[lo];
        double a = (keys[hi] - x) / h;
        double b = (x - keys[lo]) / h;
        return a * values[lo] + b * values[hi] + ((a * a * a - a) * _y2[lo] + (b * b * b - b) * _y2[hi]) * (h * h) / 6.0;
    }

    private double[] PreCompute()
    {
        int count = _points.Count;
        var keys = _points.Keys;
        var values = _points.Values;
        var u = new double[count];
        var y2 = new double[count];
        for (int i = 1; i < count - 1; i++)
        {
            double span = keys[i + 1] - keys[i - 1];
            double sig = (keys[i] - keys[i - 1]) / span;
            double p = sig * y2[i - 1] + 2.0;
            y2[i] = (sig - 1.0) / p;
            double d = (values[i + 1] - values[i]) / (keys[i + 1] - keys[i]) - (values[i] - values[i - 1]) / (keys[i] - keys[i - 1]);
            u[i] = (6.0 * d / span - sig * u[i - 1]) / p;
        }
        if (count > 0) y2[count - 1] = 0;
        for (int k = count - 2; k >= 0; k--) y2[k] = y2[k] * y2[k + 1] + u[k];
        return y2;
    }
}

/// <summary>Turns curve control points into lookup tables the way Curves+ does (ConfigToken.MakeUop).</summary>
public static class CurveMath
{
    public const int Spline = 0;
    public const int Linear = 1;
    public const int Pencil = 2;

    /// <summary>pyrochild's ClampToByte(double): clamp, then truncate.</summary>
    public static byte ClampToByte(double value) => value > 255.0 ? (byte)255 : value < 0.0 ? (byte)0 : (byte)value;

    public static byte[] BuildTable(IReadOnlyList<CurvePoint> points, int drawMode, int entries = 256)
    {
        var table = new byte[entries];
        int count = points.Count;
        if (count == 0)
        {
            for (int i = 0; i < entries; i++) table[i] = (byte)Math.Min(255, i);
            return table;
        }
        switch (drawMode)
        {
            case Linear:
                FillLinear(points, table);
                break;
            case Pencil:
            {
                // The original indexes the point list by key; a pencil curve holds every key. Keys a
                // hand-built curve lacks fall back to the straight line between their neighbours.
                FillLinear(points, table);
                foreach (var p in points)
                {
                    if (p.X >= 0 && p.X < entries) table[p.X] = (byte)p.Y;
                }
                break;
            }
            default:
            {
                var spline = new SplineInterpolator();
                foreach (var p in points) spline.Add(p.X, p.Y);
                for (int i = 0; i < entries; i++) table[i] = ClampToByte(spline.Interpolate(i));
                break;
            }
        }
        return table;
    }

    private static void FillLinear(IReadOnlyList<CurvePoint> points, byte[] table)
    {
        for (int m = 0; m < points.Count - 1; m++)
        {
            var a = points[m];
            var b = points[m + 1];
            for (int n = a.X; n <= b.X; n++)
            {
                if (n < 0 || n >= table.Length) continue;
                double t = b.X == a.X ? 0 : (n - a.X) / (double)(b.X - a.X);
                table[n] = (byte)(a.Y + (b.Y - a.Y) * t);
            }
        }
    }
}
