using System.Runtime.CompilerServices;
using BitBrush.Core;

namespace BitBrush.Tools;

/// <summary>
/// Round brush with hardness and antialiasing. The brush tools expose Width, Hardness, Antialiasing,
/// BlendMode and Pressure; the coverage curve is our design (docs/design/decisions.md).
/// </summary>
public static class BrushEngine
{
    public static RectI Stroke(Surface target, double x0, double y0, double x1, double y1, double width, int hardness,
        bool antialias, ColorBgra color, LayerBlendMode mode, byte opacity, SelectionMask? clip, double pressure = 1.0)
    {
        double radius = Math.Max(0.5, width * 0.5 * Math.Clamp(pressure, 0.05, 1.0));
        double dx = x1 - x0, dy = y1 - y0;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        double spacing = Math.Max(0.35, radius * 0.25);
        int steps = Math.Max(1, (int)Math.Ceiling(distance / spacing));
        var bounds = RectI.Empty;
        for (int i = 0; i <= steps; i++)
        {
            double t = steps == 0 ? 0 : i / (double)steps;
            bounds = bounds.Union(Stamp(target, x0 + dx * t, y0 + dy * t, radius, hardness, antialias, color, mode, opacity, clip));
        }
        return bounds;
    }

    internal static RectI StampStroke(
        Surface target,
        Surface before,
        byte[] strokeCoverage,
        double x0, double y0, double x1, double y1,
        double width, int hardness, bool antialias,
        ColorBgra color, LayerBlendMode mode, byte opacity,
        SelectionMask? clip, double pressure = 1.0, bool includeStart = true)
    {
        return RunStrokeEnvelope(
            target, strokeCoverage, x0, y0, x1, y1, width, hardness, antialias, clip, pressure, includeStart,
            new PaintPixelOp(before.Pixels, color, mode, opacity));
    }

    internal static RectI EraseStroke(
        Surface target,
        Surface before,
        byte[] strokeCoverage,
        double x0, double y0, double x1, double y1,
        double width, int hardness, bool antialias, byte opacity,
        SelectionMask? clip, double pressure = 1.0, bool includeStart = true)
    {
        return RunStrokeEnvelope(
            target, strokeCoverage, x0, y0, x1, y1, width, hardness, antialias, clip, pressure, includeStart,
            new ErasePixelOp(before.Pixels, opacity));
    }

    public static RectI Stamp(Surface target, double cx, double cy, double radius, int hardness,
        bool antialias, ColorBgra color, LayerBlendMode mode, byte opacity, SelectionMask? clip)
    {
        var (outer, inner) = GetCoverageRadii(radius, hardness, antialias);
        int minX = Math.Max(0, (int)Math.Floor(cx - outer - 1));
        int maxX = Math.Min(target.Width - 1, (int)Math.Ceiling(cx + outer + 1));
        int minY = Math.Max(0, (int)Math.Floor(cy - outer - 1));
        int maxY = Math.Min(target.Height - 1, (int)Math.Ceiling(cy + outer + 1));
        if (maxX < minX || maxY < minY) return RectI.Empty;
        double outerSq = outer * outer;
        double innerSq = inner * inner;
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                byte coverage = ComputeBrushCoverage(x, y, cx, cy, outer, outerSq, inner, innerSq, antialias, clip);
                if (coverage == 0) continue;
                target[x, y] = BlendOps.BlendWithCoverage(target[x, y], color, mode, opacity, coverage);
            }
        }
        return RectI.FromLtrb(minX, minY, maxX + 1, maxY + 1);
    }

    /// <summary>Copy pixels from source at (x + offsetX, y + offsetY) onto target using brush coverage.</summary>
    public static RectI CloneStamp(Surface target, Surface source, double cx, double cy, int offsetX, int offsetY,
        double radius, int hardness, bool antialias, LayerBlendMode mode, byte opacity, SelectionMask? clip)
    {
        var (outer, inner) = GetCoverageRadii(radius, hardness, antialias);
        int minX = Math.Max(0, (int)Math.Floor(cx - outer - 1));
        int maxX = Math.Min(target.Width - 1, (int)Math.Ceiling(cx + outer + 1));
        int minY = Math.Max(0, (int)Math.Floor(cy - outer - 1));
        int maxY = Math.Min(target.Height - 1, (int)Math.Ceiling(cy + outer + 1));

        minX = Math.Max(minX, -offsetX);
        maxX = Math.Min(maxX, source.Width - 1 - offsetX);
        minY = Math.Max(minY, -offsetY);
        maxY = Math.Min(maxY, source.Height - 1 - offsetY);
        if (maxX < minX || maxY < minY) return RectI.Empty;

        double outerSq = outer * outer;
        double innerSq = inner * inner;
        var dstPixels = target.Pixels;
        var srcPixels = source.Pixels;
        int dstW = target.Width;
        int srcW = source.Width;
        for (int y = minY; y <= maxY; y++)
        {
            int dstRow = y * dstW;
            int srcRow = (y + offsetY) * srcW + offsetX;
            for (int x = minX; x <= maxX; x++)
            {
                byte coverage = ComputeBrushCoverage(x, y, cx, cy, outer, outerSq, inner, innerSq, antialias, clip);
                if (coverage == 0) continue;
                int dstIdx = dstRow + x;
                dstPixels[dstIdx] = BlendOps.BlendWithCoverage(dstPixels[dstIdx], srcPixels[srcRow + x], mode, opacity, coverage);
            }
        }
        return RectI.FromLtrb(minX, minY, maxX + 1, maxY + 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static (double Outer, double Inner) GetCoverageRadii(double radius, int hardness, bool antialias)
    {
        double h = Math.Clamp(hardness, 0, 100) / 100.0;
        if (!antialias)
        {
            return (radius, radius * h);
        }
        double outer = radius + 0.5;
        double inner = Math.Min(radius * h, Math.Max(0.0, radius - 0.5));
        return (outer, inner);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte ComputeBrushCoverage(int x, int y, double cx, double cy, double outer, double outerSq, double inner, double innerSq, bool antialias, SelectionMask? clip)
    {
        double cov;
        if (!antialias && outer <= 0.5)
        {
            if (x != (int)Math.Floor(cx) || y != (int)Math.Floor(cy)) return 0;
            cov = 1;
        }
        else
        {
            double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
            double distSq = dx * dx + dy * dy;
            if (distSq >= outerSq) return 0;
            if (distSq <= innerSq) cov = 1;
            else
            {
                double d = Math.Sqrt(distSq);
                cov = (outer - d) / Math.Max(1e-6, outer - inner);
            }
            if (!antialias) cov = cov >= 0.5 ? 1 : 0;
            if (cov <= 0) return 0;
        }
        if (clip is not null)
        {
            cov *= clip[x, y] / 255.0;
            if (cov <= 0) return 0;
        }
        return (byte)Math.Clamp((int)Math.Round(cov * 255), 0, 255);
    }

    private interface IStrokePixelOp
    {
        ColorBgra Apply(int index, byte coverage);
    }

    private readonly struct PaintPixelOp : IStrokePixelOp
    {
        private readonly ColorBgra[] _beforePixels;
        private readonly ColorBgra _color;
        private readonly LayerBlendMode _mode;
        private readonly byte _opacity;

        public PaintPixelOp(ColorBgra[] beforePixels, ColorBgra color, LayerBlendMode mode, byte opacity)
        {
            _beforePixels = beforePixels;
            _color = color;
            _mode = mode;
            _opacity = opacity;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ColorBgra Apply(int index, byte coverage)
            => BlendOps.BlendWithCoverage(_beforePixels[index], _color, _mode, _opacity, coverage);
    }

    private readonly struct ErasePixelOp : IStrokePixelOp
    {
        private readonly ColorBgra[] _beforePixels;
        private readonly byte _opacity;

        public ErasePixelOp(ColorBgra[] beforePixels, byte opacity)
        {
            _beforePixels = beforePixels;
            _opacity = opacity;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ColorBgra Apply(int index, byte coverage)
        {
            int factor = (int)Math.Round(255 * (1 - (coverage / 255.0) * (_opacity / 255.0)));
            var c = _beforePixels[index];
            return c.WithAlpha((byte)((c.A * factor + 127) / 255));
        }
    }

    private static RectI RunStrokeEnvelope<TOp>(
        Surface target,
        byte[] strokeCoverage,
        double x0, double y0, double x1, double y1,
        double width, int hardness, bool antialias,
        SelectionMask? clip, double pressure, bool includeStart,
        TOp op) where TOp : struct, IStrokePixelOp
    {
        double radius = Math.Max(0.5, width * 0.5 * Math.Clamp(pressure, 0.05, 1.0));
        var (outer, inner) = GetCoverageRadii(radius, hardness, antialias);
        double outerSq = outer * outer;
        double innerSq = inner * inner;
        double dx = x1 - x0, dy = y1 - y0;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        double spacing = Math.Max(0.35, radius * 0.25);
        int steps = distance < 1e-6 ? 0 : Math.Max(1, (int)Math.Ceiling(distance / spacing));
        int startStep = (!includeStart && steps > 0) ? 1 : 0;

        int w = target.Width;
        var dstPixels = target.Pixels;
        RectI clipBounds = clip is not null ? clip.GetBounds() : target.Bounds;
        if (clipBounds.IsEmpty) return RectI.Empty;

        int dirtyMinX = int.MaxValue, dirtyMinY = int.MaxValue;
        int dirtyMaxX = int.MinValue, dirtyMaxY = int.MinValue;

        for (int i = startStep; i <= steps; i++)
        {
            double t = steps == 0 ? 0 : i / (double)steps;
            double cx = x0 + dx * t;
            double cy = y0 + dy * t;

            int minX = Math.Max(clipBounds.X, (int)Math.Floor(cx - outer - 1));
            int maxX = Math.Min(clipBounds.Right - 1, (int)Math.Ceiling(cx + outer + 1));
            int minY = Math.Max(clipBounds.Y, (int)Math.Floor(cy - outer - 1));
            int maxY = Math.Min(clipBounds.Bottom - 1, (int)Math.Ceiling(cy + outer + 1));
            if (maxX < minX || maxY < minY) continue;

            for (int y = minY; y <= maxY; y++)
            {
                int row = y * w;
                for (int x = minX; x <= maxX; x++)
                {
                    int idx = row + x;
                    if (strokeCoverage[idx] == 255) continue;
                    byte cov = ComputeBrushCoverage(x, y, cx, cy, outer, outerSq, inner, innerSq, antialias, clip);
                    if (cov <= strokeCoverage[idx]) continue;
                    strokeCoverage[idx] = cov;
                    var next = op.Apply(idx, cov);
                    if (next == dstPixels[idx]) continue;
                    dstPixels[idx] = next;
                    if (x < dirtyMinX) dirtyMinX = x;
                    if (x > dirtyMaxX) dirtyMaxX = x;
                    if (y < dirtyMinY) dirtyMinY = y;
                    if (y > dirtyMaxY) dirtyMaxY = y;
                }
            }
        }

        return dirtyMaxX >= dirtyMinX && dirtyMaxY >= dirtyMinY
            ? RectI.FromLtrb(dirtyMinX, dirtyMinY, dirtyMaxX + 1, dirtyMaxY + 1)
            : RectI.Empty;
    }

    /// <summary>Eraser: scales destination alpha by (1 - coverage), leaving RGB untouched.</summary>
    public static RectI Erase(Surface target, double cx, double cy, double radius, int hardness, bool antialias, byte opacity, SelectionMask? clip)
    {
        int minX = Math.Max(0, (int)Math.Floor(cx - radius - 1));
        int maxX = Math.Min(target.Width - 1, (int)Math.Ceiling(cx + radius + 1));
        int minY = Math.Max(0, (int)Math.Floor(cy - radius - 1));
        int maxY = Math.Min(target.Height - 1, (int)Math.Ceiling(cy + radius + 1));
        if (maxX < minX || maxY < minY) return RectI.Empty;
        double inner = radius * Math.Clamp(hardness, 0, 100) / 100.0;
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
                double d = Math.Sqrt(dx * dx + dy * dy);
                double cov;
                if (d <= inner) cov = 1;
                else if (d >= radius) continue;
                else cov = (radius - d) / Math.Max(1e-6, radius - inner);
                if (!antialias) cov = cov >= 0.5 ? 1 : 0;
                if (clip is not null) cov *= clip[x, y] / 255.0;
                if (cov <= 0) continue;
                int factor = (int)Math.Round(255 * (1 - cov * (opacity / 255.0)));
                var c = target[x, y];
                target[x, y] = c.WithAlpha((byte)((c.A * factor + 127) / 255));
            }
        }
        return RectI.FromLtrb(minX, minY, maxX + 1, maxY + 1);
    }

    public static RectI StrokeErase(Surface target, double x0, double y0, double x1, double y1, double width, int hardness,
        bool antialias, byte opacity, SelectionMask? clip, double pressure = 1.0)
    {
        double radius = Math.Max(0.5, width * 0.5 * Math.Clamp(pressure, 0.05, 1.0));
        double dx = x1 - x0, dy = y1 - y0;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        double spacing = Math.Max(0.35, radius * 0.25);
        int steps = Math.Max(1, (int)Math.Ceiling(distance / spacing));
        var bounds = RectI.Empty;
        for (int i = 0; i <= steps; i++)
        {
            double t = steps == 0 ? 0 : i / (double)steps;
            bounds = bounds.Union(Erase(target, x0 + dx * t, y0 + dy * t, radius, hardness, antialias, opacity, clip));
        }
        return bounds;
    }

    /// <summary>Aliased 1px pencil line (Bresenham), honoring the selection clip.</summary>
    public static RectI PencilLine(Surface target, double x0, double y0, double x1, double y1, ColorBgra color,
        LayerBlendMode mode, byte opacity, SelectionMask? clip)
    {
        int ix0 = (int)Math.Floor(x0), iy0 = (int)Math.Floor(y0);
        int ix1 = (int)Math.Floor(x1), iy1 = (int)Math.Floor(y1);
        int dx = Math.Abs(ix1 - ix0), sx = ix0 < ix1 ? 1 : -1;
        int dy = -Math.Abs(iy1 - iy0), sy = iy0 < iy1 ? 1 : -1;
        int err = dx + dy;
        int minX = Math.Min(ix0, ix1), maxX = Math.Max(ix0, ix1), minY = Math.Min(iy0, iy1), maxY = Math.Max(iy0, iy1);
        while (true)
        {
            if ((uint)ix0 < (uint)target.Width && (uint)iy0 < (uint)target.Height)
            {
                byte cover = clip is null ? (byte)255 : clip[ix0, iy0];
                if (cover > 0)
                {
                    target[ix0, iy0] = BlendOps.BlendWithCoverage(target[ix0, iy0], color, mode, opacity, cover);
                }
            }
            if (ix0 == ix1 && iy0 == iy1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; ix0 += sx; }
            if (e2 <= dx) { err += dx; iy0 += sy; }
        }
        return RectI.FromLtrb(Math.Max(0, minX), Math.Max(0, minY), Math.Min(target.Width, maxX + 1), Math.Min(target.Height, maxY + 1));
    }

    /// <summary>Non-compounding 1px aliased Bresenham stroke against the pre-stroke surface.</summary>
    internal static RectI PencilStroke(
        Surface target,
        Surface before,
        byte[] strokeCoverage,
        double x0, double y0, double x1, double y1,
        ColorBgra color, LayerBlendMode mode, byte opacity, SelectionMask? clip)
    {
        int w = target.Width;
        int h = target.Height;
        var beforePixels = before.Pixels;
        var dstPixels = target.Pixels;

        int ix0 = (int)Math.Floor(x0), iy0 = (int)Math.Floor(y0);
        int ix1 = (int)Math.Floor(x1), iy1 = (int)Math.Floor(y1);
        int dx = Math.Abs(ix1 - ix0), sx = ix0 < ix1 ? 1 : -1;
        int dy = -Math.Abs(iy1 - iy0), sy = iy0 < iy1 ? 1 : -1;
        int err = dx + dy;

        int dirtyMinX = int.MaxValue, dirtyMinY = int.MaxValue;
        int dirtyMaxX = int.MinValue, dirtyMaxY = int.MinValue;

        while (true)
        {
            if ((uint)ix0 < (uint)w && (uint)iy0 < (uint)h)
            {
                int idx = iy0 * w + ix0;
                if (strokeCoverage[idx] == 0)
                {
                    byte cover = clip is null ? (byte)255 : clip[ix0, iy0];
                    if (cover > 0)
                    {
                        strokeCoverage[idx] = cover;
                        var next = BlendOps.BlendWithCoverage(beforePixels[idx], color, mode, opacity, cover);
                        if (next != dstPixels[idx])
                        {
                            dstPixels[idx] = next;
                            if (ix0 < dirtyMinX) dirtyMinX = ix0;
                            if (ix0 > dirtyMaxX) dirtyMaxX = ix0;
                            if (iy0 < dirtyMinY) dirtyMinY = iy0;
                            if (iy0 > dirtyMaxY) dirtyMaxY = iy0;
                        }
                    }
                }
            }
            if (ix0 == ix1 && iy0 == iy1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; ix0 += sx; }
            if (e2 <= dx) { err += dx; iy0 += sy; }
        }

        return dirtyMaxX >= dirtyMinX && dirtyMaxY >= dirtyMinY
            ? RectI.FromLtrb(dirtyMinX, dirtyMinY, dirtyMaxX + 1, dirtyMaxY + 1)
            : RectI.Empty;
    }
}

/// <summary>
/// Gradient tool fill. Types and repeat modes are the specified enums; the interpolation is linear RGB
/// with straight alpha (design decision, docs/design/decisions.md).
/// </summary>
public static class GradientEngine
{
    public static void Render(Surface target, double x0, double y0, double x1, double y1, ColorBgra c0, ColorBgra c1,
        GradientType type, GradientRepeatType repeat, bool alphaOnly, SelectionMask? clip)
    {
        double dx = x1 - x0, dy = y1 - y0;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-6) return;
        var bounds = clip?.GetBounds() ?? target.Bounds;
        // Every pixel is independent, so rows render in parallel; the result is identical to a serial pass.
        Parallel.For(bounds.Y, bounds.Bottom, y =>
        {
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                double px = x + 0.5 - x0, py = y + 0.5 - y0;
                double t = type switch
                {
                    GradientType.LinearClamped => (px * dx + py * dy) / (len * len),
                    GradientType.LinearReflected => Math.Abs((px * dx + py * dy) / (len * len)),
                    GradientType.LinearDiamond => Math.Abs(px * dx + py * dy) / (len * len) + Math.Abs(px * -dy + py * dx) / (len * len),
                    GradientType.Radial => Math.Sqrt(px * px + py * py) / len,
                    GradientType.Conical => (Math.Atan2(py, px) + Math.PI) / (2 * Math.PI),
                    GradientType.Spiral => ((Math.Atan2(py, px) + Math.PI) / (2 * Math.PI)) + Math.Sqrt(px * px + py * py) / len,
                    GradientType.SpiralCounterClockwise => -((Math.Atan2(py, px) + Math.PI) / (2 * Math.PI)) + Math.Sqrt(px * px + py * py) / len,
                    _ => 0,
                };
                t = ApplyRepeat(t, repeat);
                if (t < 0 || t > 1) continue;
                var col = ColorBgra.Lerp(c0, c1, t);
                if (alphaOnly)
                {
                    var dst = target[x, y];
                    col = new ColorBgra(dst.B, dst.G, dst.R, col.A);
                }
                byte cover = clip is null ? (byte)255 : clip[x, y];
                if (cover == 0) continue;
                target[x, y] = BlendOps.BlendWithCoverage(target[x, y], col, LayerBlendMode.Normal, 255, cover);
            }
        });
    }

    private static double ApplyRepeat(double t, GradientRepeatType repeat) => repeat switch
    {
        GradientRepeatType.NoRepeat => t,
        GradientRepeatType.RepeatWrapped => t - Math.Floor(t),
        GradientRepeatType.RepeatReflected => Math.Abs((t - Math.Floor(t / 2) * 2) - 1),
        _ => t,
    };
}
