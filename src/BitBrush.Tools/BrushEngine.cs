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
        SelectionMask? clip, double pressure = 1.0)
    {
        return RunStrokeEnvelope(
            target, strokeCoverage, x0, y0, x1, y1, width, hardness, antialias, clip, pressure,
            new PaintPixelOp(before.Pixels, color, mode, opacity));
    }

    internal static RectI EraseStroke(
        Surface target,
        Surface before,
        byte[] strokeCoverage,
        double x0, double y0, double x1, double y1,
        double width, int hardness, bool antialias, byte opacity,
        SelectionMask? clip, double pressure = 1.0)
    {
        return RunStrokeEnvelope(
            target, strokeCoverage, x0, y0, x1, y1, width, hardness, antialias, clip, pressure,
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

    /// <summary>
    /// Copy pixels from source at (x + offsetX, y + offsetY). Like a paint stroke, every pixel is blended once per
    /// stroke at its strongest coverage, so opacity and soft edges do not build up along the way.
    /// </summary>
    internal static RectI CloneStroke(
        Surface target, Surface before, Surface source, byte[] strokeCoverage,
        double x0, double y0, double x1, double y1, int offsetX, int offsetY,
        double width, int hardness, bool antialias, LayerBlendMode mode, byte opacity,
        SelectionMask? clip, double pressure)
        => RunStrokeEnvelope(
            target, strokeCoverage, x0, y0, x1, y1, width, hardness, antialias, clip, pressure,
            new ClonePixelOp(before.Pixels, source, offsetX, offsetY, mode, opacity));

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

    private readonly struct ClonePixelOp(ColorBgra[] before, Surface source, int offsetX, int offsetY, LayerBlendMode mode, byte opacity) : IStrokePixelOp
    {
        public ColorBgra Apply(int index, byte coverage)
        {
            int x = index % source.Width + offsetX, y = index / source.Width + offsetY;
            if ((uint)x >= (uint)source.Width || (uint)y >= (uint)source.Height) return before[index];
            return BlendOps.BlendWithCoverage(before[index], source.Pixels[y * source.Width + x], mode, opacity, coverage);
        }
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
        SelectionMask? clip, double pressure,
        TOp op) where TOp : struct, IStrokePixelOp
    {
        double radius = Math.Max(0.5, width * 0.5 * Math.Clamp(pressure, 0.05, 1.0));
        var (outer, inner) = GetCoverageRadii(radius, hardness, antialias);
        double outerSq = outer * outer;
        double innerSq = inner * inner;
        double dx = x1 - x0, dy = y1 - y0;
        double lengthSq = dx * dx + dy * dy;

        int w = target.Width;
        var dstPixels = target.Pixels;
        RectI clipBounds = clip is not null ? clip.GetBounds() : target.Bounds;
        if (clipBounds.IsEmpty) return RectI.Empty;

        int dirtyMinX = int.MaxValue, dirtyMinY = int.MaxValue;
        int dirtyMaxX = int.MinValue, dirtyMaxY = int.MinValue;

        // Every pixel gets the coverage at its distance from the nearest point of the line. Printing the brush at
        // intervals instead leaves ripples in soft strokes.
        int top = Math.Max(clipBounds.Y, (int)Math.Floor(Math.Min(y0, y1) - outer - 1));
        int bottom = Math.Min(clipBounds.Bottom - 1, (int)Math.Ceiling(Math.Max(y0, y1) + outer + 1));
        for (int y = top; y <= bottom; y++)
        {
            // Only the part of the line that is close enough to this row matters.
            double from = 0, to = 1, centerY = y + 0.5;
            if (Math.Abs(dy) > 1e-9)
            {
                double a = (centerY - outer - y0) / dy, b = (centerY + outer - y0) / dy;
                (from, to) = (Math.Max(0, Math.Min(a, b)), Math.Min(1, Math.Max(a, b)));
                if (from > to) continue;
            }
            double fromX = x0 + dx * from, toX = x0 + dx * to;
            int minX = Math.Max(clipBounds.X, (int)Math.Floor(Math.Min(fromX, toX) - outer - 1));
            int maxX = Math.Min(clipBounds.Right - 1, (int)Math.Ceiling(Math.Max(fromX, toX) + outer + 1));
            int row = y * w;
            for (int x = minX; x <= maxX; x++)
            {
                int idx = row + x;
                if (strokeCoverage[idx] == 255) continue;
                double t = lengthSq < 1e-12 ? 0 : Math.Clamp(((x + 0.5 - x0) * dx + (centerY - y0) * dy) / lengthSq, 0, 1);
                byte cov = ComputeBrushCoverage(x, y, x0 + dx * t, y0 + dy * t, outer, outerSq, inner, innerSq, antialias, clip);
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

        return dirtyMaxX >= dirtyMinX && dirtyMaxY >= dirtyMinY
            ? RectI.FromLtrb(dirtyMinX, dirtyMinY, dirtyMaxX + 1, dirtyMaxY + 1)
            : RectI.Empty;
    }

    internal static RectI PaintPicture(Surface target, Surface before, byte[] strokeCoverage, (float[] Values, int Side) picture, double cx, double cy,
        ColorBgra color, LayerBlendMode mode, byte opacity, bool antialias, SelectionMask? clip)
        => PrintPicture(target, strokeCoverage, picture, cx, cy, antialias, clip, new PaintPixelOp(before.Pixels, color, mode, opacity));

    internal static RectI ErasePicture(Surface target, Surface before, byte[] strokeCoverage, (float[] Values, int Side) picture, double cx, double cy,
        byte opacity, bool antialias, SelectionMask? clip)
        => PrintPicture(target, strokeCoverage, picture, cx, cy, antialias, clip, new ErasePixelOp(before.Pixels, opacity));

    /// <summary>Print a brush tip with its middle at a point. As in a round stroke, every pixel keeps its strongest coverage.</summary>
    private static RectI PrintPicture<TOp>(Surface target, byte[] strokeCoverage, (float[] Values, int Side) picture, double cx, double cy,
        bool antialias, SelectionMask? clip, TOp op) where TOp : struct, IStrokePixelOp
    {
        var (values, side) = picture;
        // The picture's corner, split into whole pixels and the rest that the samples in between make up for.
        double left = cx - side / 2.0, top = cy - side / 2.0;
        int x0 = (int)Math.Floor(left), y0 = (int)Math.Floor(top);
        float fx = (float)(left - x0), fy = (float)(top - y0);
        var area = new RectI(x0, y0, side + 1, side + 1).Intersect(clip?.GetBounds() ?? target.Bounds).Intersect(target.Bounds);
        float At(int x, int y) => (uint)x < (uint)side && (uint)y < (uint)side ? values[y * side + x] : 0;
        for (int y = area.Y; y < area.Bottom; y++)
        {
            for (int x = area.X; x < area.Right; x++)
            {
                int px = x - x0, py = y - y0;
                float value = (At(px, py) * (1 - fx) + At(px - 1, py) * fx) * (1 - fy) + (At(px, py - 1) * (1 - fx) + At(px - 1, py - 1) * fx) * fy;
                if (value <= 0) continue;
                if (!antialias) value = value >= 0.5f ? 1 : 0;
                if (clip is not null) value *= clip[x, y] / 255f;
                byte coverage = (byte)(value * 255 + 0.5f);
                int index = y * target.Width + x;
                if (coverage <= strokeCoverage[index]) continue;
                strokeCoverage[index] = coverage;
                target.Pixels[index] = op.Apply(index, coverage);
            }
        }
        return area;
    }

    /// <summary>
    /// One aliased pencil dab whose top-left pixel is (left, top). Pixels already covered by the stroke are left
    /// alone, so strokes never compound; the indices of newly covered pixels are appended to
    /// <paramref name="touched"/> so that <see cref="PencilRestore"/> can take them back.
    /// </summary>
    /// <param name="insets">Pixels to skip at both ends of each row; its length is the pencil size.</param>
    internal static RectI PencilDab(
        Surface target, Surface before, byte[] strokeCoverage,
        int left, int top, int[] insets,
        ColorBgra color, LayerBlendMode mode, byte opacity, SelectionMask? clip, List<int> touched)
    {
        int size = insets.Length;
        int w = target.Width;
        var beforePixels = before.Pixels;
        var dstPixels = target.Pixels;
        int minY = Math.Max(0, top), maxY = Math.Min(target.Height, top + size);
        for (int y = minY; y < maxY; y++)
        {
            int inset = insets[y - top];
            int minX = Math.Max(0, left + inset), maxX = Math.Min(w, left + size - inset);
            for (int x = minX; x < maxX; x++)
            {
                int idx = y * w + x;
                if (strokeCoverage[idx] != 0) continue;
                byte cover = clip is null ? (byte)255 : clip[x, y];
                if (cover == 0) continue;
                strokeCoverage[idx] = cover;
                dstPixels[idx] = BlendOps.BlendWithCoverage(beforePixels[idx], color, mode, opacity, cover);
                touched.Add(idx);
            }
        }
        return new RectI(left, top, size, size).Intersect(target.Bounds);
    }

    /// <summary>Take pencil pixels back to their pre-stroke state and clear the list.</summary>
    internal static RectI PencilRestore(Surface target, Surface before, byte[] strokeCoverage, List<int> touched)
    {
        if (touched.Count == 0) return RectI.Empty;
        int w = target.Width;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (int idx in touched)
        {
            strokeCoverage[idx] = 0;
            target.Pixels[idx] = before.Pixels[idx];
            int x = idx % w, y = idx / w;
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
        }
        touched.Clear();
        return RectI.FromLtrb(minX, minY, maxX + 1, maxY + 1);
    }
}

/// <summary>
/// Gradient tool fill. Types and repeat modes are the specified enums; the interpolation is linear RGB
/// with straight alpha (design decision, docs/design/decisions.md).
/// </summary>
public static class GradientEngine
{
    /// <summary>
    /// Fill the target, or the part of it inside <paramref name="clip"/>. Without repeat the end colors continue past
    /// both ends of the line. With <paramref name="alphaOnly"/> the layer keeps its colors and its alpha is multiplied
    /// by the gradient between the two colors' alpha; if those are equal it fades from fully kept to transparent.
    /// </summary>
    public static void Render(Surface target, double x0, double y0, double x1, double y1, ColorBgra c0, ColorBgra c1,
        GradientType type, GradientRepeatType repeat, bool alphaOnly, SelectionMask? clip, byte opacity = 255)
    {
        double dx = x1 - x0, dy = y1 - y0;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-6) return;
        var bounds = clip?.GetBounds() ?? target.Bounds;
        double a0 = c0.A, a1 = c1.A;
        if (c0.A == c1.A) (a0, a1) = (255, 0);
        double axis = Math.Atan2(dy, dx);
        // The colors along the gradient, finely enough that no 8-bit step is skipped.
        const int Steps = 2048;
        var colors = new ColorBgra[Steps + 1];
        for (int i = 0; i <= Steps; i++) colors[i] = ColorBgra.Lerp(c0, c1, i / (double)Steps);
        bool overwrite = c0.A == 255 && c1.A == 255 && opacity == 255;
        // Every pixel is independent, so rows render in parallel; the result is identical to a serial pass.
        Parallel.For(bounds.Y, bounds.Bottom, y =>
        {
            double py = y + 0.5 - y0;
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                byte cover = clip is null ? (byte)255 : clip[x, y];
                if (cover == 0) continue;
                double px = x + 0.5 - x0;
                double t = type switch
                {
                    GradientType.LinearClamped => (px * dx + py * dy) / (len * len),
                    GradientType.LinearReflected => Math.Abs((px * dx + py * dy) / (len * len)),
                    GradientType.LinearDiamond => Math.Abs(px * dx + py * dy) / (len * len) + Math.Abs(px * -dy + py * dx) / (len * len),
                    GradientType.Radial => Math.Sqrt(px * px + py * py) / len,
                    GradientType.Conical => Turn(px, py, axis),
                    GradientType.Spiral => Turn(px, py, axis) + Math.Sqrt(px * px + py * py) / len,
                    GradientType.SpiralCounterClockwise => -Turn(px, py, axis) + Math.Sqrt(px * px + py * py) / len,
                    _ => 0,
                };
                // One turn of a spiral only makes sense if the next one starts over.
                var mode = repeat == GradientRepeatType.NoRepeat && type is GradientType.Spiral or GradientType.SpiralCounterClockwise
                    ? GradientRepeatType.RepeatWrapped : repeat;
                t = ApplyRepeat(t, mode);
                if (alphaOnly)
                {
                    var dst = target[x, y];
                    double keep = (a0 + (a1 - a0) * t) / 255.0;
                    double amount = cover / 255.0 * (opacity / 255.0);
                    target[x, y] = dst.WithAlpha((byte)Math.Round(dst.A * (1 - amount + keep * amount)));
                    continue;
                }
                var color = colors[(int)(t * Steps + 0.5)];
                target[x, y] = overwrite && cover == 255 ? color
                    : BlendOps.BlendWithCoverage(target[x, y], color, LayerBlendMode.Normal, opacity, cover);
            }
        });
    }

    /// <summary>Angle from the drawn line, as a fraction of a full turn.</summary>
    private static double Turn(double px, double py, double axis)
    {
        double t = (Math.Atan2(py, px) - axis) / (2 * Math.PI);
        return t - Math.Floor(t);
    }

    private static double ApplyRepeat(double t, GradientRepeatType repeat) => repeat switch
    {
        GradientRepeatType.RepeatWrapped => t - Math.Floor(t),
        // 0 → 1 → 0: starts at the first color.
        GradientRepeatType.RepeatReflected => 1 - Math.Abs(t - Math.Floor(t / 2) * 2 - 1),
        _ => Math.Clamp(t, 0, 1),
    };
}
