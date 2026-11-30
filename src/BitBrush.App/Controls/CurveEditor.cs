using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace BitBrush.App.Controls;

/// <summary>
/// Interactive transfer-curve graph for the Curves adjustment: luminosity histogram of the source, identity
/// diagonal, the curve exactly as the effect evaluates it, and control points that drag vertically at fixed
/// input levels.
/// </summary>
public sealed class CurveEditor : Control
{
    private const double Pad = 10;
    private readonly double[] _xs;
    private readonly Func<int, double> _getY;
    private readonly Action<int, double> _setY;
    private readonly Func<double, double> _evaluate;
    private double[]? _histogram;
    private int _drag = -1;
    private int _hover = -1;

    public CurveEditor(double[] xs, Func<int, double> getY, Action<int, double> setY, Func<double, double> evaluate)
    {
        _xs = xs;
        _getY = getY;
        _setY = setY;
        _evaluate = evaluate;
        Height = 236;
        Cursor = new Cursor(StandardCursorType.Hand);
        Focusable = true;
    }

    /// <summary>256 luminosity counts; normalised for display on assignment.</summary>
    public void SetHistogram(long[] counts)
    {
        // Square-root scaling keeps sparse tones visible next to a dominant background tone.
        double max = 0;
        var h = new double[256];
        for (int i = 0; i < 256; i++) { h[i] = Math.Sqrt(counts[i]); max = Math.Max(max, h[i]); }
        if (max > 0) for (int i = 0; i < 256; i++) h[i] /= max;
        _histogram = h;
        InvalidateVisual();
    }

    private Rect Plot => new(Pad, Pad, Math.Max(10, Bounds.Width - 2 * Pad), Math.Max(10, Bounds.Height - 2 * Pad - 14));

    private Point ToScreen(double x, double y)
    {
        var p = Plot;
        return new Point(p.X + x / 255.0 * p.Width, p.Bottom - y / 255.0 * p.Height);
    }

    public override void Render(DrawingContext context)
    {
        var p = Plot;
        context.DrawRectangle(new SolidColorBrush(Color.FromRgb(20, 22, 28)), new Pen(new SolidColorBrush(Color.FromArgb(70, 130, 138, 160)), 1), p, 6, 6);

        if (_histogram is { } hist)
        {
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(p.X, p.Bottom), true);
                for (int i = 0; i < 256; i++) g.LineTo(new Point(p.X + i / 255.0 * p.Width, p.Bottom - hist[i] * p.Height * 0.92));
                g.LineTo(new Point(p.Right, p.Bottom));
                g.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(Color.FromArgb(46, 200, 206, 220)), null, geo);
        }

        var grid = new Pen(new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)), 1);
        for (int i = 1; i < 4; i++)
        {
            double gx = p.X + p.Width * i / 4, gy = p.Y + p.Height * i / 4;
            context.DrawLine(grid, new Point(gx, p.Y), new Point(gx, p.Bottom));
            context.DrawLine(grid, new Point(p.X, gy), new Point(p.Right, gy));
        }
        context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), 1, new DashStyle(new double[] { 3, 3 }, 0)),
            new Point(p.X, p.Bottom), new Point(p.Right, p.Y));

        using (context.PushClip(p))
        {
            var curve = new StreamGeometry();
            using (var g = curve.Open())
            {
                for (int i = 0; i <= 255; i++)
                {
                    var pt = ToScreen(i, Math.Clamp(_evaluate(i), 0, 255));
                    if (i == 0) g.BeginFigure(pt, false); else g.LineTo(pt);
                }
                g.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(96, 165, 250)), 2), curve);
        }

        for (int i = 0; i < _xs.Length; i++)
        {
            var c = ToScreen(_xs[i], _getY(i));
            bool hot = i == _drag || i == _hover;
            context.DrawEllipse(hot ? new SolidColorBrush(Color.FromRgb(59, 130, 246)) : Brushes.White,
                new Pen(new SolidColorBrush(hot ? Colors.White : Color.FromRgb(59, 130, 246)), 2), c, hot ? 6.5 : 5, hot ? 6.5 : 5);
        }

        int active = _drag >= 0 ? _drag : _hover;
        string label = active >= 0
            ? $"Input {_xs[active]:0}  →  Output {_getY(active):0}"
            : "Drag a point up or down to reshape the curve";
        var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11,
            new SolidColorBrush(Color.FromArgb(active >= 0 ? (byte)230 : (byte)140, 220, 226, 236)));
        context.DrawText(ft, new Point(p.X, p.Bottom + 3));
    }

    private int HitTest(Point pos, bool nearestByX)
    {
        int best = -1;
        double bestD = 12 * 12;
        for (int i = 0; i < _xs.Length; i++)
        {
            var c = ToScreen(_xs[i], _getY(i));
            double d = (c.X - pos.X) * (c.X - pos.X) + (c.Y - pos.Y) * (c.Y - pos.Y);
            if (d < bestD) { bestD = d; best = i; }
        }
        if (best >= 0 || !nearestByX) return best;
        // A press elsewhere grabs the control point whose input level is closest.
        double bestDx = double.MaxValue;
        for (int i = 0; i < _xs.Length; i++)
        {
            double dx = Math.Abs(ToScreen(_xs[i], 0).X - pos.X);
            if (dx < bestDx) { bestDx = dx; best = i; }
        }
        return best;
    }

    private void DragTo(Point pos)
    {
        var p = Plot;
        double y = Math.Round(Math.Clamp((p.Bottom - pos.Y) / p.Height * 255, 0, 255));
        _setY(_drag, y);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pt = e.GetCurrentPoint(this);
        if (!pt.Properties.IsLeftButtonPressed) return;
        _drag = HitTest(pt.Position, nearestByX: true);
        if (_drag < 0) return;
        e.Pointer.Capture(this);
        DragTo(pt.Position);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);
        if (_drag >= 0)
        {
            DragTo(pos);
            return;
        }
        int hover = HitTest(pos, nearestByX: false);
        if (hover != _hover)
        {
            _hover = hover;
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag < 0) return;
        _drag = -1;
        e.Pointer.Capture(null);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hover >= 0 && _drag < 0) { _hover = -1; InvalidateVisual(); }
    }
}
