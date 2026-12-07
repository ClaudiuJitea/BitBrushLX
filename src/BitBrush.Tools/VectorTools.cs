using System.Numerics;
using BitBrush.Core;
using BitBrush.History;

namespace BitBrush.Tools;

/// <summary>
/// Interactive vector shape tool supporting post-draw move, 8-handle resize, rotation handle,
/// and live color/option updates before committing on Enter, Apply, tool switch, or clicking outside.
/// </summary>
public sealed class ShapesTool : StrokeToolBase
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
            double hitRadius = Math.Max(8.0, 11.0 / Math.Max(0.05, _lastZoom));
            var (rx, ry) = GetRotateHandleWorld();
            if (DistSq(pointer.X, pointer.Y, rx, ry) <= hitRadius * hitRadius)
            {
                _dragMode = DragMode.Rotate;
                _startAngle = _angle;
                return;
            }

            var (lx, ly) = WorldToLocal(pointer.X, pointer.Y);
            bool inside = Math.Abs(lx) <= _w * 0.5 + 6 && Math.Abs(ly) <= _h * 0.5 + 6;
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
                var (oppX, oppY) = LocalToWorld(-hx, -hy);
                _dragAnchorX = oppX;
                _dragAnchorY = oppY;
                return;
            }

            Commit(context);
        }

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
                double px = (pointer.X - _dragAnchorX) * cos + (pointer.Y - _dragAnchorY) * sin;
                double py = -(pointer.X - _dragAnchorX) * sin + (pointer.Y - _dragAnchorY) * cos;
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
        var tl = LocalToWorld(-_w * 0.5, -_h * 0.5);
        var tr = LocalToWorld(_w * 0.5, -_h * 0.5);
        var br = LocalToWorld(_w * 0.5, _h * 0.5);
        var bl = LocalToWorld(-_w * 0.5, _h * 0.5);
        overlay.Lines.Add((tl.X, tl.Y, tr.X, tr.Y));
        overlay.Lines.Add((tr.X, tr.Y, br.X, br.Y));
        overlay.Lines.Add((br.X, br.Y, bl.X, bl.Y));
        overlay.Lines.Add((bl.X, bl.Y, tl.X, tl.Y));

        for (int i = 0; i < 8; i++)
        {
            var (lx, ly) = GetLocalHandle(i, _w, _h);
            var (wx, wy) = LocalToWorld(lx, ly);
            overlay.Points.Add((wx, wy));
        }

        var topMid = LocalToWorld(0, -_h * 0.5);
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

        var bounds = RectI.Empty;
        if (context.Options.ShapeDrawType is ShapeDrawType.Interior or ShapeDrawType.Both)
        {
            ShapeRenderer.Fill(context.ActiveLayer.Surface, poly, fillColor, context.Options.BlendMode, context.Options.Opacity,
                context.Options.Antialiasing, clip);
            bounds = bounds.Union(PolygonBounds(poly, context.ActiveLayer.Surface.Bounds));
        }
        if (context.Options.ShapeDrawType is ShapeDrawType.Outline or ShapeDrawType.Both)
        {
            bounds = bounds.Union(ShapeRenderer.Outline(context.ActiveLayer.Surface, poly, Math.Max(1, context.Options.PenWidth), strokeColor,
                context.Options.BlendMode, context.Options.Opacity, context.Options.Antialiasing, clip, context.Options.DashStyle,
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
        double stem = Math.Max(18.0, 22.0 / Math.Max(0.1, _lastZoom));
        return LocalToWorld(0, -_h * 0.5 - stem);
    }

    private int HitTestResizeHandle(double x, double y, double radius)
    {
        double bestSq = radius * radius;
        int best = -1;
        for (int i = 0; i < 8; i++)
        {
            var (lx, ly) = GetLocalHandle(i, _w, _h);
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

public sealed class LineCurveTool : StrokeToolBase
{
    public override bool CoalescesMoves => true;

    private readonly Vector2[] _pts = new Vector2[4];
    private int _dragIndex = -1;
    private bool _hasCurve;
    private bool _editingNubs;

    public override string Id => "line-curve";
    public override string Name => "Line / Curve";
    public override string Shortcut => "O";
    public override string HelpText => "Drag to draw a line, then drag any of the 4 control nubs to bend into a curve. Press Enter to finish.";

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        if (Active && _hasCurve && Before is not null)
        {
            double hitRadius = Math.Max(8.0, 11.0 / Math.Max(0.05, context.ViewZoom));
            int hit = HitTestNub(pointer.X, pointer.Y, hitRadius);
            if (hit >= 0)
            {
                _dragIndex = hit;
                _editingNubs = true;
                return;
            }
            Commit(context);
        }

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
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (!Active || Before is null || _dragIndex < 0) return;

        var target = new Vector2((float)pointer.X, (float)pointer.Y);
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
        context.InvalidateAll();
    }

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (!Active || !_hasCurve) return;
        foreach (var p in _pts)
        {
            overlay.Points.Add((p.X, p.Y));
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
            Math.Max(1, context.Options.PenWidth), PaintColor, context.Options.BlendMode, context.Options.Opacity,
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
public sealed class TextTool : StrokeToolBase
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

    public override string Id => "text";
    public override string Name => "Text";
    public override string Shortcut => "T";
    public override string HelpText => "Click the canvas and type. Drag text to move, Ctrl+Enter to apply, Esc to cancel.";

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        if (Active && Before is not null)
        {
            bool insideBox = pointer.X >= _anchorX - 10 && pointer.X <= _anchorX + _boxWidth + 10
                          && pointer.Y >= _anchorY - 10 && pointer.Y <= _anchorY + _boxHeight + 10;
            if (insideBox)
            {
                _dragging = true;
                _dragOffsetX = pointer.X - _anchorX;
                _dragOffsetY = pointer.Y - _anchorY;
                return;
            }
            if (!string.IsNullOrEmpty(context.Options.TextContent))
            {
                Commit(context);
            }
            else
            {
                Cancel(context);
            }
        }

        var sel = context.Document.Selection;
        int px = (int)Math.Floor(pointer.X), py = (int)Math.Floor(pointer.Y);
        if (!sel.IsEmpty && (uint)px < (uint)sel.Width && (uint)py < (uint)sel.Height && sel[px, py] == 0)
            context.ReportStatus?.Invoke("Text is clipped to the selection and won't show outside it. Deselect (Ctrl+D) to type anywhere.");

        base.Begin(context, pointer);
        Before = context.ActiveLayer.Surface.Clone();
        Dirty = RectI.Empty;
        PreviewDamage = RectI.Empty;
        _anchorX = pointer.X;
        _anchorY = pointer.Y;
        _caretIndex = context.Options.TextContent.Length;
        _dragging = true;
        _dragOffsetX = 0;
        _dragOffsetY = 0;
        PaintColor = pointer.Button == PointerButton.Right ? context.SecondaryColor : context.PrimaryColor;
        UpdateMetrics(context);
        RedrawText(context);
    }

    private void RedrawText(ToolContext context)
    {
        var previous = RestorePreview(context);
        if (!string.IsNullOrEmpty(context.Options.TextContent)) Render(context);
        PublishPreview(context, previous, RectI.Empty);
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (!Active || Before is null || !_dragging) return;
        _anchorX = pointer.X - _dragOffsetX;
        _anchorY = pointer.Y - _dragOffsetY;
        RedrawText(context);
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        _dragging = false;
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

    /// <summary>Commit the current text block as one history step.</summary>
    public void Commit(ToolContext context)
    {
        if (!Active || Before is null) return;
        if (string.IsNullOrEmpty(context.Options.TextContent))
        {
            Cancel(context);
            return;
        }
        CommitStroke(context);
        context.Options.TextContent = string.Empty;
        _caretIndex = 0;
        Active = false;
        Before = null;
        AnyChange = false;
        _dragging = false;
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
        context.Options.TextContent = string.Empty;
        _caretIndex = 0;
        _dragging = false;
        context.InvalidateAll();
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
        double w = Math.Max(20, _boxWidth);
        double h = Math.Max(20, _boxHeight);
        overlay.Rectangles.Add((_anchorX, _anchorY, _anchorX + w, _anchorY + h));
        overlay.Points.Add((_anchorX, _anchorY));
        overlay.Lines.Add((_anchorX + _caretX, _anchorY + _caretTop, _anchorX + _caretX, _anchorY + _caretBottom));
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
        int ox = (int)Math.Round(_anchorX), oy = (int)Math.Round(_anchorY);
        var clip = context.Document.Selection.IsEmpty ? null : context.Document.Selection;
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
                byte cov = c.A;
                if (clip is not null) cov = (byte)(cov * clip[tx, ty] / 255);
                context.ActiveLayer.Surface[tx, ty] = BlendOps.BlendWithCoverage(context.ActiveLayer.Surface[tx, ty], c, LayerBlendMode.Normal, 255, cov);
            }
        }
        Dirty = Dirty.Union(new RectI(ox, oy, text.Width, text.Height));
        AnyChange = true;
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
