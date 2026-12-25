using System.Numerics;
using BitBrush.Core;
using BitBrush.History;

namespace BitBrush.Tools;

/// <summary>
/// Interactive vector shape tool supporting post-draw move, 8-handle resize, rotation handle,
/// and live color/option updates before committing on Enter, Apply, tool switch, or clicking outside.
/// </summary>
public sealed class ShapesTool : StrokeToolBase, IPendingCommitTool, IZoomAwareTool
{
    public override bool CoalescesMoves => true;

    private enum DragMode { None, DrawNew, Move, Rotate, Handle }

    private double _cx;
    private double _cy;
    private double _w;
    private double _h;
    private double _angle;
    private bool _hasShape;
    private DragMode _dragMode;
    private int _handleIndex = -1;
    private double _dragAnchorX;
    private double _dragAnchorY;
    private double _startW;
    private double _startH;
    private double _startAngle;
    private bool _rightButton;
    private double _lastZoom = 1.0;

    public void SetViewZoom(double zoom) => _lastZoom = Math.Max(0.05, zoom);

    // Half the painted outline, or 0 when only the interior is painted.
    private double _outlineReach;
    // Where in a handle the drag started, so that the edge follows the pointer without a jump.
    private double _grabX;
    private double _grabY;

    /// <summary>
    /// How far the frame with the handles lies outside the shape. On top of a thin outline it would hide it, and a red
    /// rectangle would look blue until it is finished.
    /// </summary>
    private double FrameMargin => _outlineReach > 0 ? _outlineReach + 4 / _lastZoom : 0;

    private double FrameWidth => _w + 2 * FrameMargin;
    private double FrameHeight => _h + 2 * FrameMargin;

    public double AngleDegrees => _angle * 180.0 / Math.PI;
    public Action? ShapeTransformChanged { get; set; }

    public override string Id => "shapes";
    public override string Name => "Shapes";
    public override string Shortcut => "O";
    public override string HelpText => "Drag to draw a shape. Drag shape to move, handles to resize/rotate, Enter to finish.";

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        _lastZoom = Math.Max(0.05, context.ViewZoom);
        if (Active && _hasShape && Before is not null)
        {
            double hitRadius = 11.0 / _lastZoom;
            var (rx, ry) = GetRotateHandleWorld();
            if (DistSq(pointer.X, pointer.Y, rx, ry) <= hitRadius * hitRadius)
            {
                _dragMode = DragMode.Rotate;
                _startAngle = _angle;
                return;
            }

            var (lx, ly) = WorldToLocal(pointer.X, pointer.Y);
            double slack = 6 / _lastZoom;
            bool inside = Math.Abs(lx) <= FrameWidth * 0.5 + slack && Math.Abs(ly) <= FrameHeight * 0.5 + slack;
            bool tinyShape = _w < hitRadius * 2.5 || _h < hitRadius * 2.5;
            bool nearHandle = HitTestResizeHandle(pointer.X, pointer.Y, hitRadius) >= 0;

            // A press inside the shape moves it, unless it lands on a resize handle. When the
            // shape is too small for its handles to be told apart from its middle, moving wins
            // so that a small shape can still be dragged somewhere else on the canvas.
            if (inside && (tinyShape || !nearHandle))
            {
                _dragMode = DragMode.Move;
                _dragAnchorX = pointer.X - _cx;
                _dragAnchorY = pointer.Y - _cy;
                return;
            }

            int hit = HitTestResizeHandle(pointer.X, pointer.Y, hitRadius);
            if (hit >= 0)
            {
                _dragMode = DragMode.Handle;
                _handleIndex = hit;
                _startW = _w;
                _startH = _h;
                _startAngle = _angle;
                var (hx, hy) = GetLocalHandle(hit, _w, _h);
                (_grabX, _grabY) = (lx - hx, ly - hy);
                var (oppX, oppY) = LocalToWorld(-hx, -hy);
                _dragAnchorX = oppX;
                _dragAnchorY = oppY;
                return;
            }

            Commit(context);
        }

        pointer = Snapped(context, pointer);
        base.Begin(context, pointer);
        Before = context.ActiveLayer.Surface.Clone();
        Dirty = RectI.Empty;
        PreviewDamage = RectI.Empty;
        AnyChange = false;
        _rightButton = pointer.Button == PointerButton.Right;
        PaintColor = _rightButton ? context.SecondaryColor : context.PrimaryColor;
        _cx = pointer.X;
        _cy = pointer.Y;
        _w = 0;
        _h = 0;
        _angle = 0;
        _dragAnchorX = pointer.X;
        _dragAnchorY = pointer.Y;
        _dragMode = DragMode.DrawNew;
        _hasShape = true;
        ShapeTransformChanged?.Invoke();
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (!Active || Before is null || _dragMode == DragMode.None) return;
        _lastZoom = Math.Max(0.05, context.ViewZoom);
        // The frame with the handles is a little larger than the shape; what has to lie on the line is the shape.
        if (_dragMode == DragMode.DrawNew) pointer = Snapped(context, pointer);
        else if (_dragMode == DragMode.Handle && _startAngle == 0) pointer = Snapped(context, pointer with { X = pointer.X - _grabX, Y = pointer.Y - _grabY });
        double grabX = _dragMode == DragMode.Handle && _startAngle == 0 ? 0 : _grabX, grabY = _dragMode == DragMode.Handle && _startAngle == 0 ? 0 : _grabY;

        switch (_dragMode)
        {
            case DragMode.DrawNew:
            {
                double x0 = _dragAnchorX, y0 = _dragAnchorY, x1 = pointer.X, y1 = pointer.Y;
                if (pointer.Shift)
                {
                    double size = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
                    x1 = x0 + Math.Sign(x1 - x0 == 0 ? 1 : x1 - x0) * size;
                    y1 = y0 + Math.Sign(y1 - y0 == 0 ? 1 : y1 - y0) * size;
                }
                if (pointer.Alt)
                {
                    x0 -= x1 - x0;
                    y0 -= y1 - y0;
                }
                _cx = (x0 + x1) * 0.5;
                _cy = (y0 + y1) * 0.5;
                _w = Math.Abs(x1 - x0);
                _h = Math.Abs(y1 - y0);
                break;
            }
            case DragMode.Move:
                _cx = pointer.X - _dragAnchorX;
                _cy = pointer.Y - _dragAnchorY;
                if (context.SnapLines?.Invoke() is { } lines)
                {
                    double cos = Math.Abs(Math.Cos(_angle)), sin = Math.Abs(Math.Sin(_angle));
                    double halfW = (_w * cos + _h * sin) / 2, halfH = (_w * sin + _h * cos) / 2;
                    var (dx, dy) = lines.Box(_cx - halfW, _cy - halfH, _cx + halfW, _cy + halfH);
                    _cx += dx;
                    _cy += dy;
                }
                break;
            case DragMode.Rotate:
            {
                double raw = Math.Atan2(pointer.Y - _cy, pointer.X - _cx) + Math.PI * 0.5;
                if (pointer.Shift)
                {
                    raw = Math.Round(raw / (Math.PI / 12)) * (Math.PI / 12);
                }
                _angle = raw;
                ShapeTransformChanged?.Invoke();
                break;
            }
            case DragMode.Handle:
            {
                double cos = Math.Cos(_startAngle), sin = Math.Sin(_startAngle);
                double px = (pointer.X - _dragAnchorX) * cos + (pointer.Y - _dragAnchorY) * sin - grabX;
                double py = -(pointer.X - _dragAnchorX) * sin + (pointer.Y - _dragAnchorY) * cos - grabY;
                bool resizesX = _handleIndex is 0 or 2 or 3 or 4 or 6 or 7;
                bool resizesY = _handleIndex is 0 or 1 or 2 or 4 or 5 or 6;
                double dxLocal = resizesX ? px : 0;
                double dyLocal = resizesY ? py : 0;
                if (pointer.Shift && resizesX && resizesY && _startW > 0 && _startH > 0)
                {
                    double aspect = _startW / _startH;
                    if (Math.Abs(dxLocal) / _startW > Math.Abs(dyLocal) / _startH)
                        dyLocal = Math.Sign(dyLocal == 0 ? 1 : dyLocal) * Math.Abs(dxLocal) / aspect;
                    else
                        dxLocal = Math.Sign(dxLocal == 0 ? 1 : dxLocal) * Math.Abs(dyLocal) * aspect;
                }
                if (resizesX && Math.Abs(dxLocal) < 2) dxLocal = Math.Sign(dxLocal == 0 ? 1 : dxLocal) * 2;
                if (resizesY && Math.Abs(dyLocal) < 2) dyLocal = Math.Sign(dyLocal == 0 ? 1 : dyLocal) * 2;
                _w = resizesX ? Math.Abs(dxLocal) : _startW;
                _h = resizesY ? Math.Abs(dyLocal) : _startH;
                _cx = _dragAnchorX + 0.5 * (dxLocal * cos - dyLocal * sin);
                _cy = _dragAnchorY + 0.5 * (dxLocal * sin + dyLocal * cos);
                break;
            }
        }

        RedrawPreview(context);
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        if (!Active || Before is null) return;
        if (_dragMode == DragMode.DrawNew && (_w < 1 || _h < 1))
        {
            Cancel(context);
            return;
        }
        _dragMode = DragMode.None;
        _handleIndex = -1;
        RedrawPreview(context);
    }

    public void UpdateColors(ToolContext context)
    {
        if (!Active || Before is null || !_hasShape) return;
        PaintColor = _rightButton ? context.SecondaryColor : context.PrimaryColor;
        RedrawPreview(context);
    }

    public void UpdateOptions(ToolContext context)
    {
        if (!Active || Before is null || !_hasShape) return;
        RedrawPreview(context);
    }

    public void SetAngleDegrees(ToolContext context, double degrees)
    {
        _angle = degrees * Math.PI / 180.0;
        if (Active && Before is not null && _hasShape) RedrawPreview(context);
    }

    public void Commit(ToolContext context)
    {
        if (!Active || Before is null) return;
        if (_w < 1 || _h < 1)
        {
            Cancel(context);
            return;
        }
        RedrawPreview(context);
        CommitStroke(context);
        PreviewDamage = RectI.Empty;
        Active = false;
        _hasShape = false;
        _angle = 0;
        _dragMode = DragMode.None;
        _handleIndex = -1;
        Before = null;
        AnyChange = false;
        ShapeTransformChanged?.Invoke();
        context.InvalidateAll();
    }

    public override void Cancel(ToolContext context)
    {
        if (Before is not null)
        {
            context.ActiveLayer.Surface.CopyPixelsFrom(Before);
        }
        base.Cancel(context);
        Before = null;
        AnyChange = false;
        _hasShape = false;
        _angle = 0;
        _dragMode = DragMode.None;
        _handleIndex = -1;
        ShapeTransformChanged?.Invoke();
        context.InvalidateAll();
    }

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (!Active || !_hasShape || _w < 1 || _h < 1) return;
        double w = FrameWidth, h = FrameHeight;
        var tl = LocalToWorld(-w * 0.5, -h * 0.5);
        var tr = LocalToWorld(w * 0.5, -h * 0.5);
        var br = LocalToWorld(w * 0.5, h * 0.5);
        var bl = LocalToWorld(-w * 0.5, h * 0.5);
        overlay.Lines.Add((tl.X, tl.Y, tr.X, tr.Y));
        overlay.Lines.Add((tr.X, tr.Y, br.X, br.Y));
        overlay.Lines.Add((br.X, br.Y, bl.X, bl.Y));
        overlay.Lines.Add((bl.X, bl.Y, tl.X, tl.Y));

        for (int i = 0; i < 8; i++)
        {
            var (lx, ly) = GetLocalHandle(i, w, h);
            var (wx, wy) = LocalToWorld(lx, ly);
            overlay.Points.Add((wx, wy));
        }

        var topMid = LocalToWorld(0, -h * 0.5);
        var rot = GetRotateHandleWorld();
        overlay.Lines.Add((topMid.X, topMid.Y, rot.X, rot.Y));
        overlay.Points.Add((rot.X, rot.Y));
    }

    private RectI _geometryBounds;

    private void RedrawPreview(ToolContext context)
    {
        if (Before is null || _w < 1 || _h < 1) return;
        var previous = RestorePreview(context);
        Render(context);
        PublishPreview(context, previous, _geometryBounds);
    }

    private void Render(ToolContext context)
    {
        int bw = Math.Max(1, (int)Math.Round(_w));
        int bh = Math.Max(1, (int)Math.Round(_h));
        var localRect = new RectI(0, 0, bw, bh);
        var poly = ShapeRenderer.BuildShape(context.Options.ShapeKind, localRect, context.Options.ShapeCornerRadius);
        double halfW = bw * 0.5, halfH = bh * 0.5;
        double cos = Math.Cos(_angle), sin = Math.Sin(_angle);
        for (int i = 0; i < poly.Count; i++)
        {
            double lx = poly[i].X - halfW;
            double ly = poly[i].Y - halfH;
            poly[i] = new Vector2((float)(_cx + lx * cos - ly * sin), (float)(_cy + lx * sin + ly * cos));
        }

        var clip = context.Document.Selection.IsEmpty ? null : context.Document.Selection;
        var strokeColor = _rightButton ? context.SecondaryColor : context.PrimaryColor;
        var fillColor = context.Options.ShapeDrawType == ShapeDrawType.Both
            ? (_rightButton ? context.PrimaryColor : context.SecondaryColor)
            : strokeColor;
        PaintColor = strokeColor;
        _geometryBounds = PolygonBounds(poly, context.ActiveLayer.Surface.Bounds)
            .Inflate((int)Math.Ceiling(Math.Max(1, context.Options.PenWidth)) + 2);

        _outlineReach = context.Options.ShapeDrawType is ShapeDrawType.Outline or ShapeDrawType.Both ? Math.Max(1, context.Options.PenWidth) * 0.5 : 0;

        var bounds = RectI.Empty;
        if (context.Options.ShapeDrawType is ShapeDrawType.Interior or ShapeDrawType.Both)
        {
            ShapeRenderer.Fill(context.ActiveLayer.Surface, poly, fillColor, context.Options.ShapeBlendMode, context.Options.ShapeOpacity,
                context.Options.Antialiasing, clip);
            bounds = bounds.Union(PolygonBounds(poly, context.ActiveLayer.Surface.Bounds));
        }
        if (context.Options.ShapeDrawType is ShapeDrawType.Outline or ShapeDrawType.Both)
        {
            bounds = bounds.Union(ShapeRenderer.Outline(context.ActiveLayer.Surface, poly, Math.Max(1, context.Options.PenWidth), strokeColor,
                context.Options.ShapeBlendMode, context.Options.ShapeOpacity, context.Options.Antialiasing, clip, context.Options.DashStyle,
                context.Options.StartCap, context.Options.EndCap));
        }
        Dirty = Dirty.Union(bounds);
        AnyChange = !Dirty.IsEmpty;
    }

    private static RectI PolygonBounds(IReadOnlyList<Vector2> poly, RectI surfaceBounds)
    {
        if (poly.Count == 0) return RectI.Empty;
        float minX = poly[0].X, maxX = poly[0].X, minY = poly[0].Y, maxY = poly[0].Y;
        for (int i = 1; i < poly.Count; i++)
        {
            if (poly[i].X < minX) minX = poly[i].X;
            if (poly[i].X > maxX) maxX = poly[i].X;
            if (poly[i].Y < minY) minY = poly[i].Y;
            if (poly[i].Y > maxY) maxY = poly[i].Y;
        }
        return RectI.FromLtrb((int)Math.Floor(minX) - 1, (int)Math.Floor(minY) - 1,
            (int)Math.Ceiling(maxX) + 2, (int)Math.Ceiling(maxY) + 2).Intersect(surfaceBounds);
    }

    private (double X, double Y) GetRotateHandleWorld()
    {
        double stem = 22.0 / Math.Max(0.1, _lastZoom);
        return LocalToWorld(0, -FrameHeight * 0.5 - stem);
    }

    private int HitTestResizeHandle(double x, double y, double radius)
    {
        double bestSq = radius * radius;
        int best = -1;
        for (int i = 0; i < 8; i++)
        {
            var (lx, ly) = GetLocalHandle(i, FrameWidth, FrameHeight);
            var (wx, wy) = LocalToWorld(lx, ly);
            double dSq = DistSq(x, y, wx, wy);
            if (dSq <= bestSq)
            {
                bestSq = dSq;
                best = i;
            }
        }
        return best;
    }

    private static (double X, double Y) GetLocalHandle(int index, double w, double h) => index switch
    {
        0 => (-w * 0.5, -h * 0.5),
        1 => (0, -h * 0.5),
        2 => (w * 0.5, -h * 0.5),
        3 => (w * 0.5, 0),
        4 => (w * 0.5, h * 0.5),
        5 => (0, h * 0.5),
        6 => (-w * 0.5, h * 0.5),
        _ => (-w * 0.5, 0),
    };

    private (double X, double Y) LocalToWorld(double lx, double ly)
    {
        double cos = Math.Cos(_angle), sin = Math.Sin(_angle);
        return (_cx + lx * cos - ly * sin, _cy + lx * sin + ly * cos);
    }

    private (double X, double Y) WorldToLocal(double wx, double wy)
    {
        double cos = Math.Cos(_angle), sin = Math.Sin(_angle);
        double dx = wx - _cx, dy = wy - _cy;
        return (dx * cos + dy * sin, -dx * sin + dy * cos);
    }

    private static double DistSq(double x1, double y1, double x2, double y2)
        => (x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2);
}

public sealed class LineCurveTool : StrokeToolBase, IPendingCommitTool, IZoomAwareTool
{
    public override bool CoalescesMoves => true;

    /// <summary>Drag index meaning "the rotate handle is being dragged" rather than a control nub.</summary>
    private const int RotateIndex = 4;

    private readonly Vector2[] _pts = new Vector2[4];
    private readonly Vector2[] _rotateStartPts = new Vector2[4];
    private int _dragIndex = -1;
    private bool _hasCurve;
    private bool _editingNubs;
    private Vector2 _rotatePivot;
    private double _rotateStartPointerAngle;
    private double _rotateStartChordAngle;
    private double _lastZoom = 1.0;

    public void SetViewZoom(double zoom) => _lastZoom = Math.Max(0.05, zoom);


    public override string Id => "line-curve";
    public override string Name => "Line / Curve";
    public override string Shortcut => "O";
    public override string HelpText => "Drag to draw a line, drag the 4 nubs to bend it, drag the round handle to rotate (Shift snaps to 15°). Enter to finish.";

    /// <summary>Direction of the line from its start to its end, in degrees clockwise from the +X axis (0–360).</summary>
    public double AngleDegrees
    {
        get
        {
            var d = _pts[3] - _pts[0];
            if (d.LengthSquared() < 1e-6f) return 0;
            double deg = Math.Atan2(d.Y, d.X) * 180.0 / Math.PI;
            return ((deg % 360) + 360) % 360;
        }
    }

    /// <summary>Raised when the line is drawn, rotated, re-aimed by an end nub, committed or cancelled.</summary>
    public Action? CurveTransformChanged { get; set; }

    /// <summary>True when a line is being edited and can be rotated (its ends are apart).</summary>
    public bool CanRotate => Active && _hasCurve && Vector2.DistanceSquared(_pts[0], _pts[3]) >= 1f;

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        _lastZoom = Math.Max(0.05, context.ViewZoom);
        if (Active && _hasCurve && Before is not null)
        {
            double hitRadius = 11.0 / _lastZoom;
            int hit = HitTestNub(pointer.X, pointer.Y, hitRadius);
            if (hit >= 0)
            {
                _dragIndex = hit;
                _editingNubs = true;
                return;
            }
            if (HitTestRotateHandle(pointer.X, pointer.Y, hitRadius))
            {
                _dragIndex = RotateIndex;
                _editingNubs = true;
                _rotatePivot = GetPivot();
                Array.Copy(_pts, _rotateStartPts, 4);
                _rotateStartPointerAngle = Math.Atan2(pointer.Y - _rotatePivot.Y, pointer.X - _rotatePivot.X);
                _rotateStartChordAngle = AngleDegrees * Math.PI / 180.0;
                return;
            }
            Commit(context);
        }

        pointer = Snapped(context, pointer);
        base.Begin(context, pointer);
        Before = context.ActiveLayer.Surface.Clone();
        Dirty = RectI.Empty;
        PreviewDamage = RectI.Empty;
        AnyChange = false;
        PaintColor = pointer.Button == PointerButton.Right ? context.SecondaryColor : context.PrimaryColor;
        var p = new Vector2((float)pointer.X, (float)pointer.Y);
        _pts[0] = _pts[1] = _pts[2] = _pts[3] = p;
        _dragIndex = 3;
        _hasCurve = true;
        _editingNubs = false;
        RedrawCurve(context);
        CurveTransformChanged?.Invoke();
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (!Active || Before is null || _dragIndex < 0) return;

        _lastZoom = Math.Max(0.05, context.ViewZoom);
        if (_dragIndex != RotateIndex) pointer = Snapped(context, pointer);
        var target = new Vector2((float)pointer.X, (float)pointer.Y);
        if (_dragIndex == RotateIndex)
        {
            double delta = Math.Atan2(pointer.Y - _rotatePivot.Y, pointer.X - _rotatePivot.X) - _rotateStartPointerAngle;
            if (pointer.Shift)
            {
                // Snap the line's own direction, not the drag delta, so Shift lands on 0°, 15°, 30°…
                const double step = Math.PI / 12;
                double snapped = Math.Round((_rotateStartChordAngle + delta) / step) * step;
                delta = snapped - _rotateStartChordAngle;
            }
            RotatePoints(_rotateStartPts, _pts, _rotatePivot, delta);
            RedrawCurve(context);
            CurveTransformChanged?.Invoke();
            Last = pointer;
            return;
        }
        if (!_editingNubs && _dragIndex == 3)
        {
            if (pointer.Shift) target = SnapAngle(_pts[0], target);
            _pts[3] = target;
            _pts[1] = Vector2.Lerp(_pts[0], _pts[3], 1f / 3f);
            _pts[2] = Vector2.Lerp(_pts[0], _pts[3], 2f / 3f);
        }
        else
        {
            if (pointer.Shift && (_dragIndex == 0 || _dragIndex == 3))
            {
                var anchor = _dragIndex == 0 ? _pts[3] : _pts[0];
                target = SnapAngle(anchor, target);
            }
            _pts[_dragIndex] = target;
        }

        RedrawCurve(context);
        if (_dragIndex is 0 or 3) CurveTransformChanged?.Invoke();
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        if (!Active || Before is null) return;
        _dragIndex = -1;
        _editingNubs = true;
        // Stay active with 4 control nubs so the user can drag nubs to bend the line into a curve.
    }

    public void UpdateOptions(ToolContext context)
    {
        if (!Active || Before is null || !_hasCurve) return;
        RedrawCurve(context);
    }

    /// <summary>Turns the line about the middle of its two ends so that it points at <paramref name="degrees"/>.</summary>
    public void SetAngleDegrees(ToolContext context, double degrees)
    {
        if (!CanRotate || Before is null) return;
        double delta = (degrees - AngleDegrees) * Math.PI / 180.0;
        if (Math.Abs(delta) < 1e-9) return;
        Span<Vector2> start = stackalloc Vector2[4];
        _pts.AsSpan().CopyTo(start);
        RotatePoints(start, _pts, GetPivot(), delta);
        RedrawCurve(context);
    }

    public void UpdateColor(ToolContext context, ColorBgra color)
    {
        PaintColor = color;
        UpdateOptions(context);
    }

    public void Commit(ToolContext context)
    {
        if (!Active || Before is null) return;
        // RedrawCurve leaves AnyChange false when nothing was drawn; a committed line always is a change.
        AnyChange = AnyChange || !Dirty.IsEmpty;
        CommitStroke(context);
        PreviewDamage = RectI.Empty;
        Active = false;
        _hasCurve = false;
        _editingNubs = false;
        _dragIndex = -1;
        CurveTransformChanged?.Invoke();
        context.InvalidateAll();
    }

    public override void Cancel(ToolContext context)
    {
        if (Before is not null)
        {
            context.ActiveLayer.Surface.CopyPixelsFrom(Before);
        }
        base.Cancel(context);
        Before = null;
        AnyChange = false;
        _hasCurve = false;
        _editingNubs = false;
        _dragIndex = -1;
        CurveTransformChanged?.Invoke();
        context.InvalidateAll();
    }

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (!Active || !_hasCurve) return;
        foreach (var p in _pts)
        {
            overlay.Points.Add((p.X, p.Y));
        }
        if (CanRotate)
        {
            var pivot = GetPivot();
            var handle = GetRotateHandle();
            overlay.Lines.Add((pivot.X, pivot.Y, handle.X, handle.Y));
            overlay.Points.Add((handle.X, handle.Y));
        }
    }

    /// <summary>Whether a point lies on the rotate handle, for the canvas to pick a cursor.</summary>
    public bool IsOverRotateHandle(double x, double y, double zoom)
        => HitTestRotateHandle(x, y, 11.0 / Math.Max(0.05, zoom));

    private bool HitTestRotateHandle(double x, double y, double radius)
    {
        if (!CanRotate) return false;
        var h = GetRotateHandle();
        double dx = x - h.X, dy = y - h.Y;
        return dx * dx + dy * dy <= radius * radius;
    }

    /// <summary>Rotation centre: the middle of the line's two ends, so a straight line turns about its centre.</summary>
    private Vector2 GetPivot() => (_pts[0] + _pts[3]) * 0.5f;

    /// <summary>
    /// The rotate handle sits on the line's left-hand normal (above a left-to-right line), a fixed screen distance
    /// beyond whichever control point reaches furthest that way, so it never lands on the curve or a nub.
    /// </summary>
    private Vector2 GetRotateHandle()
    {
        var pivot = GetPivot();
        var dir = _pts[3] - _pts[0];
        float len = dir.Length();
        var normal = len < 1e-3f ? new Vector2(0, -1) : new Vector2(dir.Y, -dir.X) / len;
        float reach = 0;
        foreach (var p in _pts) reach = Math.Max(reach, Vector2.Dot(p - pivot, normal));
        float stem = (float)(26.0 / Math.Max(0.1, _lastZoom));
        return pivot + normal * (reach + stem);
    }

    private static void RotatePoints(ReadOnlySpan<Vector2> source, Span<Vector2> destination, Vector2 pivot, double radians)
    {
        float cos = (float)Math.Cos(radians), sin = (float)Math.Sin(radians);
        for (int i = 0; i < source.Length; i++)
        {
            var d = source[i] - pivot;
            destination[i] = new Vector2(pivot.X + d.X * cos - d.Y * sin, pivot.Y + d.X * sin + d.Y * cos);
        }
    }

    private int HitTestNub(double x, double y, double radius)
    {
        double r2 = radius * radius;
        int best = -1;
        double bestDist = r2;
        for (int i = 0; i < 4; i++)
        {
            double dx = x - _pts[i].X, dy = y - _pts[i].Y;
            double d2 = dx * dx + dy * dy;
            if (d2 <= bestDist)
            {
                bestDist = d2;
                best = i;
            }
        }
        return best;
    }

    private static Vector2 SnapAngle(Vector2 origin, Vector2 p)
    {
        double angle = Math.Round(Math.Atan2(p.Y - origin.Y, p.X - origin.X) / (Math.PI / 4)) * (Math.PI / 4);
        double len = Vector2.Distance(origin, p);
        return new Vector2((float)(origin.X + Math.Cos(angle) * len), (float)(origin.Y + Math.Sin(angle) * len));
    }

    private void RedrawCurve(ToolContext context)
    {
        var previous = RestorePreview(context);
        RenderCurve(context);
        float minX = _pts[0].X, maxX = minX, minY = _pts[0].Y, maxY = minY;
        foreach (var q in _pts)
        {
            minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X);
            minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y);
        }
        int pad = (int)Math.Ceiling(Math.Max(1, context.Options.PenWidth)) + 3;
        // A curve through four control points can overshoot their hull a little; pad generously.
        int overshoot = (int)Math.Ceiling(Math.Max(maxX - minX, maxY - minY) * 0.15);
        var hull = RectI.FromLtrb((int)Math.Floor(minX), (int)Math.Floor(minY), (int)Math.Ceiling(maxX) + 1, (int)Math.Ceiling(maxY) + 1)
            .Inflate(pad + overshoot);
        PublishPreview(context, previous, hull);
    }

    private void RenderCurve(ToolContext context)
    {
        var rect = ShapeRenderer.DrawCurve(context.ActiveLayer.Surface, _pts,
            Math.Max(1, context.Options.PenWidth), PaintColor, context.Options.ShapeBlendMode, context.Options.ShapeOpacity,
            context.Options.Antialiasing, context.Document.Selection.IsEmpty ? null : context.Document.Selection,
            context.Options.DashStyle, context.Options.StartCap, context.Options.EndCap, context.Options.CapSize / 100.0);
        Dirty = Dirty.Union(rect);
        AnyChange = true;
    }
}

public enum TextKeyAction
{
    Backspace,
    Delete,
    Left,
    Right,
    Up,
    Down,
    Home,
    End,
    NewLine,
}

/// <summary>
/// Interactive on-canvas text tool with live typing, caret navigation, font/style updates, and drag-to-reposition.
/// </summary>
public sealed class TextTool : StrokeToolBase, IPendingCommitTool, IZoomAwareTool
{
    public override bool CoalescesMoves => true;

    private double _anchorX;
    private double _anchorY;
    private int _caretIndex;
    private int _boxWidth = 24;
    private int _boxHeight = 40;
    private double _caretX = 4;
    private double _caretTop = 4;
    private double _caretBottom = 40;
    private bool _dragging;
    private double _dragOffsetX;
    private double _dragOffsetY;
    /// <summary>Rotation of the text block about its top-left anchor, in radians clockwise.</summary>
    private double _angle;
    private bool _rotating;
    private double _rotateStartPointerAngle;
    private double _rotateStartAngle;
    private double _rotatePivotX;
    private double _rotatePivotY;
    private double _lastZoom = 1.0;
    private bool _dragged;

    // The text layer that is being made or edited; null while typing onto the pixels of a layer.
    private Layer? _own;
    private bool _isNew;
    private int _returnTo; // the layer that was active before a new one was made
    private bool _returnToMask; // and whether its mask was being painted on

    public void SetViewZoom(double zoom) => _lastZoom = Math.Max(0.05, zoom);


    public override string Id => "text";
    public override string Name => "Text";
    public override string Shortcut => "T";
    public override string HelpText => "Click the canvas and type, or click a text to edit it. Drag to move, the round handle to rotate (Shift snaps to 15°), Ctrl+Enter to apply, Esc to cancel.";

    /// <summary>Rotation of the text in degrees clockwise (0–360).</summary>
    public double AngleDegrees => ((_angle * 180.0 / Math.PI % 360) + 360) % 360;

    /// <summary>Raised when the text is rotated, placed, committed or cancelled.</summary>
    public Action? TextTransformChanged { get; set; }

    /// <summary>Raised when an existing text was opened, whose font and style are now the current ones.</summary>
    public Action? StyleLoaded { get; set; }

    public bool CanRotate => Active && Before is not null;

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        _lastZoom = Math.Max(0.05, context.ViewZoom);
        _dragged = false;
        if (Active && Before is not null)
        {
            if (IsOverRotateHandle(pointer.X, pointer.Y, context.ViewZoom))
            {
                _rotating = true;
                (_rotatePivotX, _rotatePivotY) = LocalToWorld(BoxWidth * 0.5, BoxHeight * 0.5);
                _rotateStartPointerAngle = Math.Atan2(pointer.Y - _rotatePivotY, pointer.X - _rotatePivotX);
                _rotateStartAngle = _angle;
                return;
            }
            var (lx, ly) = WorldToLocal(pointer.X, pointer.Y);
            double slack = 10 / _lastZoom;
            bool insideBox = lx >= -slack && lx <= _boxWidth + slack && ly >= -slack && ly <= _boxHeight + slack;
            if (insideBox)
            {
                _dragging = true;
                _dragOffsetX = pointer.X - _anchorX;
                _dragOffsetY = pointer.Y - _anchorY;
                return;
            }
            Commit(context);
        }

        // Without layers of its own, text goes wherever painting goes: also onto a mask.
        bool ownLayer = context.Options.TextOwnLayer;
        bool onMask = !ownLayer && context.ActiveLayer != context.Document.ActiveLayer;
        if (!onMask && FindText(context, pointer.X, pointer.Y) is { } found)
        {
            Edit(context, found);
            return;
        }

        var sel = context.Document.Selection;
        int px = (int)Math.Floor(pointer.X), py = (int)Math.Floor(pointer.Y);
        if (!ownLayer && !sel.IsEmpty && (uint)px < (uint)sel.Width && (uint)py < (uint)sel.Height && sel[px, py] == 0)
            context.ReportStatus?.Invoke("Text is clipped to the selection and won't show outside it. Deselect (Ctrl+D) to type anywhere.");

        base.Begin(context, pointer);
        if (ownLayer)
        {
            var document = context.Document;
            _returnTo = document.ActiveLayerIndex;
            _returnToMask = document.ActiveLayer.EditMask;
            _own = new Layer(document.Width, document.Height, Name);
            _isNew = true;
            document.AddLayer(_own, _returnTo + 1);
            context.LayersChanged?.Invoke();
        }
        // The new layer is empty and goes away again when the text is cancelled, so there is nothing to remember.
        Before = ownLayer ? new Surface(1, 1) : context.ActiveLayer.Surface.Clone();
        Dirty = RectI.Empty;
        PreviewDamage = RectI.Empty;
        _anchorX = pointer.X;
        _anchorY = pointer.Y;
        _angle = 0;
        _caretIndex = context.Options.TextContent.Length;
        _dragging = true;
        _dragOffsetX = 0;
        _dragOffsetY = 0;
        PaintColor = pointer.Button == PointerButton.Right ? context.SecondaryColor : context.PrimaryColor;
        UpdateMetrics(context);
        RedrawText(context);
        TextTransformChanged?.Invoke();
    }

    /// <summary>The topmost visible text layer whose text lies under a point.</summary>
    private Layer? FindText(ToolContext context, double x, double y)
    {
        if (context.TextMeasurer is null) return null;
        for (int i = context.Document.LayerCount - 1; i >= 0; i--)
        {
            var layer = context.Document.Layers[i];
            if (!layer.IsShown || layer.Text is not { } text) continue;
            var size = context.TextMeasurer(new TextRenderRequest(text.Content, text.FontFamily, text.FontSize, text.Bold, text.Italic, text.Underline, text.Alignment, text.Rendering, text.Color), 0);
            var (sin, cos) = Math.SinCos(text.AngleDegrees * Math.PI / 180);
            double dx = x - text.X, dy = y - text.Y;
            double lx = dx * cos + dy * sin, ly = -dx * sin + dy * cos;
            if (lx >= 0 && ly >= 0 && lx <= size.Width && ly <= size.Height) return layer;
        }
        return null;
    }

    /// <summary>Open the text of a layer for editing again.</summary>
    public void Edit(ToolContext context, Layer layer)
    {
        if (layer.Text is not { } text) return;
        if (Active) Commit(context);
        var document = context.Document;
        for (int i = 0; i < document.LayerCount; i++)
            if (ReferenceEquals(document.Layers[i], layer)) document.ActiveLayerIndex = i;
        layer.EditMask = false;
        Active = true;
        _own = layer;
        _isNew = false;
        Before = layer.Surface.Clone();
        PreviewDamage = layer.Surface.Bounds;
        var o = context.Options;
        (o.TextContent, o.FontFamily, o.FontSize) = (text.Content, text.FontFamily, text.FontSize);
        (o.FontBold, o.FontItalic, o.FontUnderline) = (text.Bold, text.Italic, text.Underline);
        (o.TextAlignment, o.TextRendering) = (text.Alignment, text.Rendering);
        PaintColor = text.Color;
        (_anchorX, _anchorY, _angle) = (text.X, text.Y, text.AngleDegrees * Math.PI / 180);
        _caretIndex = text.Content.Length;
        _dragging = false;
        UpdateMetrics(context);
        RedrawText(context);
        context.LayersChanged?.Invoke();
        StyleLoaded?.Invoke();
        TextTransformChanged?.Invoke();
    }

    /// <summary>Put the caret at the character nearest to a point.</summary>
    private void PlaceCaret(ToolContext context, double x, double y)
    {
        if (context.TextMeasurer is null) return;
        const int MostCharacters = 2000;
        var request = MakeRequest(context);
        var (lx, ly) = WorldToLocal(x, y);
        double best = double.MaxValue;
        for (int i = 0; i <= Math.Min(request.Text.Length, MostCharacters); i++)
        {
            var m = context.TextMeasurer(request, i);
            // The right line first, then the nearest gap between two characters in it.
            double outside = Math.Max(0, Math.Max(m.CaretTop - ly, ly - m.CaretBottom));
            double distance = outside * 1000 + Math.Abs(m.CaretX - lx);
            if (distance >= best) continue;
            best = distance;
            _caretIndex = i;
        }
        UpdateMetrics(context);
    }

    private void RedrawText(ToolContext context)
    {
        RectI previous;
        if (_own is null) previous = RestorePreview(context);
        else
        {
            previous = PreviewDamage;
            _own.Surface.Fill(previous, ColorBgra.Transparent);
            Dirty = RectI.Empty;
            AnyChange = false;
        }
        if (!string.IsNullOrEmpty(context.Options.TextContent)) Render(context);
        if (_own is null) { PublishPreview(context, previous, RectI.Empty); return; }
        PreviewDamage = Dirty.Inflate(2).Intersect(_own.Surface.Bounds);
        context.Invalidate?.Invoke(previous.Union(PreviewDamage));
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (!Active || Before is null) return;
        _lastZoom = Math.Max(0.05, context.ViewZoom);
        _dragged = true;
        if (_rotating)
        {
            double target = _rotateStartAngle + Math.Atan2(pointer.Y - _rotatePivotY, pointer.X - _rotatePivotX) - _rotateStartPointerAngle;
            if (pointer.Shift)
            {
                const double step = Math.PI / 12;
                target = Math.Round(target / step) * step;
            }
            RotateAboutCentre(target);
            RedrawText(context);
            TextTransformChanged?.Invoke();
            Last = pointer;
            return;
        }
        if (!_dragging) return;
        _anchorX = pointer.X - _dragOffsetX;
        _anchorY = pointer.Y - _dragOffsetY;
        if (_angle == 0 && context.SnapLines?.Invoke() is { } lines)
        {
            var (dx, dy) = lines.Box(_anchorX, _anchorY, _anchorX + _boxWidth, _anchorY + _boxHeight);
            _anchorX += dx;
            _anchorY += dy;
        }
        RedrawText(context);
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        if (_dragging && !_dragged) PlaceCaret(context, pointer.X, pointer.Y);
        _dragging = false;
        _rotating = false;
        // Text stays editable on-canvas until Ctrl+Enter, clicking outside, or switching tools.
    }

    public void InsertText(ToolContext context, string text)
    {
        if (!Active || Before is null || string.IsNullOrEmpty(text)) return;
        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var sb = new System.Text.StringBuilder(normalized.Length);
        foreach (char ch in normalized)
        {
            if (ch == '\n' || !char.IsControl(ch)) sb.Append(ch);
        }
        if (sb.Length == 0) return;
        string current = context.Options.TextContent ?? string.Empty;
        _caretIndex = Math.Clamp(_caretIndex, 0, current.Length);
        context.Options.TextContent = current.Insert(_caretIndex, sb.ToString());
        _caretIndex += sb.Length;
        UpdateText(context);
    }

    public void HandleKey(ToolContext context, TextKeyAction action)
    {
        if (!Active || Before is null) return;
        string current = context.Options.TextContent ?? string.Empty;
        _caretIndex = Math.Clamp(_caretIndex, 0, current.Length);
        switch (action)
        {
            case TextKeyAction.NewLine:
                context.Options.TextContent = current.Insert(_caretIndex, "\n");
                _caretIndex++;
                break;
            case TextKeyAction.Backspace:
                if (_caretIndex <= 0) return;
                context.Options.TextContent = current.Remove(_caretIndex - 1, 1);
                _caretIndex--;
                break;
            case TextKeyAction.Delete:
                if (_caretIndex >= current.Length) return;
                context.Options.TextContent = current.Remove(_caretIndex, 1);
                break;
            case TextKeyAction.Left:
                _caretIndex = Math.Max(0, _caretIndex - 1);
                UpdateMetrics(context);
                return;
            case TextKeyAction.Right:
                _caretIndex = Math.Min(current.Length, _caretIndex + 1);
                UpdateMetrics(context);
                return;
            case TextKeyAction.Home:
            {
                int lineStart = current.LastIndexOf('\n', Math.Max(0, _caretIndex - 1));
                _caretIndex = lineStart < 0 ? 0 : lineStart + 1;
                UpdateMetrics(context);
                return;
            }
            case TextKeyAction.End:
            {
                int lineEnd = current.IndexOf('\n', _caretIndex);
                _caretIndex = lineEnd < 0 ? current.Length : lineEnd;
                UpdateMetrics(context);
                return;
            }
            case TextKeyAction.Up:
            case TextKeyAction.Down:
                MoveCaretVertical(current, action == TextKeyAction.Down ? 1 : -1);
                UpdateMetrics(context);
                return;
        }
        UpdateText(context);
    }

    private void MoveCaretVertical(string text, int delta)
    {
        int lineStart = _caretIndex == 0 ? 0 : text.LastIndexOf('\n', _caretIndex - 1) + 1;
        int col = _caretIndex - lineStart;
        if (delta < 0)
        {
            if (lineStart <= 0) { _caretIndex = 0; return; }
            int prevEnd = lineStart - 1;
            int prevStart = prevEnd == 0 ? 0 : text.LastIndexOf('\n', prevEnd - 1) + 1;
            _caretIndex = Math.Min(prevEnd, prevStart + col);
        }
        else
        {
            int nextBreak = text.IndexOf('\n', _caretIndex);
            if (nextBreak < 0) { _caretIndex = text.Length; return; }
            int nextStart = nextBreak + 1;
            int nextEnd = text.IndexOf('\n', nextStart);
            if (nextEnd < 0) nextEnd = text.Length;
            _caretIndex = Math.Min(nextEnd, nextStart + col);
        }
    }

    public void UpdateColor(ToolContext context, ColorBgra color)
    {
        PaintColor = color;
        if (Active) UpdateText(context);
    }

    /// <summary>Turns the text about the centre of its box to <paramref name="degrees"/> clockwise.</summary>
    public void SetAngleDegrees(ToolContext context, double degrees)
    {
        if (!CanRotate) return;
        double target = degrees * Math.PI / 180.0;
        if (Math.Abs(target - _angle) < 1e-9) return;
        RotateAboutCentre(target);
        RedrawText(context);
    }

    /// <summary>Whether a point lies on the rotate handle, for the canvas to pick a cursor.</summary>
    public bool IsOverRotateHandle(double x, double y, double zoom)
    {
        if (!CanRotate) return false;
        double r = 11.0 / Math.Max(0.05, zoom);
        var (hx, hy) = GetRotateHandleWorld();
        return (x - hx) * (x - hx) + (y - hy) * (y - hy) <= r * r;
    }

    private double BoxWidth => Math.Max(20, _boxWidth);
    private double BoxHeight => Math.Max(20, _boxHeight);

    /// <summary>
    /// The text is stored as a top-left anchor plus an angle, so typing grows it along its own baseline. Turning it
    /// keeps the box centre still: the anchor moves to where the rotated top-left corner lands.
    /// </summary>
    private void RotateAboutCentre(double newAngle)
    {
        var (cx, cy) = LocalToWorld(BoxWidth * 0.5, BoxHeight * 0.5);
        _angle = newAngle;
        double cos = Math.Cos(_angle), sin = Math.Sin(_angle);
        double hx = BoxWidth * 0.5, hy = BoxHeight * 0.5;
        _anchorX = cx - (hx * cos - hy * sin);
        _anchorY = cy - (hx * sin + hy * cos);
    }

    private (double X, double Y) GetRotateHandleWorld()
    {
        double stem = 26.0 / Math.Max(0.1, _lastZoom);
        return LocalToWorld(BoxWidth * 0.5, -stem);
    }

    private (double X, double Y) LocalToWorld(double lx, double ly)
    {
        double cos = Math.Cos(_angle), sin = Math.Sin(_angle);
        return (_anchorX + lx * cos - ly * sin, _anchorY + lx * sin + ly * cos);
    }

    private (double X, double Y) WorldToLocal(double wx, double wy)
    {
        double cos = Math.Cos(_angle), sin = Math.Sin(_angle);
        double dx = wx - _anchorX, dy = wy - _anchorY;
        return (dx * cos + dy * sin, -dx * sin + dy * cos);
    }

    /// <summary>Commit the current text block as one history step.</summary>
    public void Commit(ToolContext context)
    {
        if (!Active || Before is null) return;
        bool empty = string.IsNullOrEmpty(context.Options.TextContent);
        if (empty && (_own is null || _isNew))
        {
            Cancel(context);
            return;
        }
        if (_own is null) CommitStroke(context);
        else CommitLayer(context, _own, empty ? null : CurrentText(context));
        Finish(context);
    }

    private LayerText CurrentText(ToolContext context)
    {
        var o = context.Options;
        return new LayerText(o.TextContent, o.FontFamily, o.FontSize, o.FontBold, o.FontItalic, o.FontUnderline, o.TextAlignment, o.TextRendering,
            PaintColor, _anchorX, _anchorY, Math.Round(_angle * 180 / Math.PI, 6));
    }

    /// <summary>A text layer is called after its first words, until someone gives it another name.</summary>
    private static string NameFor(LayerText text)
    {
        string line = text.Content.Trim().Split('\n')[0].Trim();
        return line.Length == 0 ? "Text" : line.Length > 24 ? line[..23].TrimEnd() + "…" : line;
    }

    private void CommitLayer(ToolContext context, Layer layer, LayerText? text)
    {
        var document = context.Document;
        var old = layer.Text;
        string oldName = layer.Name, newName = text is not null && (old is null || oldName == NameFor(old)) ? NameFor(text) : oldName;
        if (_isNew)
        {
            int at = document.ActiveLayerIndex, returnTo = _returnTo;
            (layer.Text, layer.Name) = (text, newName);
            context.History.Push(new DelegateHistoryCommand(Name,
                () => { document.RemoveLayer(at); document.ActiveLayerIndex = returnTo; },
                () => document.AddLayer(layer, at),
                layer.Surface.PixelCount * 4L));
        }
        else if (text == old)
        {
            layer.Surface.CopyPixelsFrom(Before!); // looked at, not changed
            return;
        }
        else
        {
            var pixels = new LayerSnapshotCommand(Name, layer, Before!);
            Before = null; // owned by the command now
            pixels.Commit();
            (layer.Text, layer.Name) = (text, newName);
            context.History.Push(new DelegateHistoryCommand(Name,
                () => { pixels.Undo(); (layer.Text, layer.Name) = (old, oldName); },
                () => { pixels.Redo(); (layer.Text, layer.Name) = (text, newName); },
                pixels.EstimatedBytes));
        }
        context.Changed?.Invoke(document.EditTarget.Surface.Bounds);
        context.LayersChanged?.Invoke();
    }

    private void Finish(ToolContext context)
    {
        Before?.Dispose();
        Before = null;
        _own = null;
        _isNew = false;
        Active = false;
        AnyChange = false;
        PreviewDamage = RectI.Empty;
        context.Options.TextContent = string.Empty;
        _caretIndex = 0;
        _dragging = false;
        _rotating = false;
        _angle = 0;
        TextTransformChanged?.Invoke();
        context.InvalidateAll();
    }

    public override void Cancel(ToolContext context)
    {
        if (Before is not null)
        {
            if (_own is not null && _isNew)
            {
                context.Document.RemoveLayer(context.Document.ActiveLayerIndex).Dispose();
                context.Document.ActiveLayerIndex = _returnTo;
                context.Document.ActiveLayer.EditMask = _returnToMask;
            }
            else context.ActiveLayer.Surface.CopyPixelsFrom(Before);
        }
        bool layers = _own is not null;
        Dirty = RectI.Empty;
        Finish(context);
        if (layers) context.LayersChanged?.Invoke();
    }

    /// <summary>Re-render while the user edits the text or options.</summary>
    public void UpdateText(ToolContext context)
    {
        if (!Active || Before is null) return;
        _caretIndex = Math.Clamp(_caretIndex, 0, (context.Options.TextContent ?? string.Empty).Length);
        UpdateMetrics(context);
        RedrawText(context);
    }

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (!Active) return;
        double w = BoxWidth, h = BoxHeight;
        var tl = LocalToWorld(0, 0);
        var tr = LocalToWorld(w, 0);
        var br = LocalToWorld(w, h);
        var bl = LocalToWorld(0, h);
        overlay.BoxLines.Add((tl.X, tl.Y, tr.X, tr.Y));
        overlay.BoxLines.Add((tr.X, tr.Y, br.X, br.Y));
        overlay.BoxLines.Add((br.X, br.Y, bl.X, bl.Y));
        overlay.BoxLines.Add((bl.X, bl.Y, tl.X, tl.Y));
        overlay.Points.Add((tl.X, tl.Y));
        var topMid = LocalToWorld(w * 0.5, 0);
        var handle = GetRotateHandleWorld();
        overlay.BoxLines.Add((topMid.X, topMid.Y, handle.X, handle.Y));
        overlay.Points.Add((handle.X, handle.Y));
        var c0 = LocalToWorld(_caretX, _caretTop);
        var c1 = LocalToWorld(_caretX, _caretBottom);
        overlay.Lines.Add((c0.X, c0.Y, c1.X, c1.Y));
    }

    private TextRenderRequest MakeRequest(ToolContext context) => new(
        context.Options.TextContent ?? string.Empty,
        context.Options.FontFamily,
        context.Options.FontSize,
        context.Options.FontBold,
        context.Options.FontItalic,
        context.Options.FontUnderline,
        context.Options.TextAlignment,
        context.Options.TextRendering,
        PaintColor);

    private void UpdateMetrics(ToolContext context)
    {
        var req = MakeRequest(context);
        if (context.TextMeasurer is not null)
        {
            var m = context.TextMeasurer(req, _caretIndex);
            _boxWidth = Math.Max(20, m.Width);
            _boxHeight = Math.Max((int)Math.Ceiling(req.FontSize * 1.35) + 8, m.Height);
            _caretX = m.CaretX;
            _caretTop = m.CaretTop;
            _caretBottom = m.CaretBottom;
        }
        else
        {
            _boxWidth = 24;
            _boxHeight = (int)Math.Ceiling(req.FontSize * 1.35) + 8;
            _caretX = 4;
            _caretTop = 4;
            _caretBottom = 4 + req.FontSize;
        }
    }

    private void Render(ToolContext context)
    {
        if (context.TextRasterizer is null) return;
        var req = MakeRequest(context);
        using var text = context.TextRasterizer(req);
        if (text.Width <= 0 || text.Height <= 0) return;
        // On its own layer the text is kept whole: a part cut off by a selection could not be edited later.
        var clip = _own is not null || context.Document.Selection.IsEmpty ? null : context.Document.Selection;
        if (Math.Abs(Math.Sin(_angle)) > 1e-6 || Math.Cos(_angle) < 0)
        {
            RenderRotated(context, text, clip);
            return;
        }
        int ox = (int)Math.Round(_anchorX), oy = (int)Math.Round(_anchorY);
        for (int y = 0; y < text.Height; y++)
        {
            int ty = oy + y;
            if ((uint)ty >= (uint)context.Document.Height) continue;
            for (int x = 0; x < text.Width; x++)
            {
                int tx = ox + x;
                if ((uint)tx >= (uint)context.Document.Width) continue;
                var c = text[x, y];
                if (c.A == 0) continue;
                byte cov = clip is null ? (byte)255 : clip[tx, ty];
                context.ActiveLayer.Surface[tx, ty] = BlendOps.BlendWithCoverage(context.ActiveLayer.Surface[tx, ty], c, LayerBlendMode.Normal, 255, cov);
            }
        }
        Dirty = Dirty.Union(new RectI(ox, oy, text.Width, text.Height));
        AnyChange = true;
    }

    /// <summary>
    /// Draws the rasterised text turned by <see cref="_angle"/> about the anchor: every destination pixel inside the
    /// turned rectangle samples the text bilinearly, weighting colour by alpha so edges stay clean.
    /// </summary>
    private void RenderRotated(ToolContext context, Surface text, SelectionMask? clip)
    {
        double cos = Math.Cos(_angle), sin = Math.Sin(_angle);
        int tw = text.Width, th = text.Height;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var (lx, ly) in new[] { (0.0, 0.0), (tw, 0.0), (tw, th), (0.0, (double)th) })
        {
            var (wx, wy) = LocalToWorld(lx, ly);
            minX = Math.Min(minX, wx); maxX = Math.Max(maxX, wx);
            minY = Math.Min(minY, wy); maxY = Math.Max(maxY, wy);
        }
        var area = RectI.FromLtrb((int)Math.Floor(minX) - 1, (int)Math.Floor(minY) - 1, (int)Math.Ceiling(maxX) + 1, (int)Math.Ceiling(maxY) + 1)
            .Intersect(context.ActiveLayer.Surface.Bounds);
        if (area.IsEmpty) return;
        var surface = context.ActiveLayer.Surface;
        for (int y = area.Y; y < area.Bottom; y++)
        {
            for (int x = area.X; x < area.Right; x++)
            {
                // Pixel centre into text space, then to the grid of text pixel centres.
                double dx = x + 0.5 - _anchorX, dy = y + 0.5 - _anchorY;
                double u = dx * cos + dy * sin - 0.5;
                double v = -dx * sin + dy * cos - 0.5;
                if (u <= -1 || v <= -1 || u >= tw || v >= th) continue;
                int x0 = (int)Math.Floor(u), y0 = (int)Math.Floor(v);
                double fx = u - x0, fy = v - y0;
                double a = 0, b = 0, g = 0, r = 0;
                Accumulate(text, x0, y0, (1 - fx) * (1 - fy), ref a, ref b, ref g, ref r);
                Accumulate(text, x0 + 1, y0, fx * (1 - fy), ref a, ref b, ref g, ref r);
                Accumulate(text, x0, y0 + 1, (1 - fx) * fy, ref a, ref b, ref g, ref r);
                Accumulate(text, x0 + 1, y0 + 1, fx * fy, ref a, ref b, ref g, ref r);
                if (a < 0.5) continue;
                var c = new ColorBgra((byte)Math.Round(b / a), (byte)Math.Round(g / a), (byte)Math.Round(r / a), (byte)Math.Clamp(Math.Round(a), 0, 255));
                byte cov = clip is null ? (byte)255 : clip[x, y];
                if (cov == 0) continue;
                surface[x, y] = BlendOps.BlendWithCoverage(surface[x, y], c, LayerBlendMode.Normal, 255, cov);
            }
        }
        Dirty = Dirty.Union(area);
        AnyChange = true;
    }

    private static void Accumulate(Surface s, int x, int y, double w, ref double a, ref double b, ref double g, ref double r)
    {
        if (w <= 0 || (uint)x >= (uint)s.Width || (uint)y >= (uint)s.Height) return;
        var c = s[x, y];
        if (c.A == 0) return;
        double wa = w * c.A;
        a += wa;
        b += wa * c.B;
        g += wa * c.G;
        r += wa * c.R;
    }
}

public sealed class ZoomTool : ToolBase
{
    public override string Id => "zoom";
    public override string Name => "Zoom";
    public override string Shortcut => "Z";
    public override string HelpText => "Left click to zoom in, right click to zoom out, middle click to slide.";

    public override void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
        context.RequestZoom?.Invoke(pointer.X, pointer.Y, pointer.Button == PointerButton.Right ? -1 : 1);
    }
}

public sealed class PanTool : ToolBase
{
    public override string Id => "pan";
    public override string Name => "Pan";
    public override string Shortcut => "H";
    public override string HelpText => "When zoomed in close, click and drag to navigate the image.";
}
