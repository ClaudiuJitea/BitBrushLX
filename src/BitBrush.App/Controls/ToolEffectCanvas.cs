using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using BitBrush.Core;

namespace BitBrush.App.Controls;

/// <summary>
/// Picture canvas for interactive tool effects: zoom, pan, checkerboard, selection outline and a brush
/// ring. It reports pointer positions in document pixels, which is what an
/// <see cref="BitBrush.Imaging.IInteractiveEffectSession"/> expects.
/// </summary>
public sealed class ToolEffectCanvas : Control
{
    /// <summary>The original Liquify dialog's zoom ladder, 1 % to 1600 %.</summary>
    public static readonly double[] ZoomFactors =
    {
        0.01, 0.02, 0.03, 0.04, 0.05, 0.06, 0.08, 0.12, 0.16, 0.25,
        0.33, 0.50, 0.66, 1.00, 1.50, 2.00, 3.00, 4.00, 5.00, 6.00,
        7.00, 8.00, 12.00, 16.00,
    };

    private IBrush _backdrop = new ImmutableSolidColorBrush(Color.FromRgb(24, 26, 32));
    private static readonly IPen RingPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(220, 8, 8, 10)), 2.2);
    private static readonly IPen RingInnerPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(220, 255, 255, 255)), 1.0);
    private static readonly IPen SelectionPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(230, 96, 165, 250)), 1.2, new ImmutableDashStyle(new double[] { 4, 4 }, 0));

    private WriteableBitmap? _image;
    private int _imageWidth;
    private int _imageHeight;
    private double _zoom = 1.0;
    private double _offsetX;
    private double _offsetY;
    private bool _centered;
    private bool _panning;
    private bool _dragging;
    private Point _panStart;
    private double _panOffsetX;
    private double _panOffsetY;
    private Point _hover;
    private bool _hoverInside;
    private SelectionMask? _selection;
    private ImageBrush? _checker;
    private WriteableBitmap? _checkerBitmap;

    public ToolEffectCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Cross);
        ActualThemeVariantChanged += (_, _) => { _checker = null; InvalidateVisual(); };
    }

    public int BrushSize { get; set; } = 50;

    /// <summary>When true a right-button drag, or a Ctrl + left-button drag, is an alternate stroke (Twist turns the other way with it).</summary>
    public bool AllowRightButton { get; set; }

    /// <summary>True when the stroke in progress is an alternate one: right button, or Ctrl held with the left button.</summary>
    public bool LastPressWasRight { get; private set; }
    public bool SpacePan { get; set; }

    private IBrush? _backdropOverride;

    /// <summary>
    /// Backdrop behind the picture. When not set explicitly the canvas uses the theme's StudioCanvasBg, looked up
    /// at render time so it matches the dark or light theme (and follows a theme switch while the dialog is open).
    /// </summary>
    public IBrush BackdropBrush
    {
        get => _backdropOverride ?? ThemeBackdrop();
        set
        {
            _backdropOverride = value;
            InvalidateVisual();
        }
    }

    private IBrush ThemeBackdrop()
        => this.TryFindResource("StudioCanvasBg", ActualThemeVariant, out var value) && value is IBrush brush ? brush : _backdrop;


    public double Zoom => _zoom;

    public event Action<int, int>? ImagePointerDown;
    public event Action<int, int>? ImagePointerMove;
    public event Action? ImagePointerUp;
    public event Action<double>? ZoomChanged;

    public void SetImage(WriteableBitmap image, int width, int height)
    {
        _image = image;
        _imageWidth = width;
        _imageHeight = height;
        _centered = false;
        InvalidateVisual();
    }

    public void SetSelection(SelectionMask? selection)
    {
        _selection = selection;
        InvalidateVisual();
    }

    /// <summary>100 % zoom, image centred on the viewport.</summary>
    public void CenterAtActualSize()
    {
        _zoom = 1.0;
        CenterImage();
        ZoomChanged?.Invoke(_zoom);
        InvalidateVisual();
    }

    public void CenterImage()
    {
        if (_imageWidth <= 0 || _imageHeight <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        _offsetX = (Bounds.Width - _imageWidth * _zoom) / 2.0;
        _offsetY = (Bounds.Height - _imageHeight * _zoom) / 2.0;
        _centered = true;
    }

    public void SetZoom(double zoom)
    {
        zoom = Math.Clamp(zoom, ZoomFactors[0], ZoomFactors[^1]);
        if (Math.Abs(zoom - _zoom) < 1e-9) return;
        var anchor = new Point(Bounds.Width / 2.0, Bounds.Height / 2.0);
        ZoomAt(anchor, zoom / _zoom);
    }

    public void ZoomIn()
    {
        foreach (double factor in ZoomFactors)
        {
            if (factor > _zoom + 1e-6)
            {
                SetZoom(factor);
                return;
            }
        }
    }

    public void ZoomOut()
    {
        for (int i = ZoomFactors.Length - 1; i >= 0; i--)
        {
            if (ZoomFactors[i] < _zoom - 1e-6)
            {
                SetZoom(ZoomFactors[i]);
                return;
            }
        }
    }

    private void ZoomAt(Point anchor, double factor)
    {
        if (_image is null || factor <= 0) return;
        double old = _zoom;
        double next = Math.Clamp(_zoom * factor, ZoomFactors[0], ZoomFactors[^1]);
        if (Math.Abs(next - old) < 1e-9) return;
        double imageX = (anchor.X - _offsetX) / old;
        double imageY = (anchor.Y - _offsetY) / old;
        _zoom = next;
        _offsetX = anchor.X - imageX * _zoom;
        _offsetY = anchor.Y - imageY * _zoom;
        ZoomChanged?.Invoke(_zoom);
        InvalidateVisual();
    }

    public void NotifyImageChanged(RectI dirty)
    {
        if (_image is null) return;
        dirty = dirty.Intersect(RectI.Bounds(_imageWidth, _imageHeight));
        InvalidateVisual();
    }

    public void NotifyAllChanged()
    {
        if (_image is null) return;
        InvalidateVisual();
    }

    private int ToImageX(double x) => (int)((x - _offsetX) / _zoom);
    private int ToImageY(double y) => (int)((y - _offsetY) / _zoom);

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        if (!_centered && _image is not null) CenterImage();
        return size;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        bool pan = point.Properties.IsMiddleButtonPressed || (SpacePan && point.Properties.IsLeftButtonPressed);
        if (pan)
        {
            _panning = true;
            _panStart = point.Position;
            _panOffsetX = _offsetX;
            _panOffsetY = _offsetY;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        bool right = point.Properties.IsRightButtonPressed && AllowRightButton;
        if (!point.Properties.IsLeftButtonPressed && !right) return;
        LastPressWasRight = AllowRightButton
            && ((right && !point.Properties.IsLeftButtonPressed) || e.KeyModifiers.HasFlag(KeyModifiers.Control));
        _dragging = true;
        _hover = point.Position;
        _hoverInside = true;
        e.Pointer.Capture(this);
        ImagePointerDown?.Invoke(ToImageX(point.Position.X), ToImageY(point.Position.Y));
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetCurrentPoint(this);
        _hover = point.Position;
        _hoverInside = true;
        if (_panning)
        {
            _offsetX = _panOffsetX + (point.Position.X - _panStart.X);
            _offsetY = _panOffsetY + (point.Position.Y - _panStart.Y);
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        ImagePointerMove?.Invoke(ToImageX(point.Position.X), ToImageY(point.Position.Y));
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_panning)
        {
            _panning = false;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
        ImagePointerUp?.Invoke();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _panning = false;
        if (!_dragging) return;
        _dragging = false;
        ImagePointerUp?.Invoke();
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_dragging) return;
        _hoverInside = false;
        InvalidateVisual();
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _hoverInside = true;
        _hover = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_image is null) return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            ZoomAt(e.GetPosition(this), e.Delta.Y > 0 ? 1.25 : 1 / 1.25);
        }
        else
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                _offsetX += e.Delta.Y * 48;
            }
            else
            {
                _offsetY += e.Delta.Y * 48;
                _offsetX += e.Delta.X * 48;
            }
            InvalidateVisual();
        }
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(BackdropBrush, new Rect(Bounds.Size));
        if (_image is null || _imageWidth <= 0 || _imageHeight <= 0) return;

        var destination = new Rect(_offsetX, _offsetY, _imageWidth * _zoom, _imageHeight * _zoom);
        if (destination.Width <= 0 || destination.Height <= 0) return;

        // Checkerboard behind transparent pixels, exactly like the main canvas.
        var visible = destination.Intersect(new Rect(Bounds.Size));
        if (visible.Width > 0 && visible.Height > 0)
        {
            _checker ??= CreateChecker();
            context.FillRectangle(_checker, visible);
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = _zoom >= 1 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality }))
            {
                context.DrawImage(_image, new Rect(0, 0, _imageWidth, _imageHeight), destination);
            }
        }

        if (_selection is { IsEmpty: false } selection)
        {
            var bounds = selection.GetBounds();
            var r = new Rect(_offsetX + bounds.X * _zoom, _offsetY + bounds.Y * _zoom, bounds.Width * _zoom, bounds.Height * _zoom);
            context.DrawRectangle(null, SelectionPen, r);
        }

        if ((_dragging || _hoverInside) && BrushSize > 0)
        {
            double radius = Math.Max(0.5, BrushSize * 0.5 * _zoom);
            context.DrawEllipse(null, RingPen, _hover, radius, radius);
            context.DrawEllipse(null, RingInnerPen, _hover, radius - 1.5, radius - 1.5);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _checker = null;
        _checkerBitmap?.Dispose();
        _checkerBitmap = null;
    }

    private ImageBrush CreateChecker()
    {
        const int cell = 8;
        var bitmap = new WriteableBitmap(new PixelSize(cell * 2, cell * 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        var bytes = new byte[cell * 2 * cell * 2 * 4];
        for (int y = 0; y < cell * 2; y++)
        {
            for (int x = 0; x < cell * 2; x++)
            {
                bool dark = (x / cell) != (y / cell);
                byte v = dark ? (byte)178 : (byte)222;
                int i = (y * cell * 2 + x) * 4;
                bytes[i] = v;
                bytes[i + 1] = v;
                bytes[i + 2] = v;
                bytes[i + 3] = 255;
            }
        }
        using (var fb = bitmap.Lock())
        {
            for (int y = 0; y < cell * 2; y++)
            {
                Marshal.Copy(bytes, y * cell * 2 * 4, fb.Address + y * fb.RowBytes, cell * 2 * 4);
            }
        }
        _checkerBitmap?.Dispose();
        _checkerBitmap = bitmap;
        return new ImageBrush(bitmap)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.None,
            SourceRect = new RelativeRect(0, 0, cell * 2, cell * 2, RelativeUnit.Absolute),
            DestinationRect = new RelativeRect(0, 0, cell * 2, cell * 2, RelativeUnit.Absolute),
        };
    }
}
