using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BitBrush.Core;

namespace BitBrush.App.Controls;

public enum RulerOrientation
{
    Horizontal,
    Vertical,
}

/// <summary>High-contrast image-space ruler with 3-tier subdivisions, document extent band, and live cursor marker.</summary>
public sealed class RulerControl : Control
{
    private static readonly IBrush GuideBrush = new SolidColorBrush(Color.FromRgb(6, 182, 212));
    private static readonly IBrush ExtentAccent = new SolidColorBrush(Color.FromRgb(59, 130, 246));

    // Ticks and labels only change when the view, size, unit or theme changes. They are cached as geometry and
    // pre-shaped text, so the per-mouse-move redraw (to move the cursor marker) does no layout or allocation.
    private object? _cacheKey;
    private readonly StreamGeometry?[] _ticks = new StreamGeometry?[3];
    private readonly List<(FormattedText Text, Point At)> _labels = new();
    private IBrush _bg = Brushes.Transparent, _span = Brushes.Transparent, _tick = Brushes.Gray, _text = Brushes.Gray, _cursor = Brushes.DodgerBlue;

    public RulerOrientation Orientation { get; set; }
    public CanvasControl? Canvas { get; set; }
    public MeasurementUnit Unit { get; set; } = MeasurementUnit.Pixel;
    public double Dpi { get; set; } = 96;
    public double? CursorPos { get; set; }
    public bool ShowGuides { get; set; } = true;

    /// <summary>A guide is being dragged from here, at a position on the canvas.</summary>
    public event Action<Point>? GuidePressed;
    public event Action<Point>? GuideMoved;
    public event Action? GuideReleased;
    private bool _pressed, _dragging;
    private Point _pressedAt;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Canvas?.Document is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressed = true;
        _dragging = false;
        _pressedAt = e.GetPosition(Canvas);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_pressed || Canvas is null) return;
        var at = e.GetPosition(Canvas);
        if (!_dragging)
        {
            // A click on the ruler must not move a guide.
            if (Math.Abs(at.X - _pressedAt.X) + Math.Abs(at.Y - _pressedAt.Y) < 3) return;
            _dragging = true;
            GuidePressed?.Invoke(_pressedAt);
        }
        GuideMoved?.Invoke(at);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        EndDrag();
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag();
    }

    private void EndDrag()
    {
        bool dragged = _dragging;
        _pressed = _dragging = false;
        if (dragged) GuideReleased?.Invoke();
    }

    public RulerControl()
    {
        MinHeight = 22;
        MinWidth = 22;
        ClipToBounds = true;
        ActualThemeVariantChanged += (_, _) => { _cacheKey = null; InvalidateVisual(); };
    }

    private IBrush Resource(string key, IBrush fallback)
        => this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;

    private double UnitScale => Unit switch
    {
        MeasurementUnit.Inch => Dpi,
        MeasurementUnit.Centimeter => Dpi / 2.54,
        _ => 1.0,
    };

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Canvas?.Document is null)
        {
            context.FillRectangle(Resource("StudioRulerBg", Brushes.Transparent), new Rect(Bounds.Size));
            return;
        }
        bool horizontal = Orientation == RulerOrientation.Horizontal;
        double zoom = Canvas.Zoom;
        double offset = horizontal ? Canvas.OffsetX : Canvas.OffsetY;
        double length = horizontal ? Bounds.Width : Bounds.Height;
        double docLength = horizontal ? Canvas.Document.Width : Canvas.Document.Height;
        var key = (horizontal, Bounds.Width, Bounds.Height, zoom, offset, docLength, Unit, Dpi, ActualThemeVariant);
        if (!Equals(key, _cacheKey))
        {
            _cacheKey = key;
            Rebuild(horizontal, zoom, offset, length);
        }

        context.FillRectangle(_bg, new Rect(Bounds.Size));
        double docStart = offset, docEnd = offset + docLength * zoom;
        double spanLeft = Math.Clamp(docStart, 0, length), spanRight = Math.Clamp(docEnd, 0, length);
        if (spanRight > spanLeft)
        {
            context.FillRectangle(_span, horizontal
                ? new Rect(spanLeft, 0, spanRight - spanLeft, Bounds.Height)
                : new Rect(0, spanLeft, Bounds.Width, spanRight - spanLeft));
        }
        var tickPen = new Pen(_tick, 1);
        for (int i = 0; i < 3; i++)
        {
            if (_ticks[i] is { } g)
            {
                using (context.PushOpacity(i switch { 0 => 1.0, 1 => 0.75, _ => 0.5 }))
                    context.DrawGeometry(null, tickPen, g);
            }
        }
        foreach (var (text, at) in _labels)
        {
            if (horizontal) context.DrawText(text, at);
            else
            {
                using (context.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(at.X, at.Y)))
                    context.DrawText(text, new Point(0, 0));
            }
        }

        var accentPen = new Pen(ExtentAccent, 1.5);
        if (horizontal)
        {
            context.DrawLine(accentPen, new Point(docStart, 0), new Point(docStart, Bounds.Height));
            context.DrawLine(accentPen, new Point(docEnd, 0), new Point(docEnd, Bounds.Height));
        }
        else
        {
            context.DrawLine(accentPen, new Point(0, docStart), new Point(Bounds.Width, docStart));
            context.DrawLine(accentPen, new Point(0, docEnd), new Point(Bounds.Width, docEnd));
        }

        if (ShowGuides)
        {
            // The mark to take hold of a guide that crosses this ruler.
            foreach (var guide in Canvas.Document.Guides.Where(g => g.Vertical == horizontal))
            {
                double at = Math.Round(offset + guide.Position * zoom) + 0.5;
                context.DrawGeometry(GuideBrush, null, new PolylineGeometry(horizontal
                    ? new[] { new Point(at - 5, 0), new Point(at + 5, 0), new Point(at, 9) }
                    : new[] { new Point(0, at - 5), new Point(0, at + 5), new Point(9, at) }, true));
            }
        }

        if (CursorPos is { } pos)
        {
            double cs = offset + pos * zoom;
            if (cs >= 0 && cs <= length)
            {
                // A small filled marker plus a hairline reads better than a bare line at ruler size.
                var cPen = new Pen(_cursor, 1.2);
                if (horizontal)
                {
                    context.DrawLine(cPen, new Point(cs, 0), new Point(cs, Bounds.Height));
                    var tri = new PolylineGeometry(new[] { new Point(cs - 4, Bounds.Height - 5), new Point(cs + 4, Bounds.Height - 5), new Point(cs, Bounds.Height) }, true);
                    context.DrawGeometry(_cursor, null, tri);
                }
                else
                {
                    context.DrawLine(cPen, new Point(0, cs), new Point(Bounds.Width, cs));
                    var tri = new PolylineGeometry(new[] { new Point(Bounds.Width - 5, cs - 4), new Point(Bounds.Width - 5, cs + 4), new Point(Bounds.Width, cs) }, true);
                    context.DrawGeometry(_cursor, null, tri);
                }
            }
        }
    }

    private void Rebuild(bool horizontal, double zoom, double offset, double length)
    {
        _bg = Resource("StudioRulerBg", Brushes.Transparent);
        _span = Resource("StudioRulerSpan", Brushes.Transparent);
        _tick = Resource("StudioRulerTick", Brushes.Gray);
        _text = Resource("StudioRulerText", Brushes.Gray);
        _cursor = Resource("StudioAccentBrush", Brushes.DodgerBlue);
        _labels.Clear();

        double pixelsPerUnit = zoom * UnitScale;
        double majorStep = ChooseMajorStep(pixelsPerUnit);
        double majorScreen = majorStep * pixelsPerUnit;
        int divisions = majorScreen >= 75 ? 10 : majorScreen >= 40 ? 5 : 2;
        double minorStep = majorStep / divisions;
        long startMajor = (long)Math.Floor((-offset / pixelsPerUnit) / majorStep) - 1;
        long endMajor = (long)Math.Ceiling(((length - offset) / pixelsPerUnit) / majorStep) + 1;
        var geoms = new[] { new StreamGeometry(), new StreamGeometry(), new StreamGeometry() };
        var ctxs = geoms.Select(g => g.Open()).ToArray();
        var typeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Medium);
        double thickness = horizontal ? Bounds.Height : Bounds.Width;
        for (long m = startMajor; m <= endMajor; m++)
        {
            double majorVal = m * majorStep;
            for (int d = 0; d < divisions; d++)
            {
                double u = majorVal + d * minorStep;
                double screen = Math.Round(offset + u * pixelsPerUnit) + 0.5;
                if (screen < -20 || screen > length + 20) continue;
                bool isMajor = d == 0;
                bool isMid = !isMajor && divisions == 10 && d == 5;
                int cls = isMajor ? 0 : isMid ? 1 : 2;
                double tick = isMajor ? thickness - 3 : isMid ? 7 : 4;
                var gc = ctxs[cls];
                if (horizontal)
                {
                    gc.BeginFigure(new Point(screen, Bounds.Height - tick), false);
                    gc.LineTo(new Point(screen, Bounds.Height));
                }
                else
                {
                    gc.BeginFigure(new Point(Bounds.Width - tick, screen), false);
                    gc.LineTo(new Point(Bounds.Width, screen));
                }
                gc.EndFigure(false);
                if (isMajor)
                {
                    var ft = new FormattedText(FormatUnit(u), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 9.5, _text);
                    _labels.Add((ft, horizontal ? new Point(screen + 3, 2) : new Point(2, screen + ft.Width + 3)));
                }
            }
        }
        foreach (var gc in ctxs) gc.Dispose();
        for (int i = 0; i < 3; i++) _ticks[i] = geoms[i];
    }

    private string FormatUnit(double value)
    {
        if (Math.Abs(value) < 1e-6) value = 0;
        if (Unit == MeasurementUnit.Pixel) return value.ToString("0", CultureInfo.InvariantCulture);
        return Math.Abs(value) >= 10 || Math.Abs(value - Math.Round(value)) < 1e-4
            ? value.ToString("0", CultureInfo.InvariantCulture)
            : value.ToString("0.0", CultureInfo.InvariantCulture);
    }

    private static double ChooseMajorStep(double pixelsPerUnit)
    {
        double[] candidates = { 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000 };
        foreach (var c in candidates)
        {
            if (c * pixelsPerUnit >= 72) return c;
        }
        return 10000;
    }
}
