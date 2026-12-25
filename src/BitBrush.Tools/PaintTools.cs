using BitBrush.Core;
using BitBrush.History;

namespace BitBrush.Tools;

/// <summary>Common commit/undo handling for direct pixel tools.</summary>
public abstract class StrokeToolBase : ToolBase
{
    protected Surface? Before;
    protected RectI Dirty;
    protected bool AnyChange;
    protected ColorBgra PaintColor = ColorBgra.Black;

    protected void BeginStroke(ToolContext context, PointerInput pointer)
    {
        Before = context.ActiveLayer.Surface.Clone();
        Dirty = RectI.Empty;
        AnyChange = false;
        PaintColor = pointer.Button == PointerButton.Right ? context.SecondaryColor : context.PrimaryColor;
    }

    protected void MarkDirty(ToolContext context, RectI rect)
    {
        if (rect.IsEmpty) return;
        KeepTransparency(context, rect);
        Dirty = Dirty.Union(rect);
        AnyChange = true;
        context.Invalidate?.Invoke(rect);
    }

    /// <summary>On a layer with locked transparency, undo what the tool did to it: only colors may change.</summary>
    protected void KeepTransparency(ToolContext context, RectI rect)
    {
        if (context.ActiveLayer.LockTransparency && Before is not null && Before.PixelCount == context.ActiveLayer.Surface.PixelCount)
            context.ActiveLayer.Surface.RestoreAlpha(Before, rect);
    }

    /// <summary>Pixels the last live preview may have touched (conservative; restored from <see cref="Before"/>).</summary>
    protected RectI PreviewDamage;

    /// <summary>
    /// Undo the previous live preview by copying back only the rectangle it touched, instead of the whole
    /// layer. Returns that rectangle so the caller can invalidate it together with the new preview.
    /// </summary>
    protected RectI RestorePreview(ToolContext context)
    {
        var previous = PreviewDamage;
        PreviewDamage = RectI.Empty;
        if (Before is not null && !previous.IsEmpty) context.ActiveLayer.Surface.CopyPixelsFrom(Before, previous);
        Dirty = RectI.Empty;
        AnyChange = false;
        return previous;
    }

    /// <summary>Record what the new preview touched and invalidate old ∪ new.</summary>
    protected void PublishPreview(ToolContext context, RectI previous, RectI geometry)
    {
        PreviewDamage = Dirty.Union(geometry).Inflate(2).Intersect(context.ActiveLayer.Surface.Bounds);
        KeepTransparency(context, PreviewDamage);
        var damage = previous.Union(PreviewDamage);
        if (!damage.IsEmpty) context.Invalidate?.Invoke(damage);
    }

    protected void CommitStroke(ToolContext context)
    {
        if (!AnyChange || Before is null)
        {
            Before?.Dispose();
            Before = null;
            Dirty = RectI.Empty;
            AnyChange = false;
            return;
        }
        var command = new LayerSnapshotCommand(Name, context.ActiveLayer, Before);
        command.Commit();
        context.History.Push(command);
        context.Changed?.Invoke(Dirty);
        Before = null;
        AnyChange = false;
    }

    public override void Cancel(ToolContext context)
    {
        if (Before is not null)
        {
            if (AnyChange)
            {
                context.ActiveLayer.Surface.CopyPixelsFrom(Before);
                context.InvalidateAll();
            }
            Before.Dispose();
            Before = null;
        }
        Dirty = RectI.Empty;
        AnyChange = false;
        base.Cancel(context);
    }
}

/// <summary>Shared stroke-envelope lifecycle for brush tools that blend once per pixel against the pre-stroke snapshot.</summary>
public abstract class CoverageBrushToolBase : StrokeToolBase
{
    private byte[]? _strokeCoverage;
    private IReadOnlyList<SymmetryCopy> _copies = Array.Empty<SymmetryCopy>();
    private TipStroke? _tip;
    private double _cursorX;
    private double _cursorY;
    private double _cursorRadius = 5;

    // Where the last stroke ended; Shift+click draws a straight line from here.
    private (double X, double Y)? _anchor;

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        base.Begin(context, pointer);
        BeginStroke(context, pointer);
        _strokeCoverage = new byte[context.Document.Width * context.Document.Height];
        _copies = SymmetryCopy.For(context.Options, context.Document.Width, context.Document.Height);
        _tip = context.FindBrushTip?.Invoke(context.Options.BrushTip) is { } tip ? new TipStroke(tip, context.Options, _copies) : null;
        UpdateCursor(context, pointer);
        if (Before is null) return;
        var from = pointer.Shift && _anchor is { } anchor ? anchor : (pointer.X, pointer.Y);
        Paint(context, from.X, from.Y, pointer, includeStart: true);
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        UpdateCursor(context, pointer);
        // A steadied stroke trails behind the pointer, which rounds off the shaking of the hand.
        double follow = 1 - Math.Clamp(context.Options.BrushSmoothing, 0, 100) / 100.0 * 0.93;
        StrokeTo(context, pointer with { X = Last.X + (pointer.X - Last.X) * follow, Y = Last.Y + (pointer.Y - Last.Y) * follow });
    }

    private void StrokeTo(ToolContext context, PointerInput pointer)
    {
        Paint(context, Last.X, Last.Y, pointer, includeStart: false);
        Last = pointer;
    }

    /// <summary>Paint from a point to the pointer, in every copy of the symmetry.</summary>
    private void Paint(ToolContext context, double fromX, double fromY, PointerInput to, bool includeStart)
    {
        if (Before is null || _strokeCoverage is null) return;
        var clip = context.Document.Selection.IsEmpty ? null : context.Document.Selection;
        var prints = _tip?.Advance(fromX, fromY, to.X, to.Y, to.Pressure, includeStart);
        for (int i = 0; i < _copies.Count; i++)
        {
            if (prints is null)
            {
                var (x0, y0) = _copies[i].Apply(fromX, fromY);
                var (x1, y1) = _copies[i].Apply(to.X, to.Y);
                MarkDirty(context, StampSegment(context, Before, _strokeCoverage, x0, y0, x1, y1, clip, to.Pressure));
                continue;
            }
            foreach (var (x, y, turn) in prints)
            {
                var (px, py) = _copies[i].Apply(x, y);
                MarkDirty(context, StampTip(context, Before, _strokeCoverage, _tip!.Picture(to.Pressure, turn, i), px, py, clip));
            }
        }
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        // What a steadied stroke still lacks: it ends where the pointer was let go. The pressure is that of the
        // stroke, as a pen that is lifted reports none.
        if (Active && context.Options.BrushSmoothing > 0) StrokeTo(context, pointer with { Pressure = Last.Pressure });
        _anchor = (Last.X, Last.Y);
        Active = false;
        _strokeCoverage = null;
        _tip = null;
        CommitStroke(context);
    }

    public override void Cancel(ToolContext context)
    {
        _strokeCoverage = null;
        _tip = null;
        base.Cancel(context);
    }

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (Active) overlay.Circles.Add((_cursorX, _cursorY, _cursorRadius));
    }

    protected abstract RectI StampSegment(ToolContext context, Surface before, byte[] coverage,
        double x0, double y0, double x1, double y1, SelectionMask? clip, double pressure);

    /// <summary>One print of a brush tip that is a picture.</summary>
    protected abstract RectI StampTip(ToolContext context, Surface before, byte[] coverage, (float[] Values, int Side) picture, double x, double y, SelectionMask? clip);

    private void UpdateCursor(ToolContext context, PointerInput pointer)
    {
        _cursorX = pointer.X;
        _cursorY = pointer.Y;
        _cursorRadius = Math.Max(0.5, context.Options.BrushWidth * 0.5 * Math.Clamp(pointer.Pressure, 0.05, 1.0));
    }
}

public sealed class PaintBrushTool : CoverageBrushToolBase
{
    public override string Id => "paintbrush";
    public override string Name => "Paintbrush";
    public override string Shortcut => "B";
    public override string HelpText => "Left click to draw with primary color, right click to draw with secondary color. Shift+click draws a straight line from the last stroke.";

    protected override RectI StampSegment(ToolContext context, Surface before, byte[] coverage,
        double x0, double y0, double x1, double y1, SelectionMask? clip, double pressure)
        => BrushEngine.StampStroke(context.ActiveLayer.Surface, before, coverage, x0, y0, x1, y1,
            context.Options.BrushWidth, context.Options.BrushHardness, context.Options.Antialiasing,
            PaintColor, context.Options.BlendMode, context.Options.Opacity, clip, pressure);

    protected override RectI StampTip(ToolContext context, Surface before, byte[] coverage, (float[] Values, int Side) picture, double x, double y, SelectionMask? clip)
        => BrushEngine.PaintPicture(context.ActiveLayer.Surface, before, coverage, picture, x, y, PaintColor, context.Options.BlendMode, context.Options.Opacity, context.Options.Antialiasing, clip);
}

/// <summary>
/// Pixel-art pencil: hard-edged, snapped to the pixel grid. Positions are the top-left pixel of the tip, so an
/// even-sized tip straddles the nearest pixel corner and an odd-sized one is centred on the pixel under the pointer.
/// </summary>
public sealed class PencilTool : StrokeToolBase
{
    public const int MaxSize = 64;

    private byte[]? _coverage;
    private int[] _insets = { 0 };
    private IReadOnlyList<SymmetryCopy> _copies = Array.Empty<SymmetryCopy>();
    private int _size = 1;
    private (int X, int Y) _pos;

    // Pixel-perfect state: the pixel before _pos, and what the dab at _pos newly painted.
    private (int X, int Y)? _previous;
    private readonly List<int> _lastDab = new();

    // Straight-line state: while a line is live, everything it painted can be taken back.
    private (int X, int Y)? _lineStart;
    private readonly List<int> _linePixels = new();
    private bool _connecting;

    // Centre of the tip where the previous stroke ended; Shift+click draws from here.
    private (double X, double Y)? _anchor;

    public override string Id => "pencil";
    public override string Name => "Pencil";
    public override string Shortcut => "P";
    public override string HelpText => "Draw hard-edged pixels; right click uses the secondary color. Shift+click joins to the last point, Shift+drag draws a straight line.";

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        base.Begin(context, pointer);
        BeginStroke(context, pointer);
        _coverage = new byte[context.Document.Width * context.Document.Height];
        _size = ClampSize(context.Options.PencilSize);
        _insets = BuildInsets(_size, context.Options.PencilTip);
        _copies = SymmetryCopy.For(context.Options, context.Document.Width, context.Document.Height);
        _previous = null;
        _lineStart = null;
        _connecting = false;
        _lastDab.Clear();
        _linePixels.Clear();
        if (context.Options.PencilAutoErase) ApplyAutoErase(context, pointer);

        _pos = TipOrigin(pointer.X, pointer.Y, _size);
        if (pointer.Shift && _anchor is { } anchor)
        {
            _connecting = true;
            var from = TipOrigin(anchor.X, anchor.Y, _size);
            // A translucent join must not darken the pixel the previous stroke already painted.
            bool opaque = PaintColor.A == 255 && context.Options.Opacity == 255;
            MarkDirty(context, DrawLine(context, from, _pos, _linePixels, includeStart: opaque || from == _pos));
        }
        else
        {
            MarkDirty(context, Dab(context, _pos, _lastDab));
        }
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        Last = pointer;
        if (Before is null || _coverage is null) return;
        var target = TipOrigin(pointer.X, pointer.Y, _size);

        if (_connecting)
        {
            // Ignore the jitter of a click; a real drag either constrains from the press point or draws on.
            double threshold = Math.Max(1.0, 4.0 / Math.Max(0.01, context.ViewZoom));
            if (Math.Abs(pointer.X - Start.X) < threshold && Math.Abs(pointer.Y - Start.Y) < threshold) return;
            _connecting = false;
            if (pointer.Shift) _lineStart = _pos;
            else _linePixels.Clear();
        }

        if (pointer.Shift)
        {
            if (_lineStart is null)
            {
                _lineStart = _pos;
                _linePixels.Clear();
            }
            var start = _lineStart.Value;
            var damage = BrushEngine.PencilRestore(context.ActiveLayer.Surface, Before, _coverage, _linePixels);
            _pos = SnapLine(start, target);
            MarkDirty(context, damage.Union(DrawLine(context, start, _pos, _linePixels, includeStart: true)));
            _previous = null;
            _lastDab.Clear();
            return;
        }

        _lineStart = null;
        _linePixels.Clear();
        MarkDirty(context, DrawFreehand(context, target));
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        if (Active) _anchor = (_pos.X + _size / 2.0, _pos.Y + _size / 2.0);
        Active = false;
        _coverage = null;
        CommitStroke(context);
    }

    public override void Cancel(ToolContext context)
    {
        _coverage = null;
        base.Cancel(context);
    }

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (Active) AddTipOutline(overlay, _pos, _size, _insets[0] > 0);
    }

    /// <summary>Outline of the pixels a click at the given image position would paint.</summary>
    public static void AddHoverOutline(ToolOverlay overlay, double x, double y, ToolOptions options)
    {
        int size = ClampSize(options.PencilSize);
        AddTipOutline(overlay, TipOrigin(x, y, size), size, BuildInsets(size, options.PencilTip)[0] > 0);
    }

    private static void AddTipOutline(ToolOverlay overlay, (int X, int Y) origin, int size, bool round)
    {
        if (round) overlay.Circles.Add((origin.X + size / 2.0, origin.Y + size / 2.0, size / 2.0));
        else overlay.Rectangles.Add((origin.X, origin.Y, origin.X + size, origin.Y + size));
    }

    private static int ClampSize(int size) => Math.Clamp(size, 1, MaxSize);

    private static (int X, int Y) TipOrigin(double x, double y, int size)
        => ((int)Math.Floor(x - size / 2.0 + 0.5), (int)Math.Floor(y - size / 2.0 + 0.5));

    private static int[] BuildInsets(int size, PencilTip tip)
    {
        var insets = new int[size];
        if (tip == PencilTip.Square) return insets;
        // Slightly under the true radius: 3 px becomes a plus and larger tips lose their single-pixel bumps.
        double radius = size / 2.0 - 0.2;
        for (int row = 0; row < size; row++)
        {
            double dy = row + 0.5 - size / 2.0;
            int inset = 0;
            while (inset < (size - 1) / 2)
            {
                double dx = inset + 0.5 - size / 2.0;
                if (dx * dx + dy * dy <= radius * radius) break;
                inset++;
            }
            insets[row] = inset;
        }
        return insets;
    }

    /// <summary>Starting on a pixel that already has the drawing color swaps to the other color for this stroke.</summary>
    private void ApplyAutoErase(ToolContext context, PointerInput pointer)
    {
        int x = (int)Math.Floor(pointer.X), y = (int)Math.Floor(pointer.Y);
        var surface = context.ActiveLayer.Surface;
        if ((uint)x >= (uint)surface.Width || (uint)y >= (uint)surface.Height || surface[x, y] != PaintColor) return;
        PaintColor = pointer.Button == PointerButton.Right ? context.PrimaryColor : context.SecondaryColor;
    }

    private RectI Dab(ToolContext context, (int X, int Y) at, List<int> touched)
    {
        var clip = context.Document.Selection.IsEmpty ? null : context.Document.Selection;
        var dirty = RectI.Empty;
        foreach (var copy in _copies)
        {
            var (x, y) = copy.Apply(at.X + _size / 2.0, at.Y + _size / 2.0);
            var origin = TipOrigin(x, y, _size);
            dirty = dirty.Union(BrushEngine.PencilDab(context.ActiveLayer.Surface, Before!, _coverage!, origin.X, origin.Y, _insets,
                PaintColor, context.Options.BlendMode, context.Options.Opacity, clip, touched));
        }
        return dirty;
    }

    private RectI DrawLine(ToolContext context, (int X, int Y) from, (int X, int Y) to, List<int> touched, bool includeStart)
    {
        var dirty = includeStart ? Dab(context, from, touched) : RectI.Empty;
        foreach (var p in LinePixels(from, to)) dirty = dirty.Union(Dab(context, p, touched));
        return dirty;
    }

    private RectI DrawFreehand(ToolContext context, (int X, int Y) target)
    {
        bool pixelPerfect = _size == 1 && context.Options.PencilPixelPerfect;
        var dirty = RectI.Empty;
        foreach (var next in LinePixels(_pos, target))
        {
            // previous → _pos → next turning a corner: the two ends already touch diagonally, so _pos is surplus.
            // Only pixels this step itself painted are taken back, never ones an earlier part of the stroke needs.
            if (pixelPerfect && _previous is { } a
                && Math.Abs(next.X - a.X) == 1 && Math.Abs(next.Y - a.Y) == 1
                && (_pos.X == a.X || _pos.Y == a.Y))
            {
                dirty = dirty.Union(BrushEngine.PencilRestore(context.ActiveLayer.Surface, Before!, _coverage!, _lastDab));
            }
            else
            {
                _previous = _pos;
            }
            _lastDab.Clear();
            dirty = dirty.Union(Dab(context, next, _lastDab));
            _pos = next;
        }
        return dirty;
    }

    /// <summary>Bresenham from one pixel to another, without the starting pixel.</summary>
    private static IEnumerable<(int X, int Y)> LinePixels((int X, int Y) from, (int X, int Y) to)
    {
        int x = from.X, y = from.Y;
        int dx = Math.Abs(to.X - x), sx = x < to.X ? 1 : -1;
        int dy = -Math.Abs(to.Y - y), sy = y < to.Y ? 1 : -1;
        int err = dx + dy;
        while (x != to.X || y != to.Y)
        {
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x += sx; }
            if (e2 <= dx) { err += dx; y += sy; }
            yield return (x, y);
        }
    }

    /// <summary>
    /// Snap to the slopes that give even stair-steps: horizontal, vertical, 1:1 and 2:1. A 2:1 line spans
    /// 2k+1 by k pixels so that every step, the first and last included, is exactly two pixels long.
    /// </summary>
    private static (int X, int Y) SnapLine((int X, int Y) start, (int X, int Y) target)
    {
        int dx = target.X - start.X, dy = target.Y - start.Y;
        int major = Math.Max(Math.Abs(dx), Math.Abs(dy)), minor = Math.Min(Math.Abs(dx), Math.Abs(dy));
        if (major == 0) return start;
        double angle = Math.Atan2(minor, major) * 180 / Math.PI;
        const double TwoToOne = 26.565;
        if (angle < TwoToOne / 2)
        {
            minor = 0;
        }
        else if (angle > (TwoToOne + 45) / 2)
        {
            major = minor = (major + minor + 1) / 2;
        }
        else
        {
            minor = Math.Max(0, (int)Math.Round((2 * major + minor - 2) / 5.0));
            major = 2 * minor + 1;
        }
        bool wide = Math.Abs(dx) >= Math.Abs(dy);
        return (start.X + Math.Sign(dx) * (wide ? major : minor), start.Y + Math.Sign(dy) * (wide ? minor : major));
    }
}

public sealed class EraserTool : CoverageBrushToolBase
{
    public override string Id => "eraser";
    public override string Name => "Eraser";
    public override string Shortcut => "E";
    public override string HelpText => "Click and drag to erase a portion of the image. Shift+click erases a straight line from the last stroke.";

    protected override RectI StampSegment(ToolContext context, Surface before, byte[] coverage,
        double x0, double y0, double x1, double y1, SelectionMask? clip, double pressure)
        => BrushEngine.EraseStroke(context.ActiveLayer.Surface, before, coverage, x0, y0, x1, y1,
            context.Options.BrushWidth, context.Options.BrushHardness, context.Options.Antialiasing,
            context.Options.Opacity, clip, pressure);

    protected override RectI StampTip(ToolContext context, Surface before, byte[] coverage, (float[] Values, int Side) picture, double x, double y, SelectionMask? clip)
        => BrushEngine.ErasePicture(context.ActiveLayer.Surface, before, coverage, picture, x, y, context.Options.Opacity, context.Options.Antialiasing, clip);
}

public sealed class PaintBucketTool : StrokeToolBase
{
    public override string Id => "paint-bucket";
    public override string Name => "Paint Bucket";
    public override string Shortcut => "F";
    public override string HelpText => "Click to fill an area of similar color. Shift+click for a global fill.";

    public override void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
        int x = (int)Math.Floor(pointer.X), y = (int)Math.Floor(pointer.Y);
        if ((uint)x >= (uint)context.Document.Width || (uint)y >= (uint)context.Document.Height) return;
        var flood = pointer.Shift ? FloodMode.Global : context.Options.FloodMode;
        var selection = context.Document.Selection;
        var constraint = selection.IsEmpty ? null : selection;
        if (constraint is not null && flood == FloodMode.Local && constraint[x, y] == 0) return;

        PaintColor = pointer.Button == PointerButton.Right ? context.SecondaryColor : context.PrimaryColor;
        var layer = context.ActiveLayer.Surface;
        var source = GetSampleSource(context, layer);
        var mask = SelectionMask.FromFlood(source, x, y, context.Options.Tolerance, flood,
            context.Options.ToleranceAlphaMode, context.Options.SelectionQuality, constraint, out var bounds);
        if (!ReferenceEquals(source, layer)) source.Dispose();
        if (bounds.IsEmpty) return;

        Before = layer.Clone();
        var cov = mask.Coverage;
        var dst = layer.Pixels;
        int w = layer.Width;
        var blendMode = context.Options.BlendMode;
        byte opacity = context.Options.Opacity;
        bool hatch = context.Options.BrushFillType == BrushFillType.Hatch;
        bool anyChanged = false;

        if (!hatch && blendMode == LayerBlendMode.Normal && opacity == 255 && PaintColor.A == 255)
        {
            for (int yy = bounds.Y; yy < bounds.Bottom; yy++)
            {
                int row = yy * w;
                for (int xx = bounds.X; xx < bounds.Right; xx++)
                {
                    int idx = row + xx;
                    byte c = cov[idx];
                    if (c == 0) continue;
                    var old = dst[idx];
                    var next = c == 255 ? PaintColor : BlendOps.BlendWithCoverage(old, PaintColor, blendMode, opacity, c);
                    if (next == old) continue;
                    dst[idx] = next;
                    anyChanged = true;
                }
            }
        }
        else
        {
            var secondary = context.SecondaryColor;
            for (int yy = bounds.Y; yy < bounds.Bottom; yy++)
            {
                int row = yy * w;
                for (int xx = bounds.X; xx < bounds.Right; xx++)
                {
                    int idx = row + xx;
                    byte c = cov[idx];
                    if (c == 0) continue;
                    var fillColor = hatch && (((xx + yy) & 7) < 2) ? secondary : PaintColor;
                    var old = dst[idx];
                    var next = c == 255
                        ? BlendOps.Blend(old, fillColor, blendMode, opacity)
                        : BlendOps.BlendWithCoverage(old, fillColor, blendMode, opacity, c);
                    if (next == old) continue;
                    dst[idx] = next;
                    anyChanged = true;
                }
            }
        }

        if (!anyChanged)
        {
            Before = null;
            Dirty = RectI.Empty;
            AnyChange = false;
            return;
        }

        KeepTransparency(context, bounds);
        Dirty = bounds;
        AnyChange = true;
        context.Invalidate?.Invoke(bounds);
        CommitStroke(context);
    }

    private static Surface GetSampleSource(ToolContext context, Surface activeSurface)
    {
        if (!context.Options.SampleAllLayers) return activeSurface;
        Layer? singleVisible = null;
        foreach (var candidate in context.Document.Layers)
        {
            if (!candidate.Visible || candidate.Opacity == 0) continue;
            if (singleVisible is not null)
            {
                singleVisible = null;
                break;
            }
            singleVisible = candidate;
        }
        if (singleVisible is not null &&
            ReferenceEquals(singleVisible, context.ActiveLayer) &&
            singleVisible.Opacity == 255 &&
            singleVisible.Mask is null &&
            singleVisible.Folder is null &&
            singleVisible.BlendMode == LayerBlendMode.Normal)
        {
            return activeSurface;
        }
        return Merged(context.Document);
    }

    private static Surface Merged(Document document)
    {
        var s = new Surface(document.Width, document.Height);
        Compositor.Composite(document, s, s.Bounds);
        return s;
    }
}

public sealed class ColorPickerTool : ToolBase
{
    public override string Id => "color-picker";
    public override string Name => "Color Picker";
    public override string Shortcut => "K";
    public override string HelpText => "Click or drag to pick a color; right button for the secondary color. With a paint tool, Alt+click picks without switching.";

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        base.Begin(context, pointer);
        Pick(context, pointer, final: false);
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        base.Move(context, pointer);
        if (Active) Pick(context, pointer with { Button = Start.Button }, final: false);
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
        Pick(context, pointer, final: true);
    }

    /// <summary>Sample the image under the pointer into the primary or, with the right button, the secondary color.</summary>
    public static void Pick(ToolContext context, PointerInput pointer, bool final)
    {
        int x = (int)Math.Floor(pointer.X), y = (int)Math.Floor(pointer.Y);
        bool secondary = pointer.Button == PointerButton.Right;
        ColorBgra color;
        if ((uint)x < (uint)context.Document.Width && (uint)y < (uint)context.Document.Height)
        {
            color = context.Sample(x, y, context.Options.SampleAllLayers);
            if (secondary) context.SecondaryColor = color;
            else context.PrimaryColor = color;
        }
        else
        {
            // Released outside the image: the last color picked inside it stands.
            color = secondary ? context.SecondaryColor : context.PrimaryColor;
        }
        context.ReportStatus?.Invoke($"{(secondary ? "Secondary" : "Primary")} color: #{color.ToHex()}  (R {color.R}, G {color.G}, B {color.B}, A {color.A})");
        context.ColorPicked?.Invoke(color, secondary, final);
    }
}

/// <summary>
/// Gradient that stays editable after it is drawn: its two ends and the line itself can be dragged, and colors and
/// options update it live, until Enter, a tool switch or the start of the next gradient commits it.
/// </summary>
public sealed class GradientTool : StrokeToolBase, IPendingCommitTool
{
    private enum DragMode { None, Start, End, Line }

    private DragMode _drag;
    private double _x0, _y0, _x1, _y1;
    private double _grabX, _grabY;
    private bool _swapColors;
    private double _zoom = 1;

    public override bool CoalescesMoves => true;

    public override string Id => "gradient";
    public override string Name => "Gradient";
    public override string Shortcut => "G";
    public override string HelpText => "Drag to draw; right-drag swaps the colors, Shift snaps the angle. Then drag the ends or the line to adjust. Enter to finish, Esc to cancel.";

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        _zoom = Math.Max(0.01, context.ViewZoom);
        if (Active && Before is not null)
        {
            _drag = HitTest(pointer.X, pointer.Y);
            if (_drag != DragMode.None)
            {
                (_grabX, _grabY) = (pointer.X, pointer.Y);
                return;
            }
            Commit(context);
        }
        pointer = Snapped(context, pointer);
        base.Begin(context, pointer);
        Before = context.ActiveLayer.Surface.Clone();
        Dirty = RectI.Empty;
        AnyChange = false;
        _swapColors = pointer.Button == PointerButton.Right;
        _x0 = _x1 = pointer.X;
        _y0 = _y1 = pointer.Y;
        _drag = DragMode.End;
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (Before is null || _drag == DragMode.None) return;
        _zoom = Math.Max(0.01, context.ViewZoom);
        if (_drag != DragMode.Line) pointer = Snapped(context, pointer);
        switch (_drag)
        {
            case DragMode.Start: (_x0, _y0) = Snap(_x1, _y1, pointer); break;
            case DragMode.End: (_x1, _y1) = Snap(_x0, _y0, pointer); break;
            case DragMode.Line:
                double dx = pointer.X - _grabX, dy = pointer.Y - _grabY;
                _x0 += dx; _x1 += dx; _y0 += dy; _y1 += dy;
                (_grabX, _grabY) = (pointer.X, pointer.Y);
                break;
        }
        Update(context);
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        if (Before is null) { Active = false; return; }
        Move(context, pointer);
        _drag = DragMode.None;
        // A click without a drag draws nothing and leaves nothing to edit.
        if (Length < 1) Cancel(context);
    }

    /// <summary>Redraw with the current colors and options.</summary>
    public void Update(ToolContext context)
    {
        if (!Active || Before is null) return;
        var region = context.Document.BoundsForSelectionOrAll();
        context.ActiveLayer.Surface.CopyPixelsFrom(Before, region);
        var (c0, c1) = _swapColors ? (context.SecondaryColor, context.PrimaryColor) : (context.PrimaryColor, context.SecondaryColor);
        GradientEngine.Render(context.ActiveLayer.Surface, _x0, _y0, _x1, _y1, c0, c1,
            context.Options.GradientType, context.Options.GradientRepeat, context.Options.GradientAlphaOnly,
            context.Document.Selection.IsEmpty ? null : context.Document.Selection, context.Options.GradientOpacity);
        KeepTransparency(context, region);
        AnyChange = Length >= 1;
        Dirty = region;
        context.Invalidate?.Invoke(region);
    }

    public void Commit(ToolContext context)
    {
        Active = false;
        _drag = DragMode.None;
        CommitStroke(context);
    }

    public override void Cancel(ToolContext context)
    {
        _drag = DragMode.None;
        base.Cancel(context);
        context.InvalidateAll();
    }

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (!Active || Before is null) return;
        overlay.Lines.Add((_x0, _y0, _x1, _y1));
        overlay.Points.Add((_x0, _y0));
        overlay.Points.Add((_x1, _y1));
    }

    /// <summary>Whether a press here would adjust the gradient instead of starting a new one.</summary>
    public bool IsOverHandle(double x, double y, double zoom)
    {
        _zoom = Math.Max(0.01, zoom);
        return Active && Before is not null && HitTest(x, y) != DragMode.None;
    }

    private double Length => Math.Sqrt((_x1 - _x0) * (_x1 - _x0) + (_y1 - _y0) * (_y1 - _y0));

    private DragMode HitTest(double x, double y)
    {
        double reach = 10 / _zoom;
        if (Distance(x, y, _x1, _y1) <= reach) return DragMode.End;
        if (Distance(x, y, _x0, _y0) <= reach) return DragMode.Start;
        double dx = _x1 - _x0, dy = _y1 - _y0, lengthSq = dx * dx + dy * dy;
        if (lengthSq < 1e-6) return DragMode.None;
        double t = Math.Clamp(((x - _x0) * dx + (y - _y0) * dy) / lengthSq, 0, 1);
        return Distance(x, y, _x0 + dx * t, _y0 + dy * t) <= reach * 0.7 ? DragMode.Line : DragMode.None;
    }

    private static double Distance(double ax, double ay, double bx, double by) => Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));

    private static (double X, double Y) Snap(double fromX, double fromY, PointerInput pointer)
    {
        if (!pointer.Shift) return (pointer.X, pointer.Y);
        const double step = Math.PI / 12;
        double angle = Math.Round(Math.Atan2(pointer.Y - fromY, pointer.X - fromX) / step) * step;
        double length = Distance(pointer.X, pointer.Y, fromX, fromY);
        return (fromX + Math.Cos(angle) * length, fromY + Math.Sin(angle) * length);
    }
}

public sealed class CloneStampTool : StrokeToolBase
{
    private double _sourceX;
    private double _sourceY;
    private bool _hasSource;
    private bool _hasOffset;
    private int _offsetX;
    private int _offsetY;
    private double _cursorX;
    private double _cursorY;
    private double _lastRadius = 5;
    private byte[]? _coverage;
    private Surface? _merged;

    public bool HasSource => _hasSource;

    public override string Id => "clone-stamp";
    public override string Name => "Clone Stamp";
    public override string Shortcut => "L";
    public override string HelpText => "Ctrl+click to choose what to copy, then paint to copy it. Aligned keeps the same distance to the source across strokes.";

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        if (pointer.Ctrl)
        {
            _sourceX = Math.Floor(pointer.X) + 0.5;
            _sourceY = Math.Floor(pointer.Y) + 0.5;
            _cursorX = pointer.X;
            _cursorY = pointer.Y;
            _lastRadius = Math.Max(0.5, context.Options.BrushWidth * 0.5);
            _hasSource = true;
            _hasOffset = false;
            Active = false;
            context.ReportStatus?.Invoke($"Clone source set at ({(int)Math.Floor(pointer.X)}, {(int)Math.Floor(pointer.Y)}).");
            return;
        }
        if (!_hasSource)
        {
            Active = false;
            context.ReportStatus?.Invoke("Ctrl+click first to set the clone source.");
            return;
        }
        base.Begin(context, pointer);
        BeginStroke(context, pointer);
        if (!_hasOffset || !context.Options.CloneAligned)
        {
            _offsetX = (int)Math.Floor(_sourceX) - (int)Math.Floor(pointer.X);
            _offsetY = (int)Math.Floor(_sourceY) - (int)Math.Floor(pointer.Y);
            _hasOffset = true;
        }
        _coverage = new byte[context.Document.Width * context.Document.Height];
        _merged = context.Options.CloneSampleAllLayers ? context.Document.Flatten() : null;
        Stamp(context, pointer.X, pointer.Y, pointer);
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (!_hasSource || Before is null) return;
        Stamp(context, Last.X, Last.Y, pointer);
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
        // The source marker follows an aligned stroke, showing where the next one will copy from.
        if (_hasSource && _coverage is not null && context.Options.CloneAligned)
            (_sourceX, _sourceY) = (Math.Floor(_cursorX) + _offsetX + 0.5, Math.Floor(_cursorY) + _offsetY + 0.5);
        ReleaseBuffers();
        if (_hasSource) CommitStroke(context);
    }

    public override void Cancel(ToolContext context)
    {
        ReleaseBuffers();
        base.Cancel(context);
    }

    private void ReleaseBuffers()
    {
        _coverage = null;
        _merged?.Dispose();
        _merged = null;
    }

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (!_hasSource) return;
        double sx = Active ? _cursorX + _offsetX : _sourceX;
        double sy = Active ? _cursorY + _offsetY : _sourceY;
        overlay.Circles.Add((sx, sy, _lastRadius));
        double cross = Math.Max(4, Math.Min(10, _lastRadius * 0.5));
        overlay.Lines.Add((sx - cross, sy, sx + cross, sy));
        overlay.Lines.Add((sx, sy - cross, sx, sy + cross));
        if (Active)
        {
            overlay.Circles.Add((_cursorX, _cursorY, _lastRadius));
        }
    }

    private void Stamp(ToolContext context, double fromX, double fromY, PointerInput pointer)
    {
        if (Before is null || _coverage is null) return;
        _cursorX = pointer.X;
        _cursorY = pointer.Y;
        _lastRadius = Math.Max(0.5, context.Options.BrushWidth * 0.5 * Math.Clamp(pointer.Pressure, 0.05, 1.0));
        MarkDirty(context, BrushEngine.CloneStroke(
            context.ActiveLayer.Surface, Before, _merged ?? Before, _coverage,
            fromX, fromY, pointer.X, pointer.Y, _offsetX, _offsetY,
            context.Options.BrushWidth, context.Options.BrushHardness, context.Options.Antialiasing,
            context.Options.BlendMode, context.Options.Opacity,
            context.Document.Selection.IsEmpty ? null : context.Document.Selection, pointer.Pressure));
    }
}

public sealed class RecolorTool : StrokeToolBase
{
    private const double MaxBgraDistance = 441.6729559300637;

    private ColorBgra _targetColor;
    private ColorBgra _replacementColor;
    private bool _hasTarget;
    private byte[]? _strokeCoverage;

    public override string Id => "recolor";
    public override string Name => "Recolor";
    public override string Shortcut => "R";
    public override string HelpText => "Click and drag to recolor pixels matching the sampled or secondary color. Left click uses primary color, right click uses secondary color.";

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        base.Begin(context, pointer);
        BeginStroke(context, pointer);
        _strokeCoverage = new byte[context.Document.Width * context.Document.Height];

        bool right = pointer.Button == PointerButton.Right;
        _replacementColor = right ? context.SecondaryColor : context.PrimaryColor;
        if (context.Options.RecolorSampling == RecolorToolSamplingMode.SecondaryColor)
        {
            _targetColor = right ? context.PrimaryColor : context.SecondaryColor;
            _hasTarget = true;
        }
        else
        {
            int sx = (int)Math.Floor(pointer.X);
            int sy = (int)Math.Floor(pointer.Y);
            if (Before is not null && (uint)sx < (uint)Before.Width && (uint)sy < (uint)Before.Height)
            {
                _targetColor = Before[sx, sy];
                _hasTarget = true;
            }
            else
            {
                _hasTarget = false;
            }
        }

        double radius = Math.Max(0.5, context.Options.BrushWidth * 0.5 * Math.Clamp(pointer.Pressure, 0.05, 1.0));
        RecolorAt(context, pointer.X, pointer.Y, radius);
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        double radius = Math.Max(0.5, context.Options.BrushWidth * 0.5 * Math.Clamp(pointer.Pressure, 0.05, 1.0));
        double dx = pointer.X - Last.X, dy = pointer.Y - Last.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        double spacing = Math.Max(0.35, radius * 0.25);
        int steps = Math.Max(1, (int)Math.Ceiling(distance / spacing));
        for (int i = 1; i <= steps; i++)
        {
            double t = i / (double)steps;
            RecolorAt(context, Last.X + dx * t, Last.Y + dy * t, radius);
        }
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
        _strokeCoverage = null;
        _hasTarget = false;
        CommitStroke(context);
    }

    public override void Cancel(ToolContext context)
    {
        _strokeCoverage = null;
        _hasTarget = false;
        base.Cancel(context);
    }

    private void RecolorAt(ToolContext context, double x, double y, double radius)
    {
        if (Before is null || _strokeCoverage is null) return;
        if (!_hasTarget)
        {
            int sx = (int)Math.Floor(x);
            int sy = (int)Math.Floor(y);
            if ((uint)sx >= (uint)Before.Width || (uint)sy >= (uint)Before.Height) return;
            _targetColor = Before[sx, sy];
            _hasTarget = true;
        }

        bool antialias = context.Options.Antialiasing;
        var (outer, inner) = BrushEngine.GetCoverageRadii(radius, context.Options.BrushHardness, antialias);
        int minX = Math.Max(0, (int)Math.Floor(x - outer - 1));
        int maxX = Math.Min(context.Document.Width - 1, (int)Math.Ceiling(x + outer + 1));
        int minY = Math.Max(0, (int)Math.Floor(y - outer - 1));
        int maxY = Math.Min(context.Document.Height - 1, (int)Math.Ceiling(y + outer + 1));
        if (maxX < minX || maxY < minY) return;

        var layer = context.ActiveLayer.Surface;
        int w = layer.Width;
        var beforePixels = Before.Pixels;
        var dstPixels = layer.Pixels;
        var clip = context.Document.Selection.IsEmpty ? null : context.Document.Selection;

        double outerSq = outer * outer;
        double innerSq = inner * inner;
        int tolerance = Math.Clamp(context.Options.Tolerance, 0, 100);
        double threshold = tolerance / 100.0 * MaxBgraDistance;
        double thresholdSq = threshold * threshold;
        double opacityScale = context.Options.Opacity / 255.0;

        for (int yy = minY; yy <= maxY; yy++)
        {
            int row = yy * w;
            for (int xx = minX; xx <= maxX; xx++)
            {
                int idx = row + xx;
                byte cover = BrushEngine.ComputeBrushCoverage(xx, yy, x, y, outer, outerSq, inner, innerSq, antialias, clip);
                if (cover == 0 || cover <= _strokeCoverage[idx]) continue;

                var c = beforePixels[idx];
                if (!MatchesTarget(c, _targetColor, tolerance, thresholdSq)) continue;

                _strokeCoverage[idx] = cover;
                var recolored = RecolorPixel(c, _targetColor, _replacementColor);
                double t = (cover / 255.0) * opacityScale;
                var next = t >= 1.0 - 1e-6 ? recolored : LerpPremultiplied(c, recolored, t);
                if (next == dstPixels[idx]) continue;

                dstPixels[idx] = next;
                Dirty = Dirty.Union(new RectI(xx, yy, 1, 1));
                AnyChange = true;
            }
        }
        var touched = RectI.FromLtrb(minX, minY, maxX + 1, maxY + 1);
        KeepTransparency(context, touched);
        context.Invalidate?.Invoke(touched);
    }

    private static bool MatchesTarget(ColorBgra c, ColorBgra target, int tolerance, double thresholdSq)
    {
        if (c == target) return true;
        if (tolerance <= 0) return false;
        int db = c.B - target.B, dg = c.G - target.G, dr = c.R - target.R, da = c.A - target.A;
        return db * db + dg * dg + dr * dr + da * da <= thresholdSq;
    }

    /// <summary>
    /// Replace target with replacement while preserving the pixel's relative luminance shading and alpha offset.
    /// </summary>
    private static ColorBgra RecolorPixel(ColorBgra c, ColorBgra target, ColorBgra replacement)
    {
        double cLum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
        double tLum = 0.299 * target.R + 0.587 * target.G + 0.114 * target.B;
        double lumDelta = cLum - tLum;

        byte r = ClampByte(Math.Round(replacement.R + lumDelta));
        byte g = ClampByte(Math.Round(replacement.G + lumDelta));
        byte b = ClampByte(Math.Round(replacement.B + lumDelta));
        byte a = ClampByte(replacement.A + (c.A - target.A));
        return new ColorBgra(b, g, r, a);
    }

    private static ColorBgra LerpPremultiplied(ColorBgra from, ColorBgra to, double t)
    {
        if (from.A == to.A) return ColorBgra.Lerp(from, to, t);
        double a0 = from.A / 255.0;
        double a1 = to.A / 255.0;
        double a = a0 + (a1 - a0) * t;
        if (a <= 1e-6) return ColorBgra.Zero;
        double r = (from.R * a0 + (to.R * a1 - from.R * a0) * t) / a;
        double g = (from.G * a0 + (to.G * a1 - from.G * a0) * t) / a;
        double b = (from.B * a0 + (to.B * a1 - from.B * a0) * t) / a;
        return new ColorBgra(ClampByte(Math.Round(b)), ClampByte(Math.Round(g)), ClampByte(Math.Round(r)), ClampByte(Math.Round(a * 255.0)));
    }

    private static byte ClampByte(double value) => (byte)Math.Clamp((int)value, 0, 255);
}

internal static class DocumentBoundsExtensions
{
    public static RectI BoundsForSelectionOrAll(this Document document)
    {
        var b = document.Selection.GetBounds();
        return b.IsEmpty ? RectI.Bounds(document.Width, document.Height) : b;
    }
}
