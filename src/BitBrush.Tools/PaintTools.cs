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
        Dirty = Dirty.Union(rect);
        AnyChange = true;
        context.Invalidate?.Invoke(rect);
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
    private double _cursorX;
    private double _cursorY;
    private double _cursorRadius = 5;

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        base.Begin(context, pointer);
        BeginStroke(context, pointer);
        _strokeCoverage = new byte[context.Document.Width * context.Document.Height];
        UpdateCursor(context, pointer);
        if (Before is null) return;
        var clip = context.Document.Selection.IsEmpty ? null : context.Document.Selection;
        var r = StampSegment(context, Before, _strokeCoverage, pointer.X, pointer.Y, pointer.X, pointer.Y, clip, pointer.Pressure, includeStart: true);
        MarkDirty(context, r);
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        UpdateCursor(context, pointer);
        if (Before is not null && _strokeCoverage is not null)
        {
            var clip = context.Document.Selection.IsEmpty ? null : context.Document.Selection;
            var r = StampSegment(context, Before, _strokeCoverage, Last.X, Last.Y, pointer.X, pointer.Y, clip, pointer.Pressure, includeStart: false);
            MarkDirty(context, r);
        }
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
        _strokeCoverage = null;
        CommitStroke(context);
    }

    public override void Cancel(ToolContext context)
    {
        _strokeCoverage = null;
        base.Cancel(context);
    }

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (Active) overlay.Circles.Add((_cursorX, _cursorY, _cursorRadius));
    }

    protected abstract RectI StampSegment(ToolContext context, Surface before, byte[] coverage,
        double x0, double y0, double x1, double y1, SelectionMask? clip, double pressure, bool includeStart);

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
    public override string HelpText => "Left click to draw with primary color, right click to draw with secondary color.";

    protected override RectI StampSegment(ToolContext context, Surface before, byte[] coverage,
        double x0, double y0, double x1, double y1, SelectionMask? clip, double pressure, bool includeStart)
        => BrushEngine.StampStroke(context.ActiveLayer.Surface, before, coverage, x0, y0, x1, y1,
            context.Options.BrushWidth, context.Options.BrushHardness, context.Options.Antialiasing,
            PaintColor, context.Options.BlendMode, context.Options.Opacity, clip, pressure, includeStart);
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
        return BrushEngine.PencilDab(context.ActiveLayer.Surface, Before!, _coverage!, at.X, at.Y, _insets,
            PaintColor, context.Options.BlendMode, context.Options.Opacity, clip, touched);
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
    public override string HelpText => "Click and drag to erase a portion of the image.";

    protected override RectI StampSegment(ToolContext context, Surface before, byte[] coverage,
        double x0, double y0, double x1, double y1, SelectionMask? clip, double pressure, bool includeStart)
        => BrushEngine.EraseStroke(context.ActiveLayer.Surface, before, coverage, x0, y0, x1, y1,
            context.Options.BrushWidth, context.Options.BrushHardness, context.Options.Antialiasing,
            context.Options.Opacity, clip, pressure, includeStart);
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
    public override string HelpText => "Click to sample a color. Right-click samples into the secondary color.";

    public override void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
        int x = (int)Math.Floor(pointer.X), y = (int)Math.Floor(pointer.Y);
        var color = context.Sample(x, y, context.Options.SampleAllLayers);
        if (pointer.Button == PointerButton.Right) context.SecondaryColor = color;
        else context.PrimaryColor = color;
        context.ReportStatus?.Invoke($"Sampled {color}");
        context.Changed?.Invoke(RectI.Empty);
    }
}

public sealed class GradientTool : StrokeToolBase
{
    public override bool CoalescesMoves => true;

    public override string Id => "gradient";
    public override string Name => "Gradient";
    public override string Shortcut => "G";
    public override string HelpText => "Click and drag to start drawing. Hold Shift while drawing to constrain the angle.";

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        base.Begin(context, pointer);
        Before = context.ActiveLayer.Surface.Clone();
        Dirty = RectI.Empty;
        AnyChange = false;
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (Before is null) return;
        var region = context.Document.BoundsForSelectionOrAll();
        context.ActiveLayer.Surface.CopyPixelsFrom(Before, region);
        RenderGradient(context, pointer);
        Last = pointer;
        context.Invalidate?.Invoke(region);
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
        if (Before is null) return;
        context.ActiveLayer.Surface.CopyPixelsFrom(Before);
        RenderGradient(context, pointer);
        AnyChange = true;
        Dirty = context.Document.BoundsForSelectionOrAll();
        context.InvalidateAll();
        CommitStroke(context);
    }

    private void RenderGradient(ToolContext context, PointerInput pointer)
    {
        double x0 = Start.X, y0 = Start.Y, x1 = pointer.X, y1 = pointer.Y;
        if (pointer.Shift)
        {
            double angle = Math.Round(Math.Atan2(y1 - y0, x1 - x0) / (Math.PI / 4)) * (Math.PI / 4);
            double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            x1 = x0 + Math.Cos(angle) * len;
            y1 = y0 + Math.Sin(angle) * len;
        }
        GradientEngine.Render(context.ActiveLayer.Surface, x0, y0, x1, y1, context.PrimaryColor, context.SecondaryColor,
            context.Options.GradientType, context.Options.GradientRepeat, context.Options.GradientAlphaOnly,
            context.Document.Selection.IsEmpty ? null : context.Document.Selection);
    }
}

public sealed class CloneStampTool : StrokeToolBase
{
    private double _sourceX;
    private double _sourceY;
    private bool _hasSource;
    private int _offsetX;
    private int _offsetY;
    private double _cursorX;
    private double _cursorY;
    private double _lastRadius = 5;

    public bool HasSource => _hasSource;

    public override string Id => "clone-stamp";
    public override string Name => "Clone Stamp";
    public override string Shortcut => "L";
    public override string HelpText => "Ctrl+click to set the anchor point. Then, left click and draw to copy from it.";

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
        _offsetX = (int)Math.Floor(_sourceX) - (int)Math.Floor(pointer.X);
        _offsetY = (int)Math.Floor(_sourceY) - (int)Math.Floor(pointer.Y);
        _cursorX = pointer.X;
        _cursorY = pointer.Y;
        _lastRadius = Math.Max(0.5, context.Options.BrushWidth * 0.5 * Math.Clamp(pointer.Pressure, 0.05, 1.0));
        Clone(context, pointer.X, pointer.Y, pointer.Pressure);
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (!_hasSource || Before is null) return;
        double radius = Math.Max(0.5, context.Options.BrushWidth * 0.5 * Math.Clamp(pointer.Pressure, 0.05, 1.0));
        _lastRadius = radius;
        double dx = pointer.X - Last.X, dy = pointer.Y - Last.Y;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        double spacing = Math.Max(0.5, radius * 0.25);
        int steps = Math.Max(1, (int)Math.Ceiling(dist / spacing));
        for (int i = 1; i <= steps; i++)
        {
            double t = i / (double)steps;
            Clone(context, Last.X + dx * t, Last.Y + dy * t, pointer.Pressure);
        }
        _cursorX = pointer.X;
        _cursorY = pointer.Y;
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
        if (_hasSource) CommitStroke(context);
    }

    public override void Cancel(ToolContext context)
    {
        if (Before is not null)
        {
            context.ActiveLayer.Surface.CopyPixelsFrom(Before);
            context.InvalidateAll();
            Before = null;
            AnyChange = false;
        }
        Active = false;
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

    private void Clone(ToolContext context, double x, double y, double pressure)
    {
        if (Before is null) return;
        double radius = Math.Max(0.5, context.Options.BrushWidth * 0.5 * Math.Clamp(pressure, 0.05, 1.0));
        var r = BrushEngine.CloneStamp(
            context.ActiveLayer.Surface,
            Before,
            x, y,
            _offsetX, _offsetY,
            radius,
            context.Options.BrushHardness,
            context.Options.Antialiasing,
            context.Options.BlendMode,
            context.Options.Opacity,
            context.Document.Selection.IsEmpty ? null : context.Document.Selection);
        MarkDirty(context, r);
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
        context.Invalidate?.Invoke(RectI.FromLtrb(minX, minY, maxX + 1, maxY + 1));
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
