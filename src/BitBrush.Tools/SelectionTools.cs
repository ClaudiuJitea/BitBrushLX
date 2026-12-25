using System.Numerics;
using BitBrush.Core;
using BitBrush.History;

namespace BitBrush.Tools;

/// <summary>Shared selection-tool behaviour: live rubber band, combine mode, AA quality, one history entry.</summary>
public abstract class SelectionToolBase : ToolBase
{
    protected RectI PreviewBounds;
    protected readonly List<Vector2> Points = new();
    private SelectionMask? _before;
    private SelectionCombineMode _mode;

    public override string Shortcut => "S";

    /// <summary>The edges of the selection keep to guides.</summary>
    protected virtual bool Snaps => true;

    private PointerInput Aligned(ToolContext context, PointerInput pointer) => Snaps ? Snapped(context, pointer) : pointer;

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        pointer = Aligned(context, pointer);
        base.Begin(context, pointer);
        _before = context.Document.Selection.Clone();
        _mode = pointer.Button == PointerButton.Right ? SelectionCombineMode.Exclude
            : pointer.Ctrl ? (pointer.Alt ? SelectionCombineMode.Intersect : SelectionCombineMode.Union)
            : pointer.Alt ? SelectionCombineMode.Exclude
            : context.Options.SelectionMode;
        Points.Clear();
        Points.Add(new Vector2((float)pointer.X, (float)pointer.Y));
        PreviewBounds = RectI.Empty;
        UpdatePreview(context, pointer);
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        pointer = Aligned(context, pointer);
        base.Move(context, pointer);
        Points.Add(new Vector2((float)pointer.X, (float)pointer.Y));
        UpdatePreview(context, pointer);
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        if (!Active) return;
        Active = false;
        pointer = Aligned(context, pointer);
        UpdatePreview(context, pointer);
        var before = _before ?? context.Document.Selection.Clone();
        _before = null;
        var preview = BuildMask(context, pointer);
        if (preview.IsEmpty)
        {
            if (_mode == SelectionCombineMode.Replace && !before.IsEmpty)
            {
                var empty = SelectionMask.EmptyFor(context.Document.Width, context.Document.Height);
                context.Document.SetSelection(empty);
                context.History.Push(new DelegateHistoryCommand("Deselect", () => context.Document.SetSelection(before), () => context.Document.SetSelection(empty), changesImage: false));
            }
            context.InvalidateAll();
            return;
        }
        var combined = before.Combine(preview, _mode);
        context.Document.SetSelection(combined);
        var after = combined.Clone();
        context.History.Push(new DelegateHistoryCommand(Name, () => context.Document.SetSelection(before), () => context.Document.SetSelection(after), changesImage: false));
        context.InvalidateAll();
    }

    public override void Cancel(ToolContext context)
    {
        Active = false;
        _before = null;
        PreviewBounds = RectI.Empty;
        context.InvalidateAll();
    }

    protected abstract void UpdatePreview(ToolContext context, PointerInput pointer);
    protected abstract SelectionMask BuildMask(ToolContext context, PointerInput pointer);

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (!Active || PreviewBounds.IsEmpty) return;
        overlay.Rectangles.Add((PreviewBounds.X, PreviewBounds.Y, PreviewBounds.Right, PreviewBounds.Bottom));
    }

    /// <summary>
    /// The corners of the dragged box. A square (Shift), a fixed proportion and a fixed size cover whole pixels: a
    /// square that starts in the middle of a pixel would otherwise come out one pixel wider than high.
    /// Shift is the only shape modifier; Ctrl and Alt are kept for the combine mode chosen in <see cref="Begin"/>.
    /// </summary>
    protected static (double X0, double Y0, double X1, double Y1) Constrain(double x0, double y0, double x1, double y1, PointerInput p, ToolOptions options)
    {
        if (options.SelectionDrawMode == SelectionDrawMode.FixedSize)
        {
            // The box hangs on the pointer, so dragging places it.
            double left = Math.Floor(x1), top = Math.Floor(y1);
            return (left, top, left + Math.Max(1, options.SelectionFixedWidth), top + Math.Max(1, options.SelectionFixedHeight));
        }
        double dx = x1 - x0, dy = y1 - y0, ratio;
        if (p.Shift) ratio = 1;
        else if (options.SelectionDrawMode == SelectionDrawMode.FixedRatio) ratio = Math.Max(0.001, options.SelectionRatioWidth) / Math.Max(0.001, options.SelectionRatioHeight);
        else return (x0, y0, x1, y1);
        // A click without a drag still means "deselect".
        if (dx == 0 && dy == 0) return (x0, y0, x0, y0);
        double width = Math.Max(Math.Abs(dx), Math.Abs(dy) * ratio);
        double height = Math.Max(1, Math.Round(width / ratio));
        width = Math.Max(1, Math.Round(width));
        // Dragging back over the start keeps the pixel it began on.
        x0 = dx < 0 ? Math.Ceiling(x0) : Math.Floor(x0);
        y0 = dy < 0 ? Math.Ceiling(y0) : Math.Floor(y0);
        return (x0, y0, dx < 0 ? x0 - width : x0 + width, dy < 0 ? y0 - height : y0 + height);
    }
}

public sealed class RectangleSelectTool : SelectionToolBase
{
    public override bool CoalescesMoves => true;

    public override string Id => "rect-select";
    public override string Name => "Rectangle Select";
    public override string HelpText => "Drag to select a rectangle; Shift for a square. Ctrl adds, Alt or right-drag subtracts, Ctrl+Alt keeps the overlap.";

    protected override void UpdatePreview(ToolContext context, PointerInput p)
    {
        var (x0, y0, x1, y1) = Constrain(Start.X, Start.Y, p.X, p.Y, p, context.Options);
        PreviewBounds = RectI.FromLtrb(
            (int)Math.Floor(Math.Min(x0, x1)),
            (int)Math.Floor(Math.Min(y0, y1)),
            (int)Math.Ceiling(Math.Max(x0, x1)),
            (int)Math.Ceiling(Math.Max(y0, y1))).Intersect(RectI.Bounds(context.Document.Width, context.Document.Height));
    }

    protected override SelectionMask BuildMask(ToolContext context, PointerInput p)
        => SelectionMask.FromRectangle(context.Document.Width, context.Document.Height, PreviewBounds, context.Options.SelectionQuality);
}

public sealed class EllipseSelectTool : SelectionToolBase
{
    public override bool CoalescesMoves => true;

    private double _cx;
    private double _cy;
    private double _rx;
    private double _ry;

    public override string Id => "ellipse-select";
    public override string Name => "Ellipse Select";
    public override string HelpText => "Drag to select an ellipse; Shift for a circle. Ctrl adds, Alt or right-drag subtracts, Ctrl+Alt keeps the overlap.";

    protected override void UpdatePreview(ToolContext context, PointerInput p)
    {
        var (x0, y0, x1, y1) = Constrain(Start.X, Start.Y, p.X, p.Y, p, context.Options);
        _cx = (x0 + x1) / 2;
        _cy = (y0 + y1) / 2;
        _rx = Math.Abs(x1 - x0) / 2;
        _ry = Math.Abs(y1 - y0) / 2;
        PreviewBounds = RectI.FromLtrb(
            (int)Math.Floor(_cx - _rx),
            (int)Math.Floor(_cy - _ry),
            (int)Math.Ceiling(_cx + _rx),
            (int)Math.Ceiling(_cy + _ry)).Intersect(RectI.Bounds(context.Document.Width, context.Document.Height));
    }

    protected override SelectionMask BuildMask(ToolContext context, PointerInput p)
        => SelectionMask.FromEllipse(context.Document.Width, context.Document.Height, _cx, _cy, _rx, _ry, context.Options.SelectionQuality);

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (!Active || _rx <= 0 || _ry <= 0) return;
        overlay.Ellipses.Add((_cx, _cy, _rx, _ry));
    }
}

public sealed class LassoSelectTool : SelectionToolBase
{
    protected override bool Snaps => false;

    public override string Id => "lasso-select";
    public override string Name => "Lasso Select";
    public override string HelpText => "Drag to draw the outline of a selection. Ctrl adds, Alt or right-drag subtracts, Ctrl+Alt keeps the overlap.";

    protected override void UpdatePreview(ToolContext context, PointerInput p) { }

    protected override SelectionMask BuildMask(ToolContext context, PointerInput p)
        => SelectionMask.FromPolygon(context.Document.Width, context.Document.Height, Points, context.Options.SelectionQuality);

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (!Active) return;
        for (int i = 1; i < Points.Count; i++)
            overlay.Lines.Add((Points[i - 1].X, Points[i - 1].Y, Points[i].X, Points[i].Y));
        if (Points.Count > 2) overlay.Lines.Add((Points[^1].X, Points[^1].Y, Points[0].X, Points[0].Y));
    }
}

public sealed class MagicWandTool : ToolBase
{
    public override string Id => "magic-wand";
    public override string Name => "Magic Wand";
    public override string Shortcut => "S";
    public override string HelpText => "Click to select an area of similar color. Hold Shift for Global mode.";

    public override void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
        int x = (int)Math.Floor(pointer.X), y = (int)Math.Floor(pointer.Y);
        if ((uint)x >= (uint)context.Document.Width || (uint)y >= (uint)context.Document.Height) return;
        var before = context.Document.Selection.Clone();
        var source = context.Options.SampleAllLayers ? MergedSurface(context.Document) : context.ActiveLayer.Surface;
        var flood = context.Options.FloodMode;
        if (pointer.Shift) flood = FloodMode.Global;
        var mask = SelectionMask.FromFlood(source, x, y, context.Options.Tolerance, flood, context.Options.ToleranceAlphaMode,
            context.Options.SelectionQuality);
        if (source != context.ActiveLayer.Surface) source.Dispose();
        var mode = pointer.Button == PointerButton.Right ? SelectionCombineMode.Exclude
            : pointer.Ctrl ? (pointer.Alt ? SelectionCombineMode.Intersect : SelectionCombineMode.Union)
            : pointer.Alt ? SelectionCombineMode.Exclude
            : context.Options.SelectionMode;
        var combined = before.Combine(mask, mode);
        context.Document.SetSelection(combined);
        var after = combined.Clone();
        context.History.Push(new DelegateHistoryCommand(Name, () => context.Document.SetSelection(before), () => context.Document.SetSelection(after), changesImage: false));
        context.InvalidateAll();
    }

    private static Surface MergedSurface(Document document)
    {
        var s = new Surface(document.Width, document.Height);
        Compositor.Composite(document, s, s.Bounds);
        return s;
    }
}

public sealed class MoveSelectionTool : ToolBase
{
    public override bool CoalescesMoves => true;

    private SelectionMask? _original;
    private MovePixelsTool? _movePixels;
    private bool _moved;

    public override string Id => "move-selection";
    public override string Name => "Move Selection";
    public override string Shortcut => "M";
    public override string HelpText => "Drag to move the selection outline. Hold Ctrl to move the selected pixels instead.";

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        if (pointer.Ctrl)
        {
            _movePixels = new MovePixelsTool { CommitOnRelease = true };
            _movePixels.Begin(context, pointer);
            base.Begin(context, pointer);
            return;
        }
        base.Begin(context, pointer);
        _moved = false;
        if (context.Document.Selection.IsEmpty)
        {
            _original = null;
            context.ReportStatus?.Invoke("Create a selection first before moving it.");
            return;
        }
        _original = context.Document.Selection.Clone();
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (_movePixels is not null)
        {
            _movePixels.Move(context, pointer);
            Last = pointer;
            return;
        }
        if (_original is null) return;
        int dx = (int)Math.Round(pointer.X - Start.X), dy = (int)Math.Round(pointer.Y - Start.Y);
        var moved = _original.Translate(dx, dy);
        context.Document.SetSelection(moved);
        _moved = dx != 0 || dy != 0;
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
        if (_movePixels is not null)
        {
            _movePixels.End(context, pointer);
            _movePixels = null;
            return;
        }
        if (_original is null || !_moved)
        {
            _original = null;
            return;
        }
        var before = _original;
        var after = context.Document.Selection.Clone();
        context.History.Push(new DelegateHistoryCommand(Name, () => context.Document.SetSelection(before), () => context.Document.SetSelection(after), changesImage: false));
        _original = null;
        _moved = false;
    }

    public override void Cancel(ToolContext context)
    {
        Active = false;
        if (_movePixels is not null)
        {
            _movePixels.Cancel(context);
            _movePixels = null;
            return;
        }
        if (_original is not null)
        {
            context.Document.SetSelection(_original);
            context.InvalidateAll();
            _original = null;
        }
        _moved = false;
    }
}
