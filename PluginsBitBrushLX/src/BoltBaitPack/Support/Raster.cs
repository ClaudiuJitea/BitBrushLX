using BitBrush.Core;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Support;

/// <summary>Dependency-free raster helpers for the drawing effects (GDI+ is not available on Linux).</summary>
internal static class Raster
{
    public static void Blend(Surface dst, int x, int y, ColorBgra c, double coverage = 1.0)
    {
        if ((uint)x >= (uint)dst.Width || (uint)y >= (uint)dst.Height || c.A == 0 || coverage <= 0) return;
        if (coverage < 1.0) c = c.WithAlpha((byte)Math.Clamp((int)Math.Round(c.A * Math.Min(1, coverage)), 0, 255));
        dst[x, y] = Compat.BlendOp(Compat.BlendMode.Normal, dst[x, y], c);
    }

    public static void FillRect(Surface dst, RectI rect, ColorBgra color)
    {
        rect = rect.Intersect(dst.Bounds);
        for (int y = rect.Y; y < rect.Bottom; y++)
            for (int x = rect.X; x < rect.Right; x++)
                Blend(dst, x, y, color);
    }

    public static void DrawRect(Surface dst, RectI rect, ColorBgra color, int thickness = 1)
    {
        FillRect(dst, new RectI(rect.X, rect.Y, rect.Width, thickness), color);
        FillRect(dst, new RectI(rect.X, rect.Bottom - thickness, rect.Width, thickness), color);
        FillRect(dst, new RectI(rect.X, rect.Y, thickness, rect.Height), color);
        FillRect(dst, new RectI(rect.Right - thickness, rect.Y, thickness, rect.Height), color);
    }

    public static void FillEllipse(Surface dst, double cx, double cy, double rx, double ry, ColorBgra color)
    {
        if (rx <= 0 || ry <= 0) return;
        int x0 = (int)Math.Floor(cx - rx), x1 = (int)Math.Ceiling(cx + rx);
        int y0 = (int)Math.Floor(cy - ry), y1 = (int)Math.Ceiling(cy + ry);
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                double dx = (x + 0.5 - cx) / rx, dy = (y + 0.5 - cy) / ry;
                double d = Math.Sqrt(dx * dx + dy * dy);
                double cov = Math.Clamp((1.0 - d) * Math.Min(rx, ry) + 0.5, 0, 1);
                if (cov > 0) Blend(dst, x, y, color, cov);
            }
        }
    }

    public static void FillCircle(Surface dst, double cx, double cy, double r, ColorBgra color)
        => FillEllipse(dst, cx, cy, r, r, color);

    public static void DrawEllipse(Surface dst, double cx, double cy, double rx, double ry, ColorBgra color, double thickness)
    {
        int x0 = (int)Math.Floor(cx - rx - thickness), x1 = (int)Math.Ceiling(cx + rx + thickness);
        int y0 = (int)Math.Floor(cy - ry - thickness), y1 = (int)Math.Ceiling(cy + ry + thickness);
        double half = Math.Max(0.5, thickness / 2);
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                double dx = (x + 0.5 - cx) / rx, dy = (y + 0.5 - cy) / ry;
                double d = Math.Sqrt(dx * dx + dy * dy);
                // Approximate signed distance to the ellipse edge in pixels.
                double edge = Math.Abs(d - 1.0) * Math.Min(rx, ry);
                double cov = Math.Clamp(half + 0.5 - edge, 0, 1);
                if (cov > 0) Blend(dst, x, y, color, cov);
            }
        }
    }

    public static void DrawLine(Surface dst, double x0, double y0, double x1, double y1, ColorBgra color, double thickness = 1, bool antiAlias = true)
    {
        double dx = x1 - x0, dy = y1 - y0;
        double len2 = dx * dx + dy * dy;
        double r = Math.Max(0.5, thickness / 2);
        int minX = (int)Math.Floor(Math.Min(x0, x1) - r), maxX = (int)Math.Ceiling(Math.Max(x0, x1) + r);
        int minY = (int)Math.Floor(Math.Min(y0, y1) - r), maxY = (int)Math.Ceiling(Math.Max(y0, y1) + r);
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                double px = x + 0.5 - x0, py = y + 0.5 - y0;
                double t = len2 <= 1e-9 ? 0 : Math.Clamp((px * dx + py * dy) / len2, 0, 1);
                double qx = px - dx * t, qy = py - dy * t;
                double dist = Math.Sqrt(qx * qx + qy * qy);
                double cov = Math.Clamp(r + 0.5 - dist, 0, 1);
                if (!antiAlias) cov = cov >= 0.5 ? 1 : 0; // aliased: a pixel is in or out of the stroke
                if (cov > 0) Blend(dst, x, y, color, cov);
            }
        }
    }

    public static void FillPolygon(Surface dst, IReadOnlyList<(double X, double Y)> points, ColorBgra color)
    {
        if (points.Count < 3) return;
        double minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        int y0 = Math.Max(0, (int)Math.Floor(minY)), y1 = Math.Min(dst.Height - 1, (int)Math.Ceiling(maxY));
        var xs = new List<double>();
        for (int y = y0; y <= y1; y++)
        {
            xs.Clear();
            double sy = y + 0.5;
            for (int i = 0; i < points.Count; i++)
            {
                var a = points[i]; var b = points[(i + 1) % points.Count];
                if ((a.Y <= sy && b.Y > sy) || (b.Y <= sy && a.Y > sy))
                {
                    double t = (sy - a.Y) / (b.Y - a.Y);
                    xs.Add(a.X + (b.X - a.X) * t);
                }
            }
            xs.Sort();
            for (int i = 0; i + 1 < xs.Count; i += 2)
            {
                int lx = Math.Max(0, (int)Math.Ceiling(xs[i] - 0.5));
                int rx = Math.Min(dst.Width - 1, (int)Math.Floor(xs[i + 1] - 0.5));
                for (int x = lx; x <= rx; x++) Blend(dst, x, y, color);
                if (lx > 0 && xs[i] - 0.5 > lx - 1) Blend(dst, lx - 1, y, color, Math.Clamp(xs[i] - 0.5 - (lx - 1), 0, 1));
                if (rx + 1 < dst.Width) Blend(dst, rx + 1, y, color, Math.Clamp(rx + 0.5 - xs[i + 1] + 1, 0, 1));
            }
        }
    }

    public static void StrokePolygon(Surface dst, IReadOnlyList<(double X, double Y)> points, ColorBgra color, double thickness, bool antiAlias = true)
    {
        for (int i = 0; i < points.Count; i++)
        {
            var a = points[i]; var b = points[(i + 1) % points.Count];
            DrawLine(dst, a.X, a.Y, b.X, b.Y, color, thickness, antiAlias);
        }
    }

    public static void DrawText(Surface dst, string text, double x, double y, int scale, ColorBgra color,
        int outline = 0, ColorBgra? outlineColor = null, bool centered = false, bool shadow = false, ColorBgra? shadowColor = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        scale = Math.Max(1, scale);
        var lines = text.Replace("\r", string.Empty).Split('\n');
        int lineHeight = Font5x7.LineHeight(scale);
        for (int line = 0; line < lines.Length; line++)
        {
            string s = lines[line];
            int width = Font5x7.Measure(s, scale);
            double lx = centered ? x - width / 2.0 : x;
            double ly = y + line * lineHeight;
            if (shadow && shadowColor is { } sc)
                DrawTextLine(dst, s, lx + scale * 2, ly + scale * 2, scale, sc, 0, null);
            if (outline > 0 && outlineColor is { } oc)
            {
                for (int oy = -outline; oy <= outline; oy++)
                    for (int ox = -outline; ox <= outline; ox++)
                        if (ox != 0 || oy != 0)
                            DrawTextLine(dst, s, lx + ox * scale, ly + oy * scale, scale, oc, 0, null);
            }
            DrawTextLine(dst, s, lx, ly, scale, color, 0, null);
        }
    }

    private static void DrawTextLine(Surface dst, string text, double x, double y, int scale, ColorBgra color, int _, object? __)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            double gx = x + i * 6 * scale;
            for (int row = 0; row < Font5x7.Rows; row++)
            {
                for (int col = 0; col < 5; col++)
                {
                    if (!Font5x7.IsSet(c, row, col)) continue;
                    FillRect(dst, new RectI((int)Math.Round(gx + col * scale), (int)Math.Round(y + row * scale), scale, scale), color);
                }
            }
        }
    }

}
