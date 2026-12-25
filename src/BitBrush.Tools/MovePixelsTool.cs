using BitBrush.Core;
using BitBrush.History;

namespace BitBrush.Tools;

/// <summary>A tool that keeps an edit open across several drags and must be committed explicitly.</summary>
public interface IPendingCommitTool
{
    void Commit(ToolContext context);
}

/// <summary>A tool whose overlay has parts of a fixed size on screen (handles), so it must know when the zoom changes.</summary>
public interface IZoomAwareTool
{
    void SetViewZoom(double zoom);
}

/// <summary>What the Move Pixels tool would do if a drag started at a given point (drives the hover cursor).</summary>
public enum MoveHandleKind
{
    None,
    Move,
    Rotate,
    ScaleNWSE,
    ScaleNESW,
    ScaleWE,
    ScaleNS,
}

/// <summary>
/// Move Selected Pixels as a floating transform: the selected pixels are lifted once and kept intact while they are
/// moved, scaled, rotated, skewed and distorted over any number of drags, so content dragged past the canvas edge is not lost. The
/// result is written into the layer as one history step on Enter, tool switch, or any document command. While a layer
/// folder is selected, all of its layers are moved instead.
/// </summary>
public sealed class MovePixelsTool : ToolBase, IPendingCommitTool
{
    private enum DragMode { None, Move, Scale, Rotate, Corner, Perspective, Edge, Skew }

    public override bool CoalescesMoves => true;
    public override string Id => "move-pixels";
    public override string Name => "Move Pixels";
    public override string Shortcut => "M";
    public override string HelpText =>
        "Drag to move. Drag a handle to resize (Shift keeps proportions), with Ctrl to distort or skew, drag outside to rotate (Shift snaps 15°). Enter to finish, Esc to cancel.";

    /// <summary>Commit at pointer release instead of floating (used by Move Selection's Ctrl+drag).</summary>
    public bool CommitOnRelease { get; init; }

    public bool IsFloating => _floating || _folder is not null;

    /// <summary>The floating pixels have been moved or transformed (or come from a paste), so committing changes the layer.</summary>
    public bool HasChanges => (_floating && _changed) || _folder is { Changed: true };

    /// <summary>The floating pixels are a paste or an imported image rather than lifted from the layer.</summary>
    public bool IsPaste => _floating && _pasted;

    private FolderMove? _folder;
    private int _folderDx, _folderDy; // how far the folder had been moved when the drag began
    private bool _folderDrag;

    private bool _floating;
    private bool _changed;
    private bool _pasted;
    private bool _hadSelection;
    private Layer? _layer;
    private Surface? _before;
    private Surface? _background;
    private Surface? _lifted;
    private byte[]? _liftedMask;
    private SelectionMask? _originalSelection;
    private RectI _lastDraw = RectI.Empty;

    // Transform: world = centre + R(angle) · (scaleX·lx, scaleY·ly) for local coordinates centred on the lifted image.
    private double _cx, _cy, _sx = 1, _sy = 1, _angle;
    private double _initCx, _initCy;
    // Once distorted, the corners (clockwise from the top left) say where the image goes instead.
    private (double X, double Y)[]? _quad;
    private (double X, double Y)[] _corners0 = Array.Empty<(double, double)>();

    private DragMode _drag;
    private int _hux, _huy;
    private double _cx0, _cy0, _sx0, _sy0, _a0;

    /// <summary>Float an external image (a paste) on the active layer at the given top-left position.</summary>
    public void BeginFloating(ToolContext context, Surface content, int x, int y)
    {
        if (_floating) Commit(context);
        Context = context;
        _layer = context.ActiveLayer;
        _before = _layer.Surface.Clone();
        _background = _layer.Surface.Clone();
        _lifted = content.Clone();
        // The selection follows the pasted image's own shape (its alpha), not its bounding rectangle.
        _liftedMask = new byte[content.Width * content.Height];
        var cp = content.Pixels;
        for (int i = 0; i < cp.Length; i++) _liftedMask[i] = cp[i].A;
        _originalSelection = new SelectionMask(context.Document.Width, context.Document.Height);
        _hadSelection = true;
        _pasted = true;
        InitTransform(x, y);
        _floating = true;
        _changed = true;
        Active = true;
        Render(context);
    }

    public override void Begin(ToolContext context, PointerInput pointer)
    {
        if (!_floating && StartFolder(context))
        {
            Context = context;
            Start = Last = pointer;
            (_folderDx, _folderDy, _folderDrag) = (_folder!.Dx, _folder.Dy, true);
            return;
        }
        if (!_floating && !Lift(context)) return;
        Context = context;
        Start = Last = pointer;
        Active = true;

        _cx0 = _cx; _cy0 = _cy; _sx0 = _sx; _sy0 = _sy; _a0 = _angle;
        var kind = HitTest(pointer.X, pointer.Y, context.ViewZoom, out _hux, out _huy);
        _corners0 = Corners();
        if (_quad is not null) (_cx0, _cy0) = (_corners0.Average(c => c.X), _corners0.Average(c => c.Y));
        _drag = pointer.Button == PointerButton.Right ? DragMode.Rotate : kind switch
        {
            MoveHandleKind.Move => DragMode.Move,
            MoveHandleKind.Rotate => DragMode.Rotate,
            MoveHandleKind.None => DragMode.None,
            _ => HandleMode(context, pointer, isCorner: _hux != 0 && _huy != 0),
        };
    }

    /// <summary>Take hold of the selected folder, if there is one.</summary>
    private bool StartFolder(ToolContext context)
    {
        if (_folder is null && context.Document.ActiveFolder is { } folder) _folder = new FolderMove(context.Document, folder);
        if (_folder is null) return false;
        return Active = true;
    }

    private void MoveFolder(ToolContext context, int dx, int dy)
    {
        var damage = _folder!.MoveTo(dx, dy);
        if (!damage.IsEmpty) context.Invalidate?.Invoke(damage);
    }

    private DragMode HandleMode(ToolContext context, PointerInput pointer, bool isCorner)
    {
        // Move Selection holds Ctrl already, to move pixels at all.
        bool ctrl = pointer.Ctrl && !CommitOnRelease;
        if (ctrl) return !isCorner ? DragMode.Skew : pointer.Shift ? DragMode.Perspective : DragMode.Corner;
        return context.Options.MoveHandles switch
        {
            MoveHandleAction.Skew when !isCorner => DragMode.Skew,
            MoveHandleAction.Perspective => isCorner ? DragMode.Perspective : DragMode.Skew,
            MoveHandleAction.Distort => isCorner ? DragMode.Corner : DragMode.Edge,
            // What has been distorted has no width and height of its own any more that could be changed.
            _ => _quad is null ? DragMode.Scale : isCorner ? DragMode.Corner : DragMode.Edge,
        };
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (_folder is not null)
        {
            if (!_folderDrag) return;
            double mx = _folderDx + Math.Round(pointer.X - Start.X), my = _folderDy + Math.Round(pointer.Y - Start.Y);
            var box = _folder.Bounds;
            if (!box.IsEmpty && context.SnapLines?.Invoke() is { } guides)
            {
                var (sx, sy) = guides.Box(box.X + mx, box.Y + my, box.Right + mx, box.Bottom + my);
                (mx, my) = (mx + sx, my + sy);
            }
            MoveFolder(context, (int)Math.Round(mx), (int)Math.Round(my));
            Last = pointer;
            return;
        }
        if (!_floating || _drag == DragMode.None || _lifted is null) return;
        switch (_drag)
        {
            case DragMode.Move:
            {
                double dx = pointer.X - Start.X, dy = pointer.Y - Start.Y;
                if (IsUnitTransform(_sx0, _sy0, _a0)) { dx = Math.Round(dx); dy = Math.Round(dy); }
                if (context.SnapLines?.Invoke() is { } lines)
                {
                    var (sx, sy) = lines.Box(_corners0.Min(c => c.X) + dx, _corners0.Min(c => c.Y) + dy, _corners0.Max(c => c.X) + dx, _corners0.Max(c => c.Y) + dy);
                    dx += sx;
                    dy += sy;
                    // Pixels that are only moved stay on the grid, even at a middle that lies between two of them.
                    if (IsUnitTransform(_sx0, _sy0, _a0) && _quad is null) { dx = Math.Round(dx); dy = Math.Round(dy); }
                }
                if (_quad is not null) _quad = _corners0.Select(c => (c.X + dx, c.Y + dy)).ToArray();
                _cx = _cx0 + dx;
                _cy = _cy0 + dy;
                break;
            }
            case DragMode.Rotate:
            {
                double a = Math.Atan2(pointer.Y - _cy0, pointer.X - _cx0) - Math.Atan2(Start.Y - _cy0, Start.X - _cx0);
                double angle = _quad is null ? _a0 + a : a;
                if (pointer.Shift)
                {
                    const double step = Math.PI / 12;
                    angle = Math.Round(angle / step) * step;
                }
                if (_quad is not null)
                {
                    var (sin, cos) = Math.SinCos(angle);
                    _quad = _corners0.Select(c => (_cx0 + (c.X - _cx0) * cos - (c.Y - _cy0) * sin, _cy0 + (c.X - _cx0) * sin + (c.Y - _cy0) * cos)).ToArray();
                    break;
                }
                _angle = NormalizeAngle(angle);
                break;
            }
            case DragMode.Scale:
                ApplyScale(Snapped(context, pointer));
                break;
            default:
                Distort(Snapped(context, pointer));
                break;
        }
        _changed = true;
        Render(context);
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        _folderDrag = false;
        if (_folder is not null)
        {
            if (CommitOnRelease) Commit(context);
            return;
        }
        if (!_floating) { Active = false; return; }
        _drag = DragMode.None;
        if (CommitOnRelease) Commit(context);
    }

    /// <summary>Move by whole pixels from the keyboard, lifting the selected pixels first if needed.</summary>
    public void Nudge(ToolContext context, int dx, int dy)
    {
        if (!_floating && StartFolder(context))
        {
            Context = context;
            MoveFolder(context, _folder!.Dx + dx, _folder.Dy + dy);
            return;
        }
        if (!_floating && !Lift(context)) return;
        Context = context;
        Active = true;
        _cx += dx;
        _cy += dy;
        if (_quad is not null) _quad = _quad.Select(c => (c.X + dx, c.Y + dy)).ToArray();
        _changed = true;
        Render(context);
    }

    public void Commit(ToolContext context)
    {
        if (_folder is { } folder)
        {
            bool changed = folder.Changed;
            folder.Finish(context, Name);
            LeaveFolder(context, changed);
            return;
        }
        if (!_floating || _layer is null || _before is null)
        {
            Active = false;
            return;
        }
        if (_changed)
        {
            var layer = _layer;
            var (oldText, newText) = (layer.Text, MovedText(layer.Text));
            var pixelCommand = new LayerSnapshotCommand(Name, layer, _before);
            pixelCommand.Commit();
            // Without a new text the command has decided: moving a selection over nothing leaves the text as it is.
            if (newText is not null) layer.Text = newText;
            // A finished paste leaves no selection behind: a stale outline would silently clip the next tool.
            if (_pasted && _originalSelection is not null) context.Document.SetSelection(_originalSelection);
            if (_hadSelection && _originalSelection is not null)
            {
                var beforeSel = _originalSelection;
                var afterSel = context.Document.Selection.Clone();
                context.History.Push(new DelegateHistoryCommand(
                    Name,
                    () => { pixelCommand.Undo(); context.Document.SetSelection(beforeSel); },
                    () => { pixelCommand.Redo(); context.Document.SetSelection(afterSel); },
                    pixelCommand.EstimatedBytes));
            }
            else if (newText is not null)
            {
                context.History.Push(new DelegateHistoryCommand(
                    Name,
                    () => { pixelCommand.Undo(); layer.Text = oldText; },
                    () => { pixelCommand.Redo(); layer.Text = newText; },
                    pixelCommand.EstimatedBytes));
            }
            else
            {
                context.History.Push(pixelCommand);
            }
            _before = null; // owned by the history command now
            context.Changed?.Invoke(RectI.Bounds(context.Document.Width, context.Document.Height));
        }
        Reset();
        context.InvalidateAll();
    }

    private void LeaveFolder(ToolContext context, bool changed)
    {
        _folder = null;
        _folderDrag = false;
        Active = false;
        if (changed) context.Changed?.Invoke(RectI.Bounds(context.Document.Width, context.Document.Height));
        if (changed) context.LayersChanged?.Invoke();
        context.InvalidateAll();
    }

    /// <summary>A text layer that was moved, turned or evenly resized as a whole is still the same text somewhere else.</summary>
    private LayerText? MovedText(LayerText? text)
    {
        if (text is null || _hadSelection || _pasted || _quad is not null || Math.Abs(_sx / _sy - 1) > 0.02) return null;
        var scaled = text.Scaled(_sx);
        double lx = scaled.X - _initCx * _sx, ly = scaled.Y - _initCy * _sy;
        var (sin, cos) = Math.SinCos(_angle);
        return scaled with
        {
            X = _cx + lx * cos - ly * sin,
            Y = _cy + lx * sin + ly * cos,
            AngleDegrees = Math.Round(text.AngleDegrees + _angle * 180 / Math.PI, 6),
        };
    }

    public override void Cancel(ToolContext context)
    {
        if (_folder is not null)
        {
            _folder.Restore();
            LeaveFolder(context, changed: false);
            return;
        }
        if (!_floating || _layer is null || _before is null)
        {
            Reset();
            return;
        }
        if (_pasted)
        {
            // Escape on a paste keeps the pasted image where it landed rather than discarding it.
            _cx = _initCx; _cy = _initCy; _sx = 1; _sy = 1; _angle = 0;
            _quad = null;
            Render(context);
            Commit(context);
            return;
        }
        _layer.Surface.CopyPixelsFrom(_before);
        if (_originalSelection is not null) context.Document.SetSelection(_originalSelection);
        Reset();
        context.InvalidateAll();
    }

    public override void DrawOverlay(ToolOverlay overlay)
    {
        if (_folder is not null)
        {
            var box = _folder.Bounds;
            if (box.IsEmpty) return;
            double l = box.X + _folder.Dx, t = box.Y + _folder.Dy, r = l + box.Width, b = t + box.Height;
            overlay.Lines.AddRange(new[] { (l, t, r, t), (r, t, r, b), (r, b, l, b), (l, b, l, t) });
            return;
        }
        if (!_floating || _lifted is null) return;
        var c = Corners();
        for (int i = 0; i < 4; i++)
        {
            var a = c[i];
            var b = c[(i + 1) % 4];
            overlay.Lines.Add((a.X, a.Y, b.X, b.Y));
        }
        foreach (var (ux, uy) in HandleSigns) overlay.Points.Add(HandleAt(ux, uy));
    }

    /// <summary>Classify a point for cursor feedback and drag start.</summary>
    public MoveHandleKind HitTest(double x, double y, double zoom) => HitTest(x, y, zoom, out _, out _);

    private MoveHandleKind HitTest(double x, double y, double zoom, out int ux, out int uy)
    {
        ux = uy = 0;
        if (_folder is not null) return MoveHandleKind.Move;
        if (_lifted is null) return MoveHandleKind.None;
        // Handle grab radius: 9 screen px, but never more than a quarter of the box so small boxes stay movable.
        double minSide = _quad is null ? Math.Min(_sx * _lifted.Width, _sy * _lifted.Height)
            : Enumerable.Range(0, 4).Min(i => Math.Sqrt(Math.Pow(_quad[i].X - _quad[(i + 1) % 4].X, 2) + Math.Pow(_quad[i].Y - _quad[(i + 1) % 4].Y, 2)));
        double r = Math.Min(9.0 / Math.Max(0.01, zoom), minSide / 4);
        double best = r * r;
        bool found = false;
        foreach (var (hx, hy) in HandleSigns)
        {
            var p = HandleAt(hx, hy);
            double d2 = (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y);
            if (d2 > best) continue;
            best = d2;
            ux = hx; uy = hy;
            found = true;
        }
        if (found) return HandleCursor(ux, uy);
        if (_quad is not null)
        {
            bool within = Enumerable.Range(0, 4).All(i => Cross(_quad[i], _quad[(i + 1) % 4], (x, y)) >= 0);
            return within ? MoveHandleKind.Move : MoveHandleKind.Rotate;
        }
        var (lx, ly) = ToLocalUnscaled(x, y);
        bool inside = Math.Abs(lx) <= _sx * _lifted.Width / 2.0 && Math.Abs(ly) <= _sy * _lifted.Height / 2.0;
        return inside ? MoveHandleKind.Move : MoveHandleKind.Rotate;
    }

    private MoveHandleKind HandleCursor(int hx, int hy)
    {
        // Rotate the handle's direction by the current angle and pick the nearest of the four resize cursors.
        double dir = Math.Atan2(hy, hx) + _angle;
        if (_quad is not null)
        {
            var at = HandleAt(hx, hy);
            dir = Math.Atan2(at.Y - _quad.Average(c => c.Y), at.X - _quad.Average(c => c.X));
        }
        double deg = (dir * 180 / Math.PI % 180 + 180) % 180;
        return deg switch
        {
            < 22.5 or >= 157.5 => MoveHandleKind.ScaleWE,
            < 67.5 => MoveHandleKind.ScaleNWSE,
            < 112.5 => MoveHandleKind.ScaleNS,
            _ => MoveHandleKind.ScaleNESW,
        };
    }

    private static readonly (int X, int Y)[] HandleSigns =
    {
        (-1, -1), (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0),
    };

    private bool Lift(ToolContext context)
    {
        var doc = context.Document;
        _layer = context.ActiveLayer;
        var surface = _layer.Surface;
        _before = surface.Clone();
        _originalSelection = doc.Selection.Clone();
        _hadSelection = !_originalSelection.IsEmpty;
        _pasted = false;

        RectI bounds = _hadSelection ? _originalSelection.GetBounds().Intersect(surface.Bounds) : surface.Bounds;
        if (bounds.IsEmpty)
        {
            _before.Dispose();
            _before = null;
            return false;
        }

        _background = surface.Clone();
        _lifted = new Surface(bounds.Width, bounds.Height);
        _liftedMask = new byte[bounds.Width * bounds.Height];
        var bg = _background.Pixels;
        var lp = _lifted.Pixels;
        int w = surface.Width;
        for (int y = 0; y < bounds.Height; y++)
        {
            int sy = bounds.Y + y;
            for (int x = 0; x < bounds.Width; x++)
            {
                int sx = bounds.X + x;
                byte cov = _hadSelection ? _originalSelection[sx, sy] : (byte)255;
                if (cov == 0) continue;
                int idx = sy * w + sx;
                var c = bg[idx];
                int li = y * bounds.Width + x;
                _liftedMask[li] = cov;
                lp[li] = cov == 255 ? c : c.WithAlpha((byte)(c.A * cov / 255));
                bg[idx] = cov == 255 ? ColorBgra.Transparent : c.WithAlpha((byte)(c.A * (255 - cov) / 255));
            }
        }
        InitTransform(bounds.X, bounds.Y);
        _lastDraw = bounds;
        _floating = true;
        _changed = false;
        return true;
    }

    private void InitTransform(int x, int y)
    {
        _cx = _initCx = x + _lifted!.Width / 2.0;
        _cy = _initCy = y + _lifted.Height / 2.0;
        _sx = _sy = 1;
        _angle = 0;
        _quad = null;
    }

    private static double Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    /// <summary>Drag a corner or an edge out of the rectangular shape.</summary>
    private void Distort(PointerInput pointer)
    {
        // The handle goes where the pointer goes: how far it was from its place when it was grabbed does not matter.
        double dx = pointer.X - Start.X, dy = pointer.Y - Start.Y;
        var quad = ((double X, double Y)[])_corners0.Clone();
        int Corner(int sx, int sy) => sy < 0 ? (sx < 0 ? 0 : 1) : (sx > 0 ? 2 : 3);
        void Shift(int corner, double x, double y) => quad[corner] = (quad[corner].X + x, quad[corner].Y + y);
        // The part of the movement that goes along a line between two corners.
        (double X, double Y) Along(int from, int to)
        {
            double ex = _corners0[to].X - _corners0[from].X, ey = _corners0[to].Y - _corners0[from].Y;
            double length = Math.Max(1e-9, ex * ex + ey * ey), part = (dx * ex + dy * ey) / length;
            return (ex * part, ey * part);
        }
        if (_drag is DragMode.Corner or DragMode.Perspective)
        {
            int corner = Corner(_hux, _huy);
            if (_drag == DragMode.Corner) Shift(corner, dx, dy);
            else
            {
                // The corner slides along one of its edges, and the other end of that edge does the opposite.
                int beside = Corner(-_hux, _huy), across = Corner(_hux, -_huy);
                var (h, v) = (Along(corner, beside), Along(corner, across));
                var (other, by) = h.X * h.X + h.Y * h.Y >= v.X * v.X + v.Y * v.Y ? (beside, h) : (across, v);
                Shift(corner, by.X, by.Y);
                Shift(other, -by.X, -by.Y);
            }
        }
        else
        {
            var (first, second) = _hux == 0 ? (Corner(-1, _huy), Corner(1, _huy)) : (Corner(_hux, -1), Corner(_hux, 1));
            if (_drag == DragMode.Skew) (dx, dy) = Along(first, second);
            Shift(first, dx, dy);
            Shift(second, dx, dy);
        }
        // Folded over itself the image could not be drawn; it stays at the last shape that can.
        for (int i = 0; i < 4; i++)
        {
            var (a, b, c) = (quad[i], quad[(i + 1) % 4], quad[(i + 2) % 4]);
            double sides = Math.Sqrt(((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)) * ((c.X - b.X) * (c.X - b.X) + (c.Y - b.Y) * (c.Y - b.Y)));
            if (Cross(a, b, c) < Math.Max(1, sides * 0.02)) return;
        }
        _quad = quad;
    }

    /// <summary>
    /// The transform from the canvas back into the lifted image, as the rows of a 3×3 matrix: (u, v, w) for a point
    /// (x, y, 1), with the image position at (u/w, v/w).
    /// </summary>
    private double[] InverseTransform()
    {
        double w = _lifted!.Width, h = _lifted.Height;
        if (_quad is null)
        {
            double cos = Math.Cos(_angle), sin = Math.Sin(_angle), isx = 1 / _sx, isy = 1 / _sy;
            return new[]
            {
                cos * isx, sin * isx, w / 2 - (_cx * cos + _cy * sin) * isx,
                -sin * isy, cos * isy, h / 2 - (-_cx * sin + _cy * cos) * isy,
                0, 0, 1,
            };
        }
        // Unit square to quadrilateral (Heckbert), then inverted by its adjugate and scaled to the image.
        var (p0, p1, p2, p3) = (_quad[0], _quad[1], _quad[2], _quad[3]);
        double dx1 = p1.X - p2.X, dx2 = p3.X - p2.X, dx3 = p0.X - p1.X + p2.X - p3.X;
        double dy1 = p1.Y - p2.Y, dy2 = p3.Y - p2.Y, dy3 = p0.Y - p1.Y + p2.Y - p3.Y;
        double det = dx1 * dy2 - dx2 * dy1;
        double g = (dx3 * dy2 - dx2 * dy3) / det, k = (dx1 * dy3 - dx3 * dy1) / det;
        double a = p1.X - p0.X + g * p1.X, b = p3.X - p0.X + k * p3.X, c = p0.X;
        double d = p1.Y - p0.Y + g * p1.Y, e = p3.Y - p0.Y + k * p3.Y, f = p0.Y;
        return new[]
        {
            (e - f * k) * w, (c * k - b) * w, (b * f - c * e) * w,
            (f * g - d) * h, (a - c * g) * h, (c * d - a * f) * h,
            d * k - e * g, b * g - a * k, a * e - b * d,
        };
    }

    /// <summary>How much smaller the image is drawn at its narrowest.</summary>
    private double SmallestScale()
    {
        if (_quad is null) return Math.Min(_sx, _sy);
        double Length(int a, int b) => Math.Sqrt(Math.Pow(_quad[a].X - _quad[b].X, 2) + Math.Pow(_quad[a].Y - _quad[b].Y, 2));
        return Math.Max(1e-3, Math.Min(Math.Min(Length(0, 1), Length(3, 2)) / _lifted!.Width, Math.Min(Length(0, 3), Length(1, 2)) / _lifted.Height));
    }

    private (double X, double Y) HandleAt(int hx, int hy)
    {
        if (_quad is null) return ToWorld(hx * _lifted!.Width / 2.0, hy * _lifted.Height / 2.0);
        // The corners on the side of the handle; one of them for a corner, two for an edge.
        double x = 0, y = 0;
        int n = 0;
        for (int i = 0; i < 4; i++)
        {
            int sx = i is 0 or 3 ? -1 : 1, sy = i < 2 ? -1 : 1;
            if ((hx != 0 && hx != sx) || (hy != 0 && hy != sy)) continue;
            x += _quad[i].X;
            y += _quad[i].Y;
            n++;
        }
        return (x / n, y / n);
    }

    private void ApplyScale(PointerInput pointer)
    {
        int w = _lifted!.Width, h = _lifted.Height;
        double cos = Math.Cos(_a0), sin = Math.Sin(_a0);
        double px = pointer.X - _cx0, py = pointer.Y - _cy0;
        double lx = px * cos + py * sin, ly = -px * sin + py * cos;
        double hx = _sx0 * w / 2.0, hy = _sy0 * h / 2.0;

        // The opposite handle stays fixed.
        double ax = -_hux * hx, ay = -_huy * hy;
        double newW = _hux != 0 ? Math.Max(1, (lx - ax) * _hux) : 2 * hx;
        double newH = _huy != 0 ? Math.Max(1, (ly - ay) * _huy) : 2 * hy;
        if (pointer.Shift && _hux != 0 && _huy != 0)
        {
            double k = Math.Max(newW / (2 * hx), newH / (2 * hy));
            newW = 2 * hx * k;
            newH = 2 * hy * k;
        }
        double clx = _hux != 0 ? ax + _hux * newW / 2 : 0;
        double cly = _huy != 0 ? ay + _huy * newH / 2 : 0;
        _sx = newW / w;
        _sy = newH / h;
        _angle = _a0;
        _cx = _cx0 + clx * cos - cly * sin;
        _cy = _cy0 + clx * sin + cly * cos;
    }

    private void Render(ToolContext context)
    {
        if (_layer is null || _background is null || _lifted is null || _liftedMask is null) return;
        var layer = _layer.Surface;
        int W = layer.Width, H = layer.Height;
        var quad = QuadBounds().Intersect(layer.Bounds);
        var dirty = quad.Union(_lastDraw).Intersect(layer.Bounds);
        layer.CopyPixelsFrom(_background, dirty);

        byte[]? selCov = _hadSelection ? new byte[W * H] : null;
        int lw = _lifted.Width, lh = _lifted.Height;
        var src = _lifted.Pixels;
        var mask = _liftedMask;
        var dst = layer.Pixels;

        if (_quad is null && IsUnitTransform(_sx, _sy, _angle))
        {
            int ox = (int)Math.Round(_cx - lw / 2.0), oy = (int)Math.Round(_cy - lh / 2.0);
            for (int y = quad.Y; y < quad.Bottom; y++)
            {
                int ly = y - oy;
                if ((uint)ly >= (uint)lh) continue;
                for (int x = quad.X; x < quad.Right; x++)
                {
                    int lx = x - ox;
                    if ((uint)lx >= (uint)lw) continue;
                    int li = ly * lw + lx;
                    if (mask[li] == 0) continue;
                    int di = y * W + x;
                    dst[di] = BlendOps.Blend(dst[di], src[li], LayerBlendMode.Normal);
                    if (selCov is not null) selCov[di] = mask[li];
                }
            }
        }
        else
        {
            bool nearest = context.Options.MoveInterpolation == MoveToolInterpolationMode.NearestNeighbor;
            // Supersample when shrinking so a large paste scaled down stays smooth instead of aliasing.
            int n = nearest ? 1 : Math.Clamp((int)Math.Ceiling(1 / SmallestScale()), 1, 4);
            var t = InverseTransform();
            Parallel.For(quad.Y, quad.Bottom, y =>
            {
                for (int x = quad.X; x < quad.Right; x++)
                {
                    double b = 0, g = 0, r = 0, a = 0, m = 0;
                    for (int sy = 0; sy < n; sy++)
                    {
                        double py = y + (sy + 0.5) / n;
                        for (int sx = 0; sx < n; sx++)
                        {
                            double px = x + (sx + 0.5) / n;
                            double w = t[6] * px + t[7] * py + t[8];
                            if (w <= 1e-12) continue; // behind the vanishing line
                            double u = (t[0] * px + t[1] * py + t[2]) / w;
                            double v = (t[3] * px + t[4] * py + t[5]) / w;
                            if (nearest) SampleNearest(src, mask, lw, lh, u, v, ref b, ref g, ref r, ref a, ref m);
                            else SampleBilinear(src, mask, lw, lh, u - 0.5, v - 0.5, ref b, ref g, ref r, ref a, ref m);
                        }
                    }
                    if (m <= 0) continue;
                    double inv = 1.0 / (n * n);
                    a *= inv; m *= inv;
                    int di = y * W + x;
                    if (a > 0.5)
                    {
                        var c = new ColorBgra(
                            (byte)Math.Clamp(b * inv / a * 255 + 0.5, 0, 255),
                            (byte)Math.Clamp(g * inv / a * 255 + 0.5, 0, 255),
                            (byte)Math.Clamp(r * inv / a * 255 + 0.5, 0, 255),
                            (byte)Math.Clamp(a + 0.5, 0, 255));
                        dst[di] = BlendOps.Blend(dst[di], c, LayerBlendMode.Normal);
                    }
                    if (selCov is not null) selCov[di] = (byte)Math.Clamp(m + 0.5, 0, 255);
                }
            });
        }

        if (selCov is not null) context.Document.SetSelection(new SelectionMask(W, H, selCov));
        context.Invalidate?.Invoke(dirty.IsEmpty ? layer.Bounds : dirty);
        _lastDraw = quad;
    }

    // Accumulates premultiplied colour (b, g, r scaled by alpha/255), alpha (0..255) and mask coverage (0..255).
    private static void SampleNearest(ColorBgra[] src, byte[] mask, int w, int h, double u, double v,
        ref double b, ref double g, ref double r, ref double a, ref double m)
    {
        int x = (int)Math.Floor(u), y = (int)Math.Floor(v);
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
        int i = y * w + x;
        var c = src[i];
        b += c.B * c.A / 255.0; g += c.G * c.A / 255.0; r += c.R * c.A / 255.0; a += c.A;
        m += mask[i];
    }

    private static void SampleBilinear(ColorBgra[] src, byte[] mask, int w, int h, double u, double v,
        ref double b, ref double g, ref double r, ref double a, ref double m)
    {
        int x0 = (int)Math.Floor(u), y0 = (int)Math.Floor(v);
        if (x0 < -1 || y0 < -1 || x0 >= w || y0 >= h) return;
        double fx = u - x0, fy = v - y0;
        for (int j = 0; j < 2; j++)
        {
            int y = y0 + j;
            if ((uint)y >= (uint)h) continue;
            double wy = j == 0 ? 1 - fy : fy;
            for (int k = 0; k < 2; k++)
            {
                int x = x0 + k;
                if ((uint)x >= (uint)w) continue;
                double wt = wy * (k == 0 ? 1 - fx : fx);
                if (wt <= 0) continue;
                int i = y * w + x;
                var c = src[i];
                double ca = c.A * wt;
                b += c.B * ca / 255.0; g += c.G * ca / 255.0; r += c.R * ca / 255.0; a += ca;
                m += mask[i] * wt;
            }
        }
    }

    private static bool IsUnitTransform(double sx, double sy, double angle)
        => Math.Abs(sx - 1) < 1e-9 && Math.Abs(sy - 1) < 1e-9 && Math.Abs(angle) < 1e-9;

    private static double NormalizeAngle(double a)
    {
        a %= 2 * Math.PI;
        if (a > Math.PI) a -= 2 * Math.PI;
        if (a < -Math.PI) a += 2 * Math.PI;
        return Math.Abs(a) < 1e-9 ? 0 : a;
    }

    private (double X, double Y) ToWorld(double lx, double ly)
    {
        double cos = Math.Cos(_angle), sin = Math.Sin(_angle);
        double x = lx * _sx, y = ly * _sy;
        return (_cx + x * cos - y * sin, _cy + x * sin + y * cos);
    }

    private (double X, double Y) ToLocalUnscaled(double wx, double wy)
    {
        double cos = Math.Cos(_angle), sin = Math.Sin(_angle);
        double dx = wx - _cx, dy = wy - _cy;
        return (dx * cos + dy * sin, -dx * sin + dy * cos);
    }

    private (double X, double Y)[] Corners()
    {
        if (_quad is not null) return ((double X, double Y)[])_quad.Clone();
        double hw = _lifted!.Width / 2.0, hh = _lifted.Height / 2.0;
        return new[] { ToWorld(-hw, -hh), ToWorld(hw, -hh), ToWorld(hw, hh), ToWorld(-hw, hh) };
    }

    private RectI QuadBounds()
    {
        var c = Corners();
        double minX = c.Min(p => p.X), minY = c.Min(p => p.Y), maxX = c.Max(p => p.X), maxY = c.Max(p => p.Y);
        return RectI.FromLtrb((int)Math.Floor(minX), (int)Math.Floor(minY), (int)Math.Ceiling(maxX), (int)Math.Ceiling(maxY));
    }

    private void Reset()
    {
        _before?.Dispose();
        _background?.Dispose();
        _lifted?.Dispose();
        _before = _background = _lifted = null;
        _liftedMask = null;
        _originalSelection = null;
        _layer = null;
        _floating = false;
        _changed = false;
        _pasted = false;
        _drag = DragMode.None;
        _quad = null;
        _lastDraw = RectI.Empty;
        Active = false;
    }
}
