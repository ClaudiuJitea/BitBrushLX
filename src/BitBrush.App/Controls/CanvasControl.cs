using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Threading;
using BitBrush.Core;
using BitBrush.Tools;

namespace BitBrush.App.Controls;

/// <summary>
/// Image canvas: checkerboard + composited document bitmap, zoom 1%..3200%, pan, pixel grid, marching-ants
/// selection and tool overlays. Rendering is bitmap-based so pan/zoom stay at display refresh rate.
/// </summary>
public sealed class CanvasControl : Control
{
    private WriteableBitmap? _bitmap;
    private Surface? _view;
    private Point _panStart;
    private bool _panning;
    private bool _zoomDragging;
    private Point _zoomStart;
    private Rect _zoomRect;
    private SelectionMask? _cachedSelection;
    private StreamGeometry? _cachedOutline;
    private RectI _pendingDirty = RectI.Empty;
    private double _panOffsetX;
    private double _panOffsetY;
    private readonly DispatcherTimer _antsTimer;
    private double _antsOffset;
    private bool _needsInitialZoom;
    private int _caretTick;
    private bool _caretVisible = true;
    private CanvasResizeHandle _hoveredHandle;
    private CanvasResizeHandle _activeHandle;
    private bool _resizingCanvas;
    private int _resizeWidth;
    private int _resizeHeight;

    private enum CanvasResizeHandle
    {
        None,
        Right,
        Bottom,
        BottomRight,
    }

    // Cursors are native resources: create each once, not on every pointer move.
    private static readonly Dictionary<StandardCursorType, Cursor> CursorCache = new();

    private static Cursor Shared(StandardCursorType type)
        => CursorCache.TryGetValue(type, out var cursor) ? cursor : CursorCache[type] = new Cursor(type);

    /// <summary>The cursor that tells what a press on the image would do with the current tool.</summary>
    private Cursor ToolCursor() => _panning ? Shared(StandardCursorType.SizeAll)
        : SpacePan ? Shared(StandardCursorType.Hand)
        : CannotPaint?.Invoke() == true ? Shared(StandardCursorType.No)
        : Tool?.Id switch
        {
            null => Cursor.Default,
            "pan" => Shared(StandardCursorType.Hand),
            "text" => Shared(StandardCursorType.Ibeam),
            "move-pixels" or "move-selection" => Shared(StandardCursorType.SizeAll),
            _ => Shared(StandardCursorType.Cross),
        };

    /// <summary>The tool needs a layer, but a folder is selected.</summary>
    public Func<bool>? CannotPaint { get; set; }

    /// <summary>Re-evaluate the cursor after the tool or a modifier key changed.</summary>
    public void UpdateCursor()
    {
        _hoveredHandle = CanvasResizeHandle.None;
        _moverCursorKind = MoveHandleKind.None;
        Cursor = ToolCursor();
    }

    private static readonly IPen GridLight = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1);
    private static readonly IPen GridDark = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 1, new ImmutableDashStyle(new double[] { 2, 2 }, 0));

    private static readonly IPen GuidePen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(6, 182, 212)), 1);
    private static readonly IPen SnapPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(236, 72, 153)), 1.5);
    private static readonly IPen AxisBack = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(120, 0, 0, 0)), 1);
    private static readonly IPen AxisPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(192, 132, 252)), 1, new ImmutableDashStyle(new double[] { 6, 5 }, 0));

    private static readonly IBrush DarkBackdrop = new ImmutableSolidColorBrush(Color.FromRgb(11, 12, 16));
    private static readonly IBrush LightBackdrop = new ImmutableSolidColorBrush(Color.FromRgb(217, 221, 229));
    private static readonly IPen DarkFrame = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 1);
    private static readonly IPen LightFrame = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(60, 0, 0, 0)), 1);
    private static readonly (IBrush, double, double)[] DarkShadows =
    {
        (new ImmutableSolidColorBrush(Color.FromArgb(22, 0, 0, 0)), 12, 16),
        (new ImmutableSolidColorBrush(Color.FromArgb(34, 0, 0, 0)), 6, 8),
        (new ImmutableSolidColorBrush(Color.FromArgb(70, 0, 0, 0)), 2, 2),
    };
    private static readonly (IBrush, double, double)[] LightShadows =
    {
        (new ImmutableSolidColorBrush(Color.FromArgb(14, 20, 30, 60)), 10, 14),
        (new ImmutableSolidColorBrush(Color.FromArgb(22, 20, 30, 60)), 4, 6),
        (new ImmutableSolidColorBrush(Color.FromArgb(34, 20, 30, 60)), 1, 1),
    };

    public CanvasControl()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
        Focusable = true;
        _antsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _antsTimer.Tick += (_, _) =>
        {
            bool redraw = false;
            if (Document?.Selection.IsEmpty == false && !Document.Selection.IsEmpty)
            {
                _antsOffset = (_antsOffset + 1) % 8;
                redraw = true;
            }
            if (Tool is TextTool { IsActive: true })
            {
                _caretTick++;
                if (_caretTick >= 6)
                {
                    _caretTick = 0;
                    _caretVisible = !_caretVisible;
                    redraw = true;
                }
            }
            if (redraw) InvalidateVisual();
        };
        _antsTimer.Start();
    }

    public void StopTimers() => _antsTimer.Stop();

    public void ResetCaretBlink()
    {
        _caretTick = 0;
        _caretVisible = true;
    }

    public Document? Document { get; private set; }
    public ITool? Tool { get; set; }
    public ToolContext? Context { get; set; }
    public ToolOverlay Overlay { get; } = new();
    public double Zoom { get; private set; } = 1.0;
    public double OffsetX { get; private set; }
    public double OffsetY { get; private set; }
    public bool ShowPixelGrid { get; set; }
    public bool SpacePan { get; set; }
    public bool ShowSelection { get; set; } = true;
    public bool ShowGuides { get; set; } = true;
    /// <summary>The lines a drag is aligned to at the moment; those it lies on are drawn.</summary>
    public SnapLines? Snap { get; set; }
    /// <summary>Where the active tool mirrors what it paints, as line segments on the image.</summary>
    public Func<IReadOnlyList<(double X1, double Y1, double X2, double Y2)>>? SymmetryAxes { get; set; }
    public ColorBgra CheckerLight { get; set; } = new(255, 255, 255, 255);
    public ColorBgra CheckerDark { get; set; } = new(204, 204, 204, 255);
    public int CheckerSize { get; set; } = 8;

    public event Action<double, double>? ImagePointerMoved;
    public event Action? ViewChanged;
    public event Action<PointerInput>? ToolPointerDown;
    public event Action<PointerInput>? ToolPointerMove;
    public event Action<PointerInput>? ToolPointerUp;
    public event Action<int, int>? CanvasResizePreview;
    public event Action<int, int>? CanvasResizeRequested;

    public void SetDocument(Document? document)
    {
        if (Document is not null) Document.Changed -= OnDocumentChanged;
        Document = document;
        _bitmap = null;
        _cachedSelection = null;
        _cachedOutline = null;
        _pendingDirty = RectI.Empty;
        _view?.Dispose();
        _view = null;
        if (Document is not null) Document.Changed += OnDocumentChanged;
        Overlay.Clear();
        if (Document is not null)
        {
            EnsureSurfaces();
            if (Bounds.Width > 0 && Bounds.Height > 0)
            {
                _needsInitialZoom = false;
                ZoomToWindow();
            }
            else
            {
                _needsInitialZoom = true;
            }
        }
        else
        {
            _needsInitialZoom = false;
            InvalidateVisual();
        }
    }

    private void OnDocumentChanged(RectI rect)
    {
        if (rect.IsEmpty) InvalidateVisual();
        else Recompose(rect);
    }

    private void EnsureSurfaces(bool invalidate = true)
    {
        if (Document is null) return;
        if (_view is null || _view.Width != Document.Width || _view.Height != Document.Height)
        {
            _view?.Dispose();
            _view = new Surface(Document.Width, Document.Height);
            // The view is composited over an opaque checkerboard, so every pixel has A=255 and premultiplied
            // equals straight. Declaring it premultiplied spares Skia an unpremultiply pass on every upload.
            _bitmap = new WriteableBitmap(new PixelSize(Document.Width, Document.Height), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Premul);
            _pendingDirty = RectI.Empty;
            ComposeNow(_view.Bounds, invalidate);
        }
    }

    public void RecomposeAll()
    {
        if (Document is null) return;
        Recompose(RectI.Bounds(Document.Width, Document.Height));
    }

    /// <summary>
    /// Queue <paramref name="rect"/> for recompositing. Requests are unioned and composited once, just before the
    /// next frame is drawn, so a tool that reports damage on every pointer event (dozens per frame on a
    /// high-rate mouse or tablet) costs one composite per displayed frame instead of one per event.
    /// </summary>
    public void Recompose(RectI rect)
    {
        if (Document is null) return;
        rect = rect.Intersect(RectI.Bounds(Document.Width, Document.Height));
        if (rect.IsEmpty) return;
        _pendingDirty = _pendingDirty.IsEmpty ? rect : _pendingDirty.Union(rect);
        InvalidateVisual();
    }

    /// <summary>Composite any queued damage immediately (tests and thumbnail capture).</summary>
    public void FlushComposite() => FlushComposite(invalidate: true);

    private void FlushComposite(bool invalidate)
    {
        EnsureSurfaces(invalidate);
        if (_pendingDirty.IsEmpty || _view is null) return;
        var rect = _pendingDirty;
        _pendingDirty = RectI.Empty;
        ComposeNow(rect, invalidate);
    }

    private void ComposeNow(RectI rect, bool invalidate = true)
    {
        if (Document is null || _view is null || _bitmap is null) return;
        rect = rect.Intersect(_view.Bounds);
        if (rect.IsEmpty) return;
        var view = _view;
        var plan = LayerPlan.Of(Document);
        var light = CheckerLight;
        var dark = CheckerDark;
        int cell = Math.Max(1, CheckerSize);
        using var fb = _bitmap.Lock();
        nint address = fb.Address;
        int rowBytes = fb.RowBytes;

        void ComposeBand(RectI band)
        {
            var viewPixels = view.Pixels;
            int viewWidth = view.Width;
            for (int y = band.Y; y < band.Bottom; y++)
            {
                int row = y * viewWidth;
                int checkerY = y / cell;
                for (int x = band.X; x < band.Right; x++)
                {
                    viewPixels[row + x] = ((x / cell + checkerY) & 1) == 0 ? light : dark;
                }
            }
            Compositor.Draw(plan, view, band);
            var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(band.Width * 4);
            try
            {
                for (int y = band.Y; y < band.Bottom; y++)
                {
                    var source = System.Runtime.InteropServices.MemoryMarshal.AsBytes(viewPixels.AsSpan(y * viewWidth + band.X, band.Width));
                    source.CopyTo(buffer);
                    System.Runtime.InteropServices.Marshal.Copy(buffer, 0, address + y * rowBytes + band.X * 4, band.Width * 4);
                }
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        if (rect.Area < 128 * 128)
        {
            // Brush dabs and other small damage: threading overhead would exceed the work.
            ComposeBand(rect);
        }
        else
        {
            // Bands touch disjoint rows of the view and the framebuffer, so they composite independently.
            const int bandHeight = 32;
            int bands = (rect.Height + bandHeight - 1) / bandHeight;
            Parallel.For(0, bands, i =>
            {
                int y0 = rect.Y + i * bandHeight;
                ComposeBand(RectI.FromLtrb(rect.X, y0, rect.Right, Math.Min(rect.Bottom, y0 + bandHeight)));
            });
        }
        // From inside Render the frame being drawn already includes this; Avalonia forbids invalidating there.
        if (invalidate) InvalidateVisual();
    }

    public void SetCheckerboard(double brightness)
    {
        brightness = Math.Clamp(brightness, 0.1, 0.95);
        byte v = (byte)(brightness * 255);
        byte v2 = (byte)(Math.Min(255, brightness * 255 + 28));
        CheckerLight = new ColorBgra((byte)Math.Min(255, v2 + 20), (byte)Math.Min(255, v2 + 20), (byte)Math.Min(255, v2 + 20), 255);
        CheckerDark = new ColorBgra(v, v, v, 255);
    }

    /// <summary>
    /// Fit the document in the window. A small one keeps its real size, unless <paramref name="enlarge"/> asks for it to
    /// fill the window: then by a whole factor, so that all its pixels stay equally large.
    /// </summary>
    public void ZoomToWindow(bool enlarge = false)
    {
        if (Document is null || Bounds.Width <= 0 || Bounds.Height <= 0) { Zoom = 1; OffsetX = OffsetY = ViewMargin; return; }
        double margin = 32;
        double z = Math.Min((Bounds.Width - margin) / Document.Width, (Bounds.Height - margin) / Document.Height);
        Zoom = Math.Clamp(z <= 1 ? z : enlarge ? Math.Floor(z) : 1, 0.01, 32);
        Center();
    }

    /// <summary>Gap between the viewport edge and a document that fits inside it.</summary>
    public const double ViewMargin = 16;

    /// <summary>
    /// Pin a document that fits in the viewport to the top-left corner (like MS Paint, and so the right and bottom
    /// resize handles don't drag the canvas around) instead of centring it (like Photoshop or GIMP).
    /// </summary>
    public bool AnchorTopLeft { get; set; } = true;

    /// <summary>
    /// On any axis where the image fits inside the viewport, keep it at its resting place (top-left margin or
    /// centred); on axes where it is larger, leave the user's pan alone.
    /// </summary>
    private void NormalizeView()
    {
        if (Document is null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        double w = Document.Width * Zoom, h = Document.Height * Zoom;
        if (w + 2 * ViewMargin <= Bounds.Width) OffsetX = AnchorTopLeft ? ViewMargin : Math.Round((Bounds.Width - w) / 2);
        if (h + 2 * ViewMargin <= Bounds.Height) OffsetY = AnchorTopLeft ? ViewMargin : Math.Round((Bounds.Height - h) / 2);
    }

    /// <summary>Move the image to its resting place: the top-left margin, or centred (never closer than the margin).</summary>
    public void Center()
    {
        if (Document is null) return;
        if (AnchorTopLeft)
        {
            OffsetX = OffsetY = ViewMargin;
        }
        else
        {
            OffsetX = Math.Max(ViewMargin, Math.Round((Bounds.Width - Document.Width * Zoom) / 2));
            OffsetY = Math.Max(ViewMargin, Math.Round((Bounds.Height - Document.Height * Zoom) / 2));
        }
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Re-place the image after <see cref="AnchorTopLeft"/> or the document size changed.</summary>
    public void ApplyPlacement()
    {
        if (Document is null) return;
        NormalizeView();
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    public void RestoreView(double zoom, double offsetX, double offsetY)
    {
        Zoom = Math.Clamp(zoom, 0.01, 32);
        OffsetX = offsetX;
        OffsetY = offsetY;
        NormalizeView();
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    public void SetZoom(double zoom, double? anchorX = null, double? anchorY = null)
    {
        zoom = Math.Clamp(zoom, 0.01, 32);
        double ax = anchorX ?? Bounds.Width / 2;
        double ay = anchorY ?? Bounds.Height / 2;
        var image = ScreenToImage(ax, ay);
        Zoom = zoom;
        OffsetX = ax - image.X * Zoom;
        OffsetY = ay - image.Y * Zoom;
        NormalizeView();
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    public void ZoomAt(double sx, double sy, double factor)
    {
        var image = ScreenToImage(sx, sy);
        Zoom = Math.Clamp(Zoom * factor, 0.01, 32);
        OffsetX = sx - image.X * Zoom;
        OffsetY = sy - image.Y * Zoom;
        NormalizeView();
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    public void ZoomToSelection()
    {
        if (Document is null) return;
        var b = Document.Selection.GetBounds();
        if (b.IsEmpty) { ZoomToWindow(); return; }
        double z = Math.Min(Bounds.Width / b.Width, Bounds.Height / b.Height) * 0.9;
        Zoom = Math.Clamp(z, 0.01, 32);
        OffsetX = Bounds.Width / 2 - (b.X + b.Width / 2.0) * Zoom;
        OffsetY = Bounds.Height / 2 - (b.Y + b.Height / 2.0) * Zoom;
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    public (double X, double Y) ScreenToImage(double sx, double sy) => ((sx - OffsetX) / Zoom, (sy - OffsetY) / Zoom);
    public (double X, double Y) ImageToScreen(double ix, double iy) => (OffsetX + ix * Zoom, OffsetY + iy * Zoom);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        bool light = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light;
        context.FillRectangle(this.TryFindResource("StudioCanvasBg", ActualThemeVariant, out var bgRes) && bgRes is IBrush bgBrush
            ? bgBrush : (light ? LightBackdrop : DarkBackdrop), new Rect(Bounds.Size));
        if (Document is null) return;
        FlushComposite(invalidate: false);
        if (_bitmap is null) return;
        var dest = new Rect(OffsetX, OffsetY, Document.Width * Zoom, Document.Height * Zoom);
        // Soft layered drop shadow so the image floats above the workspace.
        var shadows = light ? LightShadows : DarkShadows;
        for (int i = 0; i < shadows.Length; i++)
        {
            var (brush, dy, grow) = shadows[i];
            context.DrawRectangle(brush, null, dest.Translate(new Vector(0, dy)).Inflate(grow), grow + 2, grow + 2);
        }
        // HighQuality rebuilds mipmaps for every new upload of the bitmap, which is every frame while painting;
        // Medium (bilinear) is visually equivalent at the zoom levels where it applies and far cheaper.
        // Pushed with the drawing: set as a property of the control it would only count from the next repaint on, and a
        // jump to a high zoom would stay blurred until then.
        var filter = Zoom >= 2 ? BitmapInterpolationMode.None : Zoom >= 0.5 ? BitmapInterpolationMode.MediumQuality : BitmapInterpolationMode.HighQuality;
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = filter }))
            context.DrawImage(_bitmap, new Rect(0, 0, Document.Width, Document.Height), dest);
        context.DrawRectangle(null, light ? LightFrame : DarkFrame, dest);

        if (ShowPixelGrid && Zoom >= 8)
        {
            int startX = Math.Max(0, (int)Math.Floor((0 - OffsetX) / Zoom));
            int endX = Math.Min(Document.Width, (int)Math.Ceiling((Bounds.Width - OffsetX) / Zoom));
            int startY = Math.Max(0, (int)Math.Floor((0 - OffsetY) / Zoom));
            int endY = Math.Min(Document.Height, (int)Math.Ceiling((Bounds.Height - OffsetY) / Zoom));
            for (int x = startX; x <= endX; x++)
            {
                double sx = OffsetX + x * Zoom;
                DrawGridLine(new Point(sx, Math.Max(0, OffsetY)), new Point(sx, Math.Min(Bounds.Height, OffsetY + Document.Height * Zoom)));
            }
            for (int y = startY; y <= endY; y++)
            {
                double sy = OffsetY + y * Zoom;
                DrawGridLine(new Point(Math.Max(0, OffsetX), sy), new Point(Math.Min(Bounds.Width, OffsetX + Document.Width * Zoom), sy));
            }

            // Light line, dark dashes: visible on any image color.
            void DrawGridLine(Point a, Point b)
            {
                context.DrawLine(GridLight, a, b);
                context.DrawLine(GridDark, a, b);
            }
        }

        if (ShowGuides)
        {
            foreach (var guide in Document.Guides) DrawAcross(GuidePen, guide.Vertical, guide.Position);
        }
        if (SymmetryAxes?.Invoke() is { Count: > 0 } axes)
        {
            foreach (var (x1, y1, x2, y2) in axes)
            {
                var (a, b) = (ImageToScreen(x1, y1), ImageToScreen(x2, y2));
                context.DrawLine(AxisBack, new Point(a.X, a.Y), new Point(b.X, b.Y));
                context.DrawLine(AxisPen, new Point(a.X, a.Y), new Point(b.X, b.Y));
            }
        }
        if (Snap is { } snap && _toolPressed)
        {
            if (snap.HitX is { } hx) DrawAcross(SnapPen, true, hx);
            if (snap.HitY is { } hy) DrawAcross(SnapPen, false, hy);
        }

        // On whole screen pixels, so that the line stays one pixel thin.
        void DrawAcross(IPen linePen, bool vertical, double position)
        {
            double at = Math.Round(vertical ? OffsetX + position * Zoom : OffsetY + position * Zoom) + 0.5;
            if (vertical) context.DrawLine(linePen, new Point(at, 0), new Point(at, Bounds.Height));
            else context.DrawLine(linePen, new Point(0, at), new Point(Bounds.Width, at));
        }

        if (_zoomDragging && _zoomRect.Width > 1 && _zoomRect.Height > 1)
        {
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(44, 59, 130, 246)), _zoomRect.Normalize());
            context.DrawRectangle(new Pen(new SolidColorBrush(Color.FromRgb(96, 165, 250)), 1.2), _zoomRect.Normalize());
        }
        if (ShowSelection && Document.Selection is { } selection && !selection.IsEmpty)
        {
            DrawSelection(context, selection);
        }

        if (Overlay.Lines.Count > 0 || Overlay.Circles.Count > 0 || Overlay.Ellipses.Count > 0 || Overlay.Rectangles.Count > 0 || Overlay.Points.Count > 0 || Overlay.BoxLines.Count > 0)
        {
            bool isText = Tool is TextTool { IsActive: true };
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(96, 165, 250)), isText ? 1.8 : 1.5);
            var boxPen = isText
                ? new Pen(new SolidColorBrush(Color.FromArgb(180, 96, 165, 250)), 1.2, new DashStyle(new double[] { 4, 3 }, 0))
                : pen;
            if (!isText || _caretVisible)
            {
                foreach (var (x1, y1, x2, y2) in Overlay.Lines)
                {
                    var (sx1, sy1) = ImageToScreen(x1, y1);
                    var (sx2, sy2) = ImageToScreen(x2, y2);
                    context.DrawLine(pen, new Point(sx1, sy1), new Point(sx2, sy2));
                }
            }
            foreach (var (x, y, r) in Overlay.Circles)
            {
                var (sx, sy) = ImageToScreen(x, y);
                context.DrawEllipse(null, pen, new Point(sx, sy), r * Zoom, r * Zoom);
            }
            foreach (var (cx, cy, rx, ry) in Overlay.Ellipses)
            {
                var (sx, sy) = ImageToScreen(cx, cy);
                context.DrawEllipse(null, boxPen, new Point(sx, sy), rx * Zoom, ry * Zoom);
            }
            foreach (var (x1, y1, x2, y2) in Overlay.BoxLines)
            {
                var (sx1, sy1) = ImageToScreen(x1, y1);
                var (sx2, sy2) = ImageToScreen(x2, y2);
                context.DrawLine(boxPen, new Point(sx1, sy1), new Point(sx2, sy2));
            }
            foreach (var (x1, y1, x2, y2) in Overlay.Rectangles)
            {
                var (sx1, sy1) = ImageToScreen(x1, y1);
                var (sx2, sy2) = ImageToScreen(x2, y2);
                context.DrawRectangle(null, boxPen, new Rect(new Point(Math.Min(sx1, sx2), Math.Min(sy1, sy2)), new Size(Math.Abs(sx2 - sx1), Math.Abs(sy2 - sy1))));
            }
            bool isCurveNubs = Tool is LineCurveTool { IsActive: true } or ShapesTool { IsActive: true } or TextTool { IsActive: true } or MovePixelsTool { IsFloating: true } or GradientTool { IsActive: true };
            IBrush nubFill = isCurveNubs ? Brushes.White : new SolidColorBrush(Color.FromRgb(96, 165, 250));
            var nubBorder = isCurveNubs ? new Pen(new SolidColorBrush(Color.FromRgb(59, 130, 246)), 1.8) : null;
            double nubRadius = isCurveNubs ? 5.0 : 3.0;
            foreach (var (x, y) in Overlay.Points)
            {
                var (sx, sy) = ImageToScreen(x, y);
                context.DrawEllipse(nubFill, nubBorder, new Point(sx, sy), nubRadius, nubRadius);
            }
        }

        DrawResizeHandles(context, dest);
    }

    private (Point Right, Point Bottom, Point Corner) GetResizeHandleCenters(Rect dest) =>
        (new Point(dest.Right, dest.Y + dest.Height / 2),
         new Point(dest.X + dest.Width / 2, dest.Bottom),
         new Point(dest.Right, dest.Bottom));

    private CanvasResizeHandle HitTestResizeHandle(Point screen)
    {
        if (Document is null) return CanvasResizeHandle.None;
        var dest = new Rect(OffsetX, OffsetY, Document.Width * Zoom, Document.Height * Zoom);
        var (right, bottom, corner) = GetResizeHandleCenters(dest);
        const double hit = 8;
        if (Math.Abs(screen.X - corner.X) <= hit && Math.Abs(screen.Y - corner.Y) <= hit) return CanvasResizeHandle.BottomRight;
        if (Math.Abs(screen.X - right.X) <= hit && Math.Abs(screen.Y - right.Y) <= hit) return CanvasResizeHandle.Right;
        if (Math.Abs(screen.X - bottom.X) <= hit && Math.Abs(screen.Y - bottom.Y) <= hit) return CanvasResizeHandle.Bottom;
        return CanvasResizeHandle.None;
    }

    private void DrawResizeHandles(DrawingContext context, Rect dest)
    {
        var (right, bottom, corner) = GetResizeHandleCenters(dest);
        DrawHandle(context, right, _activeHandle == CanvasResizeHandle.Right || _hoveredHandle == CanvasResizeHandle.Right);
        DrawHandle(context, bottom, _activeHandle == CanvasResizeHandle.Bottom || _hoveredHandle == CanvasResizeHandle.Bottom);
        DrawHandle(context, corner, _activeHandle == CanvasResizeHandle.BottomRight || _hoveredHandle == CanvasResizeHandle.BottomRight);

        if (_resizingCanvas && Document is not null)
        {
            var previewRect = new Rect(OffsetX, OffsetY, _resizeWidth * Zoom, _resizeHeight * Zoom);
            var previewPen = new Pen(new SolidColorBrush(Color.FromRgb(59, 130, 246)), 1.5, new DashStyle(new double[] { 5, 4 }, 0));
            context.DrawRectangle(null, previewPen, previewRect);

            var label = $"{_resizeWidth} × {_resizeHeight} px";
            var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Inter", FontStyle.Normal, FontWeight.SemiBold), 11, Brushes.White);
            double bx = Math.Clamp(previewRect.Right + 10, 8, Math.Max(8, Bounds.Width - ft.Width - 20));
            double by = Math.Clamp(previewRect.Bottom + 10, 8, Math.Max(8, Bounds.Height - ft.Height - 16));
            var badgeRect = new Rect(bx, by, ft.Width + 14, ft.Height + 8);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(225, 26, 28, 36)),
                new Pen(new SolidColorBrush(Color.FromRgb(59, 130, 246)), 1), badgeRect, 5, 5);
            context.DrawText(ft, new Point(bx + 7, by + 4));
        }
    }

    private static void DrawHandle(DrawingContext context, Point center, bool highlighted)
    {
        double size = highlighted ? 9 : 7;
        var rect = new Rect(center.X - size / 2, center.Y - size / 2, size, size);
        IBrush fill = highlighted ? new SolidColorBrush(Color.FromRgb(59, 130, 246)) : Brushes.White;
        var border = new Pen(new SolidColorBrush(highlighted ? Colors.White : Color.FromRgb(59, 130, 246)), 1.5);
        context.DrawRectangle(fill, border, rect, 2, 2);
    }

    private void DrawSelection(DrawingContext context, SelectionMask selection)
    {
        if (!ReferenceEquals(_cachedSelection, selection) || _cachedOutline is null)
        {
            // Built once per selection in image coordinates; pan/zoom/ants only change the transform and pen.
            _cachedSelection = selection;
            var geometry = new StreamGeometry();
            using (var gc = geometry.Open())
            {
                // Chain the runs into continuous contours. Drawn as separate one-pixel figures, every staircase
                // step on a curved edge restarted the dash pattern and often fell entirely into a gap, so the
                // ants vanished along diagonals.
                foreach (var contour in ChainRuns(selection.OutlineRuns()))
                {
                    gc.BeginFigure(new Point(contour[0].X, contour[0].Y), false);
                    for (int i = 1; i < contour.Count; i++) gc.LineTo(new Point(contour[i].X, contour[i].Y));
                    gc.EndFigure(contour.Count > 2 && contour[0] == contour[^1]);
                }
            }
            _cachedOutline = geometry;
        }
        double inv = 1.0 / Zoom;
        using (context.PushTransform(Matrix.CreateScale(Zoom, Zoom) * Matrix.CreateTranslation(OffsetX, OffsetY)))
        {
            context.DrawGeometry(null, new Pen(Brushes.White, 1.2 * inv), _cachedOutline);
            var ants = new Pen(Brushes.Black, 1.2 * inv, new DashStyle(new double[] { 4, 4 }, _antsOffset));
            context.DrawGeometry(null, ants, _cachedOutline);
        }
    }

    private static List<List<(int X, int Y)>> ChainRuns(IReadOnlyList<(int X1, int Y1, int X2, int Y2)> runs)
    {
        var byPoint = new Dictionary<(int, int), List<int>>();
        void Link((int, int) p, int i)
        {
            if (!byPoint.TryGetValue(p, out var list)) byPoint[p] = list = new List<int>(2);
            list.Add(i);
        }
        for (int i = 0; i < runs.Count; i++)
        {
            Link((runs[i].X1, runs[i].Y1), i);
            Link((runs[i].X2, runs[i].Y2), i);
        }
        var used = new bool[runs.Count];
        var contours = new List<List<(int X, int Y)>>();
        for (int start = 0; start < runs.Count; start++)
        {
            if (used[start]) continue;
            used[start] = true;
            var contour = new List<(int X, int Y)> { (runs[start].X1, runs[start].Y1), (runs[start].X2, runs[start].Y2) };
            while (true)
            {
                var tip = contour[^1];
                int next = -1;
                foreach (int candidate in byPoint[tip])
                {
                    if (!used[candidate]) { next = candidate; break; }
                }
                if (next < 0) break;
                used[next] = true;
                var r = runs[next];
                contour.Add((r.X1, r.Y1) == tip ? (r.X2, r.Y2) : (r.X1, r.Y1));
            }
            contours.Add(contour);
        }
        return contours;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (Document is null) return;
        var point = e.GetCurrentPoint(this);
        // A second button pressed during a drag belongs to that drag; starting another action would leave it half done.
        if (_panning || _zoomDragging || _resizingCanvas || _toolPressed) { e.Handled = true; return; }
        bool pan = point.Properties.IsMiddleButtonPressed || ((SpacePan || Tool?.Id == "pan") && point.Properties.IsLeftButtonPressed);
        if (Tool?.Id == "zoom" && point.Properties.IsLeftButtonPressed)
        {
            _zoomDragging = true;
            _zoomStart = point.Position;
            _zoomRect = new Rect(point.Position, point.Position);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (pan)
        {
            _panning = true;
            _panStart = point.Position;
            _panOffsetX = OffsetX;
            _panOffsetY = OffsetY;
            Cursor = ToolCursor();
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (point.Properties.IsLeftButtonPressed)
        {
            var handle = HitTestResizeHandle(point.Position);
            if (handle != CanvasResizeHandle.None)
            {
                _resizingCanvas = true;
                _activeHandle = handle;
                _resizeWidth = Document.Width;
                _resizeHeight = Document.Height;
                e.Pointer.Capture(this);
                e.Handled = true;
                InvalidateVisual();
                return;
            }
        }
        if (Tool?.Id == "pan") return;
        // On release the button is no longer reported as pressed, so remember which one started the drag.
        _toolButton = point.Properties.IsRightButtonPressed ? PointerButton.Right : PointerButton.Left;
        _toolPressed = true;
        ToolPointerDown?.Invoke(MakeInput(e, point));
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private MoveHandleKind _moverCursorKind;
    private PointerButton _toolButton = PointerButton.Left;
    private bool _toolPressed;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Document is null) return;
        var point = e.GetCurrentPoint(this);
        if (_resizingCanvas)
        {
            var (rix, riy) = ScreenToImage(point.Position.X, point.Position.Y);
            int w = _activeHandle is CanvasResizeHandle.Right or CanvasResizeHandle.BottomRight
                ? Math.Clamp((int)Math.Round(rix), 1, 32768)
                : Document.Width;
            int h = _activeHandle is CanvasResizeHandle.Bottom or CanvasResizeHandle.BottomRight
                ? Math.Clamp((int)Math.Round(riy), 1, 32768)
                : Document.Height;
            if (_activeHandle == CanvasResizeHandle.BottomRight && e.KeyModifiers.HasFlag(KeyModifiers.Shift) && Document.Width > 0)
            {
                h = Math.Clamp((int)Math.Round(w * (double)Document.Height / Document.Width), 1, 32768);
            }
            _resizeWidth = w;
            _resizeHeight = h;
            CanvasResizePreview?.Invoke(_resizeWidth, _resizeHeight);
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (_zoomDragging)
        {
            _zoomRect = new Rect(_zoomStart, point.Position).Normalize();
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (_panning)
        {
            OffsetX = _panOffsetX + (point.Position.X - _panStart.X);
            OffsetY = _panOffsetY + (point.Position.Y - _panStart.Y);
            NormalizeView();
            ViewChanged?.Invoke();
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (Tool is not { IsActive: true })
        {
            var hit = HitTestResizeHandle(point.Position);
            if (hit != _hoveredHandle)
            {
                _hoveredHandle = hit;
                Cursor = hit switch
                {
                    CanvasResizeHandle.Right => Shared(StandardCursorType.SizeWestEast),
                    CanvasResizeHandle.Bottom => Shared(StandardCursorType.SizeNorthSouth),
                    CanvasResizeHandle.BottomRight => Shared(StandardCursorType.BottomRightCorner),
                    _ => ToolCursor(),
                };
                InvalidateVisual();
            }
        }
        var (ix, iy) = ScreenToImage(point.Position.X, point.Position.Y);
        if (Tool is MovePixelsTool { IsFloating: true } mover && !point.Properties.IsLeftButtonPressed && !point.Properties.IsRightButtonPressed)
        {
            var kind = mover.HitTest(ix, iy, Zoom);
            if (kind != _moverCursorKind)
            {
                _moverCursorKind = kind;
                Cursor = kind switch
                {
                    MoveHandleKind.Move => Shared(StandardCursorType.SizeAll),
                    MoveHandleKind.ScaleWE => Shared(StandardCursorType.SizeWestEast),
                    MoveHandleKind.ScaleNS => Shared(StandardCursorType.SizeNorthSouth),
                    MoveHandleKind.ScaleNWSE => Shared(StandardCursorType.TopLeftCorner),
                    MoveHandleKind.ScaleNESW => Shared(StandardCursorType.TopRightCorner),
                    MoveHandleKind.Rotate => Shared(StandardCursorType.Hand),
                    _ => ToolCursor(),
                };
            }
        }
        else if (Tool is LineCurveTool { CanRotate: true } or TextTool { CanRotate: true } or GradientTool { IsActive: true } && !point.Properties.IsLeftButtonPressed && !point.Properties.IsRightButtonPressed)
        {
            bool overHandle = Tool switch
            {
                LineCurveTool curve => curve.IsOverRotateHandle(ix, iy, Zoom),
                TextTool text => text.IsOverRotateHandle(ix, iy, Zoom),
                GradientTool gradient => gradient.IsOverHandle(ix, iy, Zoom),
                _ => false,
            };
            var kind = overHandle ? MoveHandleKind.Rotate : MoveHandleKind.None;
            if (kind != _moverCursorKind)
            {
                _moverCursorKind = kind;
                Cursor = kind == MoveHandleKind.Rotate ? Shared(StandardCursorType.Hand) : ToolCursor();
            }
        }
        else if (_moverCursorKind != MoveHandleKind.None && Tool is not MovePixelsTool { IsFloating: true } && Tool is not LineCurveTool { CanRotate: true } && Tool is not TextTool { CanRotate: true } && Tool is not GradientTool { IsActive: true })
        {
            _moverCursorKind = MoveHandleKind.None;
            Cursor = ToolCursor();
        }
        ImagePointerMoved?.Invoke(ix, iy);
        ToolPointerMove?.Invoke(MakeInput(e, point));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (Document is null) return;
        if (_resizingCanvas)
        {
            _resizingCanvas = false;
            _activeHandle = CanvasResizeHandle.None;
            e.Pointer.Capture(null);
            if (_resizeWidth != Document.Width || _resizeHeight != Document.Height)
            {
                CanvasResizeRequested?.Invoke(_resizeWidth, _resizeHeight);
            }
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (_zoomDragging)
        {
            _zoomDragging = false;
            e.Pointer.Capture(null);
            var rect = _zoomRect.Normalize();
            if (rect.Width > 6 && rect.Height > 6 && Document is not null)
            {
                var topLeft = ScreenToImage(rect.X, rect.Y);
                var bottomRight = ScreenToImage(rect.Right, rect.Bottom);
                double imageWidth = Math.Max(1, bottomRight.X - topLeft.X);
                double imageHeight = Math.Max(1, bottomRight.Y - topLeft.Y);
                double zoom = Math.Min(Bounds.Width / imageWidth, Bounds.Height / imageHeight) * 0.95;
                Zoom = Math.Clamp(zoom, 0.01, 32);
                OffsetX = Bounds.Width / 2 - (topLeft.X + imageWidth / 2) * Zoom;
                OffsetY = Bounds.Height / 2 - (topLeft.Y + imageHeight / 2) * Zoom;
                ViewChanged?.Invoke();
            }
            else
            {
                var zoomPoint = new PointerInput((rect.X - OffsetX) / Zoom, (rect.Y - OffsetY) / Zoom, PointerButton.Left);
                ToolPointerUp?.Invoke(zoomPoint);
            }
            _zoomRect = default;
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (_panning)
        {
            _panning = false;
            Cursor = ToolCursor();
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (!_toolPressed) return;
        // Releasing some other button than the one that started the drag does not end it.
        if (e.InitialPressMouseButton is MouseButton.Left or MouseButton.Right
            && (e.InitialPressMouseButton == MouseButton.Right) != (_toolButton == PointerButton.Right)) return;
        _toolPressed = false;
        var point = e.GetCurrentPoint(this);
        ToolPointerUp?.Invoke(MakeInput(e, point));
        e.Pointer.Capture(null);
    }

    /// <summary>The system took the pointer away mid-drag (a dialog, a workspace switch): end the drag where it is.</summary>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_toolPressed)
        {
            _toolPressed = false;
            ToolPointerUp?.Invoke(_lastInput);
        }
        if (_panning || _zoomDragging || _resizingCanvas)
        {
            _panning = _zoomDragging = _resizingCanvas = false;
            _activeHandle = CanvasResizeHandle.None;
            _zoomRect = default;
            Cursor = ToolCursor();
            InvalidateVisual();
        }
    }

    private PointerInput _lastInput;

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Document is null) return;
        var p = e.GetPosition(this);
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (ctrl || Math.Abs(e.Delta.Y) > 0)
        {
            if (ctrl)
            {
                ZoomAt(p.X, p.Y, e.Delta.Y > 0 ? 1.2 : 1 / 1.2);
            }
            else
            {
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                {
                    // Shift+wheel scrolls horizontally, as in most editors.
                    OffsetX += e.Delta.Y * 48;
                }
                else
                {
                    OffsetY += e.Delta.Y * 48;
                    OffsetX += e.Delta.X * 48;
                }
                NormalizeView();
                ViewChanged?.Invoke();
                InvalidateVisual();
            }
            e.Handled = true;
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (!_resizingCanvas && _hoveredHandle != CanvasResizeHandle.None)
        {
            _hoveredHandle = CanvasResizeHandle.None;
            Cursor = ToolCursor();
            InvalidateVisual();
        }
        if (Tool is not null && Tool.IsActive) return;
        Overlay.Clear();
        InvalidateVisual();
    }

    private PointerInput MakeInput(PointerEventArgs e, PointerPoint point)
    {
        var (ix, iy) = ScreenToImage(point.Position.X, point.Position.Y);
        var props = point.Properties;
        var button = _toolPressed || e is PointerReleasedEventArgs ? _toolButton
            : props.IsRightButtonPressed ? PointerButton.Right : props.IsMiddleButtonPressed ? PointerButton.Middle : PointerButton.Left;
        double pressure = point.Pointer.Type == PointerType.Pen && props.Pressure > 0 ? props.Pressure : 1.0;
        return _lastInput = new PointerInput(ix, iy, button,
            e.KeyModifiers.HasFlag(KeyModifiers.Shift), e.KeyModifiers.HasFlag(KeyModifiers.Control),
            e.KeyModifiers.HasFlag(KeyModifiers.Alt), pressure);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_needsInitialZoom && Document is not null && e.NewSize.Width > 0 && e.NewSize.Height > 0)
        {
            _needsInitialZoom = false;
            ZoomToWindow();
        }
        else if (Document is not null)
        {
            NormalizeView();
            ViewChanged?.Invoke();
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var result = base.ArrangeOverride(finalSize);
        if (Document is not null && _bitmap is null) EnsureSurfaces();
        return result;
    }
}
