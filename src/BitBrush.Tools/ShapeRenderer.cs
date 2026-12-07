using System.Numerics;
using BitBrush.Core;

namespace BitBrush.Tools;

/// <summary>
/// Vector shape rasterizer shared by Shapes and Line/Curve. Shape kinds follow the specified shape strings
/// (Rectangle, Rounded Rectangle, Ellipse, ...); geometry is our implementation.
/// </summary>
public static class ShapeRenderer
{
    public static List<Vector2> BuildShape(string kind, RectI rect, double cornerRadius, int points = 5)
    {
        double l = rect.X, t = rect.Y, r = rect.Right, b = rect.Bottom;
        double cx = (l + r) / 2, cy = (t + b) / 2;
        double w = r - l, h = b - t;
        switch (kind)
        {
            case "Ellipse":
                return Ellipse(cx, cy, w / 2, h / 2);
            case "Rounded Rectangle":
                return RoundedRect(rect, cornerRadius);
            case "Triangle":
            case "Isosceles Triangle":
                return new() { new((float)cx, (float)t), new((float)r, (float)b), new((float)l, (float)b) };
            case "Right Triangle":
                return new() { new((float)l, (float)t), new((float)l, (float)b), new((float)r, (float)b) };
            case "Diamond":
                return new() { new((float)cx, (float)t), new((float)r, (float)cy), new((float)cx, (float)b), new((float)l, (float)cy) };
            case "Pentagon":
                return Regular(cx, cy, Math.Min(w, h) / 2, 5, -Math.PI / 2);
            case "Hexagon":
                return Regular(cx, cy, Math.Min(w, h) / 2, 6, 0);
            case "Heptagon":
                return Regular(cx, cy, Math.Min(w, h) / 2, 7, -Math.PI / 2);
            case "Octagon":
                return Regular(cx, cy, Math.Min(w, h) / 2, 8, Math.PI / 8);
            case "Star - 3":
            case "Three-point star":
                return Star(cx, cy, w / 2, h / 2, 3);
            case "Star - 4":
            case "Four-point star":
                return Star(cx, cy, w / 2, h / 2, 4);
            case "Star - 5":
            case "Five-point star":
                return Star(cx, cy, w / 2, h / 2, 5);
            case "Star - 6":
            case "Six-point star":
                return Star(cx, cy, w / 2, h / 2, 6);
            case "Parallelogram":
                return new() { new((float)(l + w * 0.25), (float)t), new((float)r, (float)t), new((float)(r - w * 0.25), (float)b), new((float)l, (float)b) };
            case "Trapezoid":
                return new() { new((float)(l + w * 0.2), (float)t), new((float)(r - w * 0.2), (float)t), new((float)r, (float)b), new((float)l, (float)b) };
            case "Arrow":
            case "Block Arrow":
                return new() { new((float)(l + w * 0.5), (float)t), new((float)r, (float)cy), new((float)(l + w * 0.5), (float)b), new((float)(l + w * 0.5), (float)(t + h * 0.7)), new((float)l, (float)(t + h * 0.7)), new((float)l, (float)(t + h * 0.3)), new((float)(l + w * 0.5), (float)(t + h * 0.3)) };
            case "Chevron Arrow":
                return new() { new((float)l, (float)t), new((float)(l + w * 0.5), (float)t), new((float)r, (float)cy), new((float)(l + w * 0.5), (float)b), new((float)l, (float)b), new((float)(l + w * 0.35), (float)cy) };
            case "Lightning Bolt":
                return new() { new((float)(l + w * 0.55), (float)t), new((float)r, (float)t), new((float)(l + w * 0.45), (float)(t + h * 0.45)), new((float)(l + w * 0.7), (float)(t + h * 0.45)), new((float)(l + w * 0.3), (float)b), new((float)(l + w * 0.4), (float)(t + h * 0.55)), new((float)l, (float)(t + h * 0.55)) };
            case "Heart":
                return Heart(cx, cy, w, h);
            case "Gear":
                return Gear(cx, cy, Math.Min(w, h) / 2);
            case "Plus":
            case "Multiply":
                return Plus(cx, cy, w, h);
            default:
                return new() { new((float)l, (float)t), new((float)r, (float)t), new((float)r, (float)b), new((float)l, (float)b) };
        }
    }

    private static List<Vector2> Regular(double cx, double cy, double radius, int sides, double offset)
    {
        var list = new List<Vector2>();
        for (int i = 0; i < sides; i++)
        {
            double a = offset + i * 2 * Math.PI / sides;
            list.Add(new Vector2((float)(cx + Math.Cos(a) * radius), (float)(cy + Math.Sin(a) * radius)));
        }
        return list;
    }

    private static List<Vector2> Ellipse(double cx, double cy, double rx, double ry)
    {
        var list = new List<Vector2>();
        const int n = 64;
        for (int i = 0; i < n; i++)
        {
            double a = i * 2 * Math.PI / n;
            list.Add(new Vector2((float)(cx + Math.Cos(a) * rx), (float)(cy + Math.Sin(a) * ry)));
        }
        return list;
    }

    private static List<Vector2> RoundedRect(RectI rect, double radius)
    {
        radius = Math.Clamp(radius, 0, Math.Min(rect.Width, rect.Height) / 2.0);
        var list = new List<Vector2>();
        void Arc(double cx, double cy, double start)
        {
            for (int i = 0; i <= 8; i++)
            {
                double a = start + i * Math.PI / 2 / 8;
                list.Add(new Vector2((float)(cx + Math.Cos(a) * radius), (float)(cy + Math.Sin(a) * radius)));
            }
        }
        Arc(rect.Right - radius, rect.Bottom - radius, 0);
        Arc(rect.X + radius, rect.Bottom - radius, Math.PI / 2);
        Arc(rect.X + radius, rect.Y + radius, Math.PI);
        Arc(rect.Right - radius, rect.Y + radius, 3 * Math.PI / 2);
        return list;
    }

    private static List<Vector2> Star(double cx, double cy, double rx, double ry, int points)
    {
        var list = new List<Vector2>();
        for (int i = 0; i < points * 2; i++)
        {
            double a = -Math.PI / 2 + i * Math.PI / points;
            double f = (i & 1) == 0 ? 1 : 0.45;
            list.Add(new Vector2((float)(cx + Math.Cos(a) * rx * f), (float)(cy + Math.Sin(a) * ry * f)));
        }
        return list;
    }

    private static List<Vector2> Heart(double cx, double cy, double w, double h)
    {
        var list = new List<Vector2>();
        for (int i = 0; i < 64; i++)
        {
            double t = i * 2 * Math.PI / 64;
            double x = 16 * Math.Pow(Math.Sin(t), 3);
            double y = -(13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t));
            list.Add(new Vector2((float)(cx + x / 32.0 * w), (float)(cy + y / 32.0 * h)));
        }
        return list;
    }

    private static List<Vector2> Gear(double cx, double cy, double r)
    {
        var list = new List<Vector2>();
        const int teeth = 10;
        for (int i = 0; i < teeth * 2; i++)
        {
            double a = i * Math.PI / teeth;
            double rr = (i & 1) == 0 ? r : r * 0.78;
            list.Add(new Vector2((float)(cx + Math.Cos(a) * rr), (float)(cy + Math.Sin(a) * rr)));
        }
        return list;
    }

    private static List<Vector2> Plus(double cx, double cy, double w, double h)
    {
        double aw = w * 0.22, ah = h * 0.22;
        return new()
        {
            new((float)(cx - aw), (float)(cy - h / 2)), new((float)(cx + aw), (float)(cy - h / 2)),
            new((float)(cx + aw), (float)(cy - ah)), new((float)(cx + w / 2), (float)(cy - ah)),
            new((float)(cx + w / 2), (float)(cy + ah)), new((float)(cx + aw), (float)(cy + ah)),
            new((float)(cx + aw), (float)(cy + h / 2)), new((float)(cx - aw), (float)(cy + h / 2)),
            new((float)(cx - aw), (float)(cy + ah)), new((float)(cx - w / 2), (float)(cy + ah)),
            new((float)(cx - w / 2), (float)(cy - ah)), new((float)(cx - aw), (float)(cy - ah)),
        };
    }

    public static void Fill(Surface target, IReadOnlyList<Vector2> polygon, ColorBgra color, LayerBlendMode mode, byte opacity,
        bool antialias, SelectionMask? clip)
    {
        if (polygon.Count < 3) return;
        // Rasterise only the polygon's bounding box (shifted by a whole-pixel offset, so coverage is identical)
        // rather than a document-sized mask: the shape tool calls this on every pointer move.
        float minX = polygon[0].X, maxX = minX, minY = polygon[0].Y, maxY = minY;
        foreach (var p in polygon)
        {
            minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
            minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
        }
        var box = RectI.FromLtrb((int)Math.Floor(minX) - 1, (int)Math.Floor(minY) - 1, (int)Math.Ceiling(maxX) + 2, (int)Math.Ceiling(maxY) + 2)
            .Intersect(target.Bounds);
        if (box.IsEmpty) return;
        var local = new List<Vector2>(polygon.Count);
        foreach (var p in polygon) local.Add(new Vector2(p.X - box.X, p.Y - box.Y));
        var filled = SelectionMask.FromPolygon(box.Width, box.Height, local,
            antialias ? SelectionRenderingQuality.HighQualityAntialiased : SelectionRenderingQuality.Aliased);
        var fb = filled.GetBounds();
        var bounds = new RectI(fb.X + box.X, fb.Y + box.Y, fb.Width, fb.Height).Intersect(clip?.GetBounds() ?? target.Bounds);
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                byte cov = filled[x - box.X, y - box.Y];
                if (cov == 0) continue;
                if (clip is not null) cov = (byte)(cov * clip[x, y] / 255);
                target[x, y] = BlendOps.BlendWithCoverage(target[x, y], color, mode, opacity, cov);
            }
        }
    }

    public static RectI Outline(Surface target, IReadOnlyList<Vector2> polygon, double width, ColorBgra color, LayerBlendMode mode,
        byte opacity, bool antialias, SelectionMask? clip, string dashStyle = "Solid", string startCap = "Flat", string endCap = "Flat")
        => StrokePolyline(target, polygon, closed: true, width, color, mode, opacity, antialias, clip, dashStyle, startCap, endCap);

    public static RectI DrawCurve(Surface target, IReadOnlyList<Vector2> controlPoints, double width, ColorBgra color,
        LayerBlendMode mode, byte opacity, bool antialias, SelectionMask? clip, string dashStyle = "Solid",
        string startCap = "Flat", string endCap = "Flat", double capScale = 1)
    {
        if (controlPoints.Count < 2) return RectI.Empty;
        if (controlPoints.Count == 2)
        {
            return DrawLine(target, controlPoints[0].X, controlPoints[0].Y, controlPoints[1].X, controlPoints[1].Y,
                width, color, mode, opacity, antialias, clip, dashStyle, startCap, endCap, capScale);
        }
        var samples = SampleCatmullRom(controlPoints);
        if (samples.Count < 2) return RectI.Empty;
        return StrokePolyline(target, samples, closed: false, width, color, mode, opacity, antialias, clip, dashStyle, startCap, endCap, capScale);
    }

    private static List<Vector2> SampleCatmullRom(IReadOnlyList<Vector2> pts)
    {
        var result = new List<Vector2>();
        int n = pts.Count;
        for (int i = 0; i < n - 1; i++)
        {
            Vector2 p0 = i == 0 ? 2 * pts[0] - pts[1] : pts[i - 1];
            Vector2 p1 = pts[i];
            Vector2 p2 = pts[i + 1];
            Vector2 p3 = i + 2 < n ? pts[i + 2] : 2 * pts[n - 1] - pts[n - 2];

            float dist = Vector2.Distance(p1, p2);
            int steps = Math.Clamp((int)Math.Ceiling(dist / 3.0), 8, 64);
            for (int s = 0; s < steps; s++)
            {
                float t = s / (float)steps;
                result.Add(EvalCatmullRom(p0, p1, p2, p3, t));
            }
        }
        result.Add(pts[n - 1]);
        return result;
    }

    private static Vector2 EvalCatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return 0.5f * ((2f * p1)
            + (-p0 + p2) * t
            + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
            + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    public static RectI DrawLine(Surface target, double x0, double y0, double x1, double y1, double width, ColorBgra color,
        LayerBlendMode mode, byte opacity, bool antialias, SelectionMask? clip, string dashStyle = "Solid",
        string startCap = "Flat", string endCap = "Flat", double capScale = 1)
    {
        var pts = new[] { new Vector2((float)x0, (float)y0), new Vector2((float)x1, (float)y1) };
        return StrokePolyline(target, pts, closed: false, width, color, mode, opacity, antialias, clip, dashStyle, startCap, endCap, capScale);
    }

    private readonly record struct StrokeSegment(Vector2 A, Vector2 B, bool FlatStart, bool FlatEnd, double ExtendStart, double ExtendEnd);

    /// <summary>
    /// Stroke a polyline in one coverage pass: every pixel's coverage is the maximum over all segment capsules,
    /// then the colour is blended once. Stamping overlapping dabs (the previous approach) compounded alpha at
    /// every overlap, so translucent or anti-aliased outlines came out blotchy, and it cost thousands of dabs.
    /// Interior joints are round; path ends follow the cap style (see <see cref="CapStyles"/>); dash ends are flat.
    /// <paramref name="capScale"/> sizes the decorative caps (arrows, circle, diamond) relative to their default.
    /// </summary>
    public static RectI StrokePolyline(Surface target, IReadOnlyList<Vector2> points, bool closed, double width, ColorBgra color,
        LayerBlendMode mode, byte opacity, bool antialias, SelectionMask? clip, string dashStyle = "Solid",
        string startCap = "Flat", string endCap = "Flat", double capScale = 1)
    {
        if (points.Count == 0) return RectI.Empty;
        double half = Math.Max(0.5, width / 2);
        var path = new List<Vector2>(points.Count + 1);
        foreach (var p in points)
        {
            if (path.Count == 0 || Vector2.DistanceSquared(path[^1], p) > 1e-8f) path.Add(p);
        }
        if (closed && path.Count > 2 && Vector2.DistanceSquared(path[0], path[^1]) > 1e-8f) path.Add(path[0]);
        if (path.Count == 1)
        {
            return BrushEngine.Stamp(target, path[0].X, path[0].Y, half, 100, antialias, color, mode, opacity, clip);
        }

        if (closed) startCap = endCap = "Flat";
        // Decorative caps are drawn as their own geometry; the line itself is pulled back so it ends inside them.
        var capPolys = new List<List<Vector2>>();
        var capStrokes = new List<StrokeSegment>();
        double startTrim = 0, endTrim = 0;
        if (!closed)
        {
            double total = PathLength(path);
            var (sTip, sDir) = CapFrame(path, fromEnd: false, CapLength(startCap, half, capScale));
            var (eTip, eDir) = CapFrame(path, fromEnd: true, CapLength(endCap, half, capScale));
            startTrim = BuildCap(startCap, sTip, sDir, half, capScale, capPolys, capStrokes);
            endTrim = BuildCap(endCap, eTip, eDir, half, capScale, capPolys, capStrokes);
            if (startTrim + endTrim >= total - 1e-3)
            {
                path.Clear();
            }
            else if (startTrim > 0 || endTrim > 0)
            {
                path = TrimPath(path, startTrim, endTrim);
            }
        }

        double startExtend = !closed && startCap == "Square" ? half : 0;
        double endExtend = !closed && endCap == "Square" ? half : 0;
        bool startFlat = !closed && startCap != "Round";
        bool endFlat = !closed && endCap != "Round";

        // Split into "on" dash pieces along the whole path length.
        var pattern = DashPattern(dashStyle, width);
        bool solid = pattern.Length == 1;
        var segments = new List<StrokeSegment>();
        double patPos = 0;
        int patIndex = 0;
        bool on = true;
        int last = path.Count - 2;
        for (int i = 0; i <= last; i++)
        {
            var a = path[i];
            var b = path[i + 1];
            double len = Vector2.Distance(a, b);
            if (solid)
            {
                segments.Add(new StrokeSegment(a, b, i == 0 && startFlat, i == last && endFlat,
                    i == 0 ? startExtend : 0, i == last ? endExtend : 0));
                continue;
            }
            var u = (b - a) / (float)len;
            double local = 0;
            while (local < len - 1e-6)
            {
                double step = Math.Min(len - local, pattern[patIndex % pattern.Length] - patPos);
                if (on && step > 1e-6)
                {
                    var sa = a + u * (float)local;
                    var sb = a + u * (float)(local + step);
                    bool pieceStart = patPos < 1e-6;
                    bool pieceEnd = patPos + step >= pattern[patIndex % pattern.Length] - 1e-6;
                    bool atPathStart = i == 0 && local < 1e-6;
                    bool atPathEnd = i == last && local + step >= len - 1e-6;
                    segments.Add(new StrokeSegment(sa, sb,
                        pieceStart && (!atPathStart || startFlat), (pieceEnd || atPathEnd) && (!atPathEnd || endFlat),
                        atPathStart ? startExtend : 0, atPathEnd ? endExtend : 0));
                }
                local += step;
                patPos += step;
                if (patPos >= pattern[patIndex % pattern.Length] - 1e-6)
                {
                    patPos = 0;
                    patIndex++;
                    on = !on;
                }
            }
        }
        if (segments.Count == 0 && capPolys.Count == 0 && capStrokes.Count == 0) return RectI.Empty;

        double reach = half + 1.5 + Math.Max(startExtend, endExtend);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var sg in segments.Concat(capStrokes))
        {
            minX = Math.Min(minX, Math.Min(sg.A.X, sg.B.X)); maxX = Math.Max(maxX, Math.Max(sg.A.X, sg.B.X));
            minY = Math.Min(minY, Math.Min(sg.A.Y, sg.B.Y)); maxY = Math.Max(maxY, Math.Max(sg.A.Y, sg.B.Y));
        }
        foreach (var poly in capPolys)
        {
            foreach (var q in poly)
            {
                minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X);
                minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y);
            }
        }
        var box = RectI.FromLtrb((int)Math.Floor(minX - reach), (int)Math.Floor(minY - reach),
            (int)Math.Ceiling(maxX + reach) + 1, (int)Math.Ceiling(maxY + reach) + 1).Intersect(target.Bounds);
        if (clip is not null) box = box.Intersect(clip.GetBounds());
        if (box.IsEmpty) return RectI.Empty;

        int bw = box.Width;
        var cov = System.Buffers.ArrayPool<byte>.Shared.Rent(bw * box.Height);
        Array.Clear(cov, 0, bw * box.Height);
        try
        {
            foreach (var sg in segments) RasterizeSegment(cov, box, sg, half, antialias);
            // Interior joints are round, so on a finely sampled curve the joints just short of a flat end used
            // to bulge past it and the end looked round anyway. Cut everything beyond each flat end's plane.
            if (path.Count >= 2)
            {
                if (startFlat) ClipBeyondEnd(cov, box, path[0], Vector2.Normalize(path[0] - path[1]), startExtend, half, antialias);
                if (endFlat) ClipBeyondEnd(cov, box, path[^1], Vector2.Normalize(path[^1] - path[^2]), endExtend, half, antialias);
            }
            foreach (var poly in capPolys) RasterizePolygon(cov, box, poly, antialias);
            foreach (var sg in capStrokes) RasterizeSegment(cov, box, sg, half, antialias);
            var dirty = RectI.Empty;
            int dMinX = int.MaxValue, dMinY = int.MaxValue, dMaxX = -1, dMaxY = -1;
            for (int y = box.Y; y < box.Bottom; y++)
            {
                int row = (y - box.Y) * bw;
                for (int x = box.X; x < box.Right; x++)
                {
                    byte c = cov[row + x - box.X];
                    if (c == 0) continue;
                    if (clip is not null) c = (byte)(c * clip[x, y] / 255);
                    if (c == 0) continue;
                    target[x, y] = BlendOps.BlendWithCoverage(target[x, y], color, mode, opacity, c);
                    if (x < dMinX) dMinX = x;
                    if (x > dMaxX) dMaxX = x;
                    if (y < dMinY) dMinY = y;
                    if (y > dMaxY) dMaxY = y;
                }
            }
            return dMaxX < 0 ? RectI.Empty : RectI.FromLtrb(dMinX, dMinY, dMaxX + 1, dMaxY + 1);
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(cov);
        }
    }

    private static void RasterizeSegment(byte[] cov, RectI box, StrokeSegment sg, double half, bool antialias)
    {
        double ax = sg.A.X, ay = sg.A.Y;
        double dx = sg.B.X - ax, dy = sg.B.Y - ay;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-9) return;
        double ux = dx / len, uy = dy / len;
        double s0 = -sg.ExtendStart, s1 = len + sg.ExtendEnd;
        double reach = half + 1;
        int y0 = Math.Max(box.Y, (int)Math.Floor(Math.Min(ay, sg.B.Y) - reach - sg.ExtendStart - sg.ExtendEnd));
        int y1 = Math.Min(box.Bottom - 1, (int)Math.Ceiling(Math.Max(ay, sg.B.Y) + reach + sg.ExtendStart + sg.ExtendEnd));
        int bxMin = Math.Max(box.X, (int)Math.Floor(Math.Min(ax, sg.B.X) - reach - sg.ExtendStart - sg.ExtendEnd));
        int bxMax = Math.Min(box.Right - 1, (int)Math.Ceiling(Math.Max(ax, sg.B.X) + reach + sg.ExtendStart + sg.ExtendEnd));
        for (int y = y0; y <= y1; y++)
        {
            double py = y + 0.5 - ay;
            int xa = bxMin, xb = bxMax;
            if (Math.Abs(uy) > 1e-9)
            {
                // Columns whose centre lies within `reach` of the infinite line on this row.
                double c0 = ax + (py * ux - reach) / uy;
                double c1 = ax + (py * ux + reach) / uy;
                if (c0 > c1) (c0, c1) = (c1, c0);
                // Widen by the cap reach along the line direction so round/square ends are included.
                double capPad = Math.Abs(ux) * (reach + sg.ExtendStart + sg.ExtendEnd);
                xa = Math.Max(xa, (int)Math.Floor(c0 - 0.5 - capPad));
                xb = Math.Min(xb, (int)Math.Ceiling(c1 + 0.5 + capPad));
            }
            else if (Math.Abs(py) > reach + 0.5)
            {
                continue;
            }
            int row = (y - box.Y) * box.Width - box.X;
            for (int x = xa; x <= xb; x++)
            {
                double px = x + 0.5 - ax;
                double t = px * ux + py * uy;
                double lateral = Math.Abs(px * uy - py * ux);
                double dist;
                double endFactor = 1;
                if (t < s0)
                {
                    if (sg.FlatStart)
                    {
                        dist = lateral;
                        endFactor = antialias ? Math.Clamp(0.5 - (s0 - t), 0, 1) : 0;
                    }
                    else dist = Math.Sqrt((t - s0) * (t - s0) + lateral * lateral);
                }
                else if (t > s1)
                {
                    if (sg.FlatEnd)
                    {
                        dist = lateral;
                        endFactor = antialias ? Math.Clamp(0.5 - (t - s1), 0, 1) : 0;
                    }
                    else dist = Math.Sqrt((t - s1) * (t - s1) + lateral * lateral);
                }
                else
                {
                    dist = lateral;
                    if (sg.FlatStart && antialias) endFactor = Math.Min(endFactor, Math.Clamp(0.5 + (t - s0), 0, 1));
                    if (sg.FlatEnd && antialias) endFactor = Math.Min(endFactor, Math.Clamp(0.5 + (s1 - t), 0, 1));
                }
                double c = antialias ? Math.Clamp(half + 0.5 - dist, 0, 1) : (dist <= half ? 1 : 0);
                c *= endFactor;
                if (c <= 0) continue;
                byte v = (byte)Math.Round(c * 255);
                int idx = row + x;
                if (v > cov[idx]) cov[idx] = v;
            }
        }
    }

    /// <summary>Cap styles understood by <see cref="StrokePolyline"/>, in the order the UI lists them.</summary>
    public static readonly string[] CapStyles = { "Flat", "Round", "Square", "Arrow", "Open Arrow", "Stealth Arrow", "Circle", "Diamond", "Bar" };

    /// <summary>Half the width of an arrowhead (and the radius scale of the other decorative caps).</summary>
    private static double CapHalfWidth(double half, double scale) => Math.Max(half * 2.75, half + 4) * Math.Clamp(scale, 0.25, 8);

    /// <summary>How far back from the path end the cap reaches; used to aim the cap along the curve's chord.</summary>
    private static double CapLength(string cap, double half, double scale)
    {
        double w = CapHalfWidth(half, scale);
        return cap switch
        {
            "Arrow" or "Stealth Arrow" => w * 2,
            "Open Arrow" => w * 1.6,
            "Circle" => w * 2,
            "Diamond" => w * 2.6,
            _ => half * 2,
        };
    }

    /// <summary>Tip and outward direction for a cap: aimed along the chord over the cap's length so arrowheads
    /// on a bent curve follow the curve instead of the last tiny sample segment.</summary>
    private static (Vector2 Tip, Vector2 Dir) CapFrame(List<Vector2> path, bool fromEnd, double length)
    {
        var tip = fromEnd ? path[^1] : path[0];
        var back = PointAlong(path, fromEnd, Math.Max(1, length));
        var d = tip - back;
        if (d.LengthSquared() < 1e-8f)
        {
            d = fromEnd ? path[^1] - path[^2] : path[0] - path[1];
        }
        return (tip, Vector2.Normalize(d));
    }

    /// <summary>Adds the geometry for one end's cap and returns how much of the line to trim back from that end.</summary>
    private static double BuildCap(string cap, Vector2 tip, Vector2 u, double half, double scale,
        List<List<Vector2>> polys, List<StrokeSegment> strokes)
    {
        var n = new Vector2(-u.Y, u.X);
        float w = (float)CapHalfWidth(half, scale);
        switch (cap)
        {
            case "Arrow":
            {
                float len = w * 2;
                polys.Add(new() { tip, tip - u * len + n * w, tip - u * len - n * w });
                // Pull the line back to where the head is comfortably wider than the line.
                return len * Math.Clamp((half + 1.5) / w, 0.3, 0.75);
            }
            case "Stealth Arrow":
            {
                float len = w * 2;
                polys.Add(new() { tip, tip - u * len + n * w, tip - u * (len * 0.7f), tip - u * len - n * w });
                return len * Math.Clamp((half + 1.5) / w, 0.25, 0.6);
            }
            case "Open Arrow":
            {
                float len = w * 1.6f;
                strokes.Add(new StrokeSegment(tip, tip - u * len + n * w, false, false, 0, 0));
                strokes.Add(new StrokeSegment(tip, tip - u * len - n * w, false, false, 0, 0));
                // The wings' round joint covers the tip; stop the shaft just short of it so it does not poke through.
                return half;
            }
            case "Circle":
            {
                var c = tip - u * w;
                polys.Add(Ellipse(c.X, c.Y, w, w));
                return w;
            }
            case "Diamond":
            {
                var c = tip - u * (w * 1.3f);
                polys.Add(new() { tip, c + n * (w * 0.8f), tip - u * (w * 2.6f), c - n * (w * 0.8f) });
                return w * 1.3;
            }
            case "Bar":
            {
                float t = (float)Math.Max(0.5, half);
                polys.Add(new() { tip + n * w, tip + n * w - u * (2 * t), tip - n * w - u * (2 * t), tip - n * w });
                return t;
            }
            default:
                return 0;
        }
    }

    private static double PathLength(List<Vector2> path)
    {
        double len = 0;
        for (int i = 1; i < path.Count; i++) len += Vector2.Distance(path[i - 1], path[i]);
        return len;
    }

    /// <summary>The point <paramref name="distance"/> along the path from one end (the far end if shorter).</summary>
    private static Vector2 PointAlong(List<Vector2> path, bool fromEnd, double distance)
    {
        int count = path.Count;
        for (int k = 0; k < count - 1; k++)
        {
            var a = fromEnd ? path[count - 1 - k] : path[k];
            var b = fromEnd ? path[count - 2 - k] : path[k + 1];
            double seg = Vector2.Distance(a, b);
            if (distance <= seg) return Vector2.Lerp(a, b, (float)(distance / seg));
            distance -= seg;
        }
        return fromEnd ? path[0] : path[^1];
    }

    private static List<Vector2> TrimPath(List<Vector2> path, double fromStart, double fromEnd)
    {
        double total = PathLength(path);
        double s0 = fromStart, s1 = total - fromEnd;
        var result = new List<Vector2>();
        double pos = 0;
        for (int i = 0; i < path.Count - 1; i++)
        {
            var a = path[i];
            var b = path[i + 1];
            double seg = Vector2.Distance(a, b);
            double next = pos + seg;
            if (next >= s0 && pos <= s1 && seg > 0)
            {
                if (result.Count == 0) result.Add(Vector2.Lerp(a, b, (float)Math.Clamp((s0 - pos) / seg, 0, 1)));
                if (next < s1) result.Add(b);
                else
                {
                    result.Add(Vector2.Lerp(a, b, (float)Math.Clamp((s1 - pos) / seg, 0, 1)));
                    break;
                }
            }
            pos = next;
        }
        return result;
    }

    /// <summary>Removes coverage beyond the plane of a flat (or square, offset by <paramref name="extend"/>) path end,
    /// limited to the neighbourhood of that end so a curve that doubles back elsewhere is untouched.</summary>
    private static void ClipBeyondEnd(byte[] cov, RectI box, Vector2 end, Vector2 u, double extend, double half, bool antialias)
    {
        if (float.IsNaN(u.X)) return;
        double radius = half * 2 + extend + 2;
        int x0 = Math.Max(box.X, (int)Math.Floor(end.X - radius)), x1 = Math.Min(box.Right - 1, (int)Math.Ceiling(end.X + radius));
        int y0 = Math.Max(box.Y, (int)Math.Floor(end.Y - radius)), y1 = Math.Min(box.Bottom - 1, (int)Math.Ceiling(end.Y + radius));
        double r2 = radius * radius;
        for (int y = y0; y <= y1; y++)
        {
            double py = y + 0.5 - end.Y;
            int row = (y - box.Y) * box.Width - box.X;
            for (int x = x0; x <= x1; x++)
            {
                double px = x + 0.5 - end.X;
                if (px * px + py * py > r2) continue;
                double t = px * u.X + py * u.Y - extend;
                double f = antialias ? Math.Clamp(0.5 - t, 0, 1) : (t > 0 ? 0 : 1);
                if (f >= 1) continue;
                int idx = row + x;
                cov[idx] = (byte)Math.Round(cov[idx] * f);
            }
        }
    }

    private static void RasterizePolygon(byte[] cov, RectI box, List<Vector2> poly, bool antialias)
    {
        float minX = poly[0].X, maxX = minX, minY = poly[0].Y, maxY = minY;
        foreach (var q in poly)
        {
            minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X);
            minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y);
        }
        var pb = RectI.FromLtrb((int)Math.Floor(minX) - 1, (int)Math.Floor(minY) - 1, (int)Math.Ceiling(maxX) + 2, (int)Math.Ceiling(maxY) + 2)
            .Intersect(box);
        if (pb.IsEmpty) return;
        var local = new List<Vector2>(poly.Count);
        foreach (var q in poly) local.Add(new Vector2(q.X - pb.X, q.Y - pb.Y));
        var mask = SelectionMask.FromPolygon(pb.Width, pb.Height, local,
            antialias ? SelectionRenderingQuality.HighQualityAntialiased : SelectionRenderingQuality.Aliased);
        for (int y = pb.Y; y < pb.Bottom; y++)
        {
            int row = (y - box.Y) * box.Width - box.X;
            for (int x = pb.X; x < pb.Right; x++)
            {
                byte v = mask[x - pb.X, y - pb.Y];
                int idx = row + x;
                if (v > cov[idx]) cov[idx] = v;
            }
        }
    }

    private static double[] DashPattern(string style, double width) => style switch
    {
        "Dot" => new[] { Math.Max(0.5, width * 0.1), Math.Max(1, width * 0.8) },
        "Dash" => new[] { Math.Max(1, width * 2), Math.Max(1, width * 1.2) },
        "DashDot" => new[] { Math.Max(1, width * 3), width, Math.Max(0.5, width * 0.1), width },
        "DashDotDot" => new[] { Math.Max(1, width * 3), width, Math.Max(0.5, width * 0.1), width, Math.Max(0.5, width * 0.1), width },
        _ => new[] { double.MaxValue },
    };
}
