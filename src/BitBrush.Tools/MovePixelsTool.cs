using BitBrush.Core;
using BitBrush.History;

namespace BitBrush.Tools;

/// <summary>A tool that keeps an edit open across several drags and must be committed explicitly.</summary>
public interface IPendingCommitTool
{
    void Commit(ToolContext context);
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
/// moved, scaled and rotated over any number of drags, so content dragged past the canvas edge is not lost. The
/// result is written into the layer as one history step on Enter, tool switch, or any document command.
/// </summary>
public sealed class MovePixelsTool : ToolBase, IPendingCommitTool
{
    private enum DragMode { None, Move, Scale, Rotate }

    public override bool CoalescesMoves => true;
    public override string Id => "move-pixels";
    public override string Name => "Move Pixels";
    public override string Shortcut => "M";
    public override string HelpText =>
        "Drag to move. Drag a handle to resize (Shift keeps proportions), drag outside to rotate (Shift snaps 15°). Enter to finish, Esc to cancel.";

    /// <summary>Commit at pointer release instead of floating (used by Move Selection's Ctrl+drag).</summary>
    public bool CommitOnRelease { get; init; }

    public bool IsFloating => _floating;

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
        if (!_floating && !Lift(context)) return;
        Context = context;
        Start = Last = pointer;
        Active = true;

        _cx0 = _cx; _cy0 = _cy; _sx0 = _sx; _sy0 = _sy; _a0 = _angle;
        var kind = HitTest(pointer.X, pointer.Y, context.ViewZoom, out _hux, out _huy);
        _drag = pointer.Button == PointerButton.Right ? DragMode.Rotate : kind switch
        {
            MoveHandleKind.Move => DragMode.Move,
            MoveHandleKind.Rotate => DragMode.Rotate,
            MoveHandleKind.None => DragMode.None,
            _ => DragMode.Scale,
        };
    }

    public override void Move(ToolContext context, PointerInput pointer)
    {
        if (!_floating || _drag == DragMode.None || _lifted is null) return;
        switch (_drag)
        {
            case DragMode.Move:
            {
                double dx = pointer.X - Start.X, dy = pointer.Y - Start.Y;
                if (IsUnitTransform(_sx0, _sy0, _a0)) { dx = Math.Round(dx); dy = Math.Round(dy); }
                _cx = _cx0 + dx;
                _cy = _cy0 + dy;
                break;
            }
            case DragMode.Rotate:
            {
                double a = Math.Atan2(pointer.Y - _cy0, pointer.X - _cx0) - Math.Atan2(Start.Y - _cy0, Start.X - _cx0);
                double angle = _a0 + a;
                if (pointer.Shift)
                {
                    const double step = Math.PI / 12;
                    angle = Math.Round(angle / step) * step;
                }
                _angle = NormalizeAngle(angle);
                break;
            }
            case DragMode.Scale:
                ApplyScale(pointer);
                break;
        }
        _changed = true;
        Render(context);
        Last = pointer;
    }

    public override void End(ToolContext context, PointerInput pointer)
    {
        if (!_floating) { Active = false; return; }
        _drag = DragMode.None;
        if (CommitOnRelease) Commit(context);
    }

    public void Commit(ToolContext context)
    {
        if (!_floating || _layer is null || _before is null)
        {
            Active = false;
            return;
        }
        if (_changed)
        {
            var pixelCommand = new LayerSnapshotCommand(Name, _layer, _before);
            pixelCommand.Commit();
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

    public override void Cancel(ToolContext context)
    {
        if (!_floating || _layer is null || _before is null)
        {
            Reset();
            return;
        }
        if (_pasted)
        {
            // Escape on a paste keeps the pasted image where it landed rather than discarding it.
            _cx = _initCx; _cy = _initCy; _sx = 1; _sy = 1; _angle = 0;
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
        if (!_floating || _lifted is null) return;
        var c = Corners();
        for (int i = 0; i < 4; i++)
        {
            var a = c[i];
            var b = c[(i + 1) % 4];
            overlay.Lines.Add((a.X, a.Y, b.X, b.Y));
        }
        foreach (var (ux, uy) in HandleSigns) overlay.Points.Add(ToWorld(ux * _lifted.Width / 2.0, uy * _lifted.Height / 2.0));
    }

    /// <summary>Classify a point for cursor feedback and drag start.</summary>
    public MoveHandleKind HitTest(double x, double y, double zoom) => HitTest(x, y, zoom, out _, out _);

    private MoveHandleKind HitTest(double x, double y, double zoom, out int ux, out int uy)
    {
        ux = uy = 0;
        if (_lifted is null) return MoveHandleKind.None;
        // Handle grab radius: 9 screen px, but never more than a quarter of the box so small boxes stay movable.
        double minSide = Math.Min(_sx * _lifted.Width, _sy * _lifted.Height);
        double r = Math.Min(9.0 / Math.Max(0.01, zoom), minSide / 4);
        double best = r * r;
        bool found = false;
        foreach (var (hx, hy) in HandleSigns)
        {
            var p = ToWorld(hx * _lifted.Width / 2.0, hy * _lifted.Height / 2.0);
            double d2 = (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y);
            if (d2 > best) continue;
            best = d2;
            ux = hx; uy = hy;
            found = true;
        }
        if (found) return HandleCursor(ux, uy);
        var (lx, ly) = ToLocalUnscaled(x, y);
        bool inside = Math.Abs(lx) <= _sx * _lifted.Width / 2.0 && Math.Abs(ly) <= _sy * _lifted.Height / 2.0;
        return inside ? MoveHandleKind.Move : MoveHandleKind.Rotate;
    }

    private MoveHandleKind HandleCursor(int hx, int hy)
    {
        // Rotate the handle's direction by the current angle and pick the nearest of the four resize cursors.
        double dir = Math.Atan2(hy, hx) + _angle;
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

        if (IsUnitTransform(_sx, _sy, _angle))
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
            double cos = Math.Cos(_angle), sin = Math.Sin(_angle);
            double isx = 1 / _sx, isy = 1 / _sy;
            // Supersample when shrinking so a large paste scaled down stays smooth instead of aliasing.
            int n = nearest ? 1 : Math.Clamp((int)Math.Ceiling(1 / Math.Min(_sx, _sy)), 1, 4);
            double cx = _cx, cy = _cy;
            Parallel.For(quad.Y, quad.Bottom, y =>
            {
                for (int x = quad.X; x < quad.Right; x++)
                {
                    double b = 0, g = 0, r = 0, a = 0, m = 0;
                    for (int sy = 0; sy < n; sy++)
                    {
                        double py = y + (sy + 0.5) / n - cy;
                        for (int sx = 0; sx < n; sx++)
                        {
                            double px = x + (sx + 0.5) / n - cx;
                            double u = (px * cos + py * sin) * isx + lw / 2.0;
                            double v = (-px * sin + py * cos) * isy + lh / 2.0;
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
        _lastDraw = RectI.Empty;
        Active = false;
    }
}
