using BitBrush.Core;
using BitBrush.Imaging;
using PluginsBitBrushLX.BoltBaitPack.Support;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Effects;

/// <summary>
/// The custom shapes shipped in BoltBait's pack (Paint.NET shape-tool XAML), drawn into the layer or the selection
/// bounds. Paint.NET lets the user drag these with its Shapes tool; BitBrushLX has no plugin hook for that tool, so the
/// pack exposes them as a render effect with the same draw modes (outline, filled, filled with outline).
/// </summary>
public sealed class ShapesEffect : BoltEffect
{
    private const int SubRows = 5;

    public ShapesEffect()
    {
        var names = ShapeGeometry.Library.Select(s => s.Name).ToArray();
        if (names.Length == 0) names = new[] { "(no shapes)" };
        Add(EffectProperty.Enum("Shape", "Shape", 0, names));
        Add(EffectProperty.Enum("DrawMode", "Draw mode", 2, "Outline", "Filled", "Filled with outline"));
        Add(EffectProperty.PaletteColorProperty("OutlineColor", "Outline colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.PaletteColorProperty("FillColor", "Fill colour", PaletteColor.Secondary).AsColorWheel());
        Add(EffectProperty.Int("BrushWidth", "Brush width", 2, 1, 100));
        Add(EffectProperty.Double("Size", "Size", 0.9, 0.05, 1.0, 0.01));
        Add(EffectProperty.Point("Center", "Position", 0, 0, PointSpace.Centered));
        Add(EffectProperty.Angle("Angle", "Rotation", 0.0));
        Add(EffectProperty.Bool("KeepAspect", "Keep aspect ratio", true));
        Add(EffectProperty.Bool("AntiAlias", "Anti-alias", true));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.shapes";
    public override string Name => "Shapes";
    public override string Category => "Render";
    public override string Description => "Draws one of BoltBait's custom shapes (vehicles, arrows, 3D solids, icons, stickers) outlined, filled or both.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        Copy(r);
        var library = ShapeGeometry.Library;
        if (roi.IsEmpty || library.Count == 0) { r.Progress?.Report(1); return; }

        var shape = library[Math.Clamp(r.Config.GetInt("Shape"), 0, library.Count - 1)];
        int mode = r.Config.GetInt("DrawMode");
        bool outline = mode != 1, fill = mode != 0;
        var outlineColor = r.Config.GetColor("OutlineColor");
        var fillColor = r.Config.GetColor("FillColor");
        double width = Math.Max(1, r.Config.GetInt("BrushWidth"));
        double size = Math.Clamp(r.Config.GetDouble("Size"), 0.01, 1.0);
        var center = r.Config.GetPoint("Center");
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180;
        bool keepAspect = r.Config.GetBool("KeepAspect");
        bool aa = r.Config.GetBool("AntiAlias");

        // Fit the shape's bounds into the scaled region, inset by half the brush so the outline is not clipped.
        double inset = outline ? width / 2 + 1 : 1;
        double boxW = Math.Max(1, roi.Width * size - 2 * inset), boxH = Math.Max(1, roi.Height * size - 2 * inset);
        double sw = Math.Max(1e-9, shape.MaxX - shape.MinX), sh = Math.Max(1e-9, shape.MaxY - shape.MinY);
        double sx = boxW / sw, sy = boxH / sh;
        if (keepAspect) sx = sy = Math.Min(sx, sy);
        double cx = roi.X + roi.Width / 2.0 + Math.Clamp(center.X, -1, 1) * roi.Width / 2.0;
        double cy = roi.Y + roi.Height / 2.0 + Math.Clamp(center.Y, -1, 1) * roi.Height / 2.0;
        double mx = (shape.MinX + shape.MaxX) / 2, my = (shape.MinY + shape.MaxY) / 2;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        (double X, double Y) Map((double X, double Y) p)
        {
            double x = (p.X - mx) * sx, y = (p.Y - my) * sy;
            return (cx + x * cos - y * sin, cy + x * sin + y * cos);
        }
        var contours = shape.Contours
            .Select(c => new ShapeContour(c.Points.Select(Map).ToList(), c.Closed, c.Filled))
            .ToList();

        float[]? fillMask = fill ? FillMask(contours, roi, shape.EvenOdd) : null;
        r.Progress?.Report(0.4);
        float[]? strokeMask = outline ? StrokeMask(contours, roi, width) : null;
        r.Progress?.Report(0.8);

        var dst = r.Destination;
        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            for (int x = roi.X; x < roi.Right; x++)
            {
                int i = (y - roi.Y) * roi.Width + (x - roi.X);
                var px = dst[x, y];
                if (fillMask is not null) px = Over(px, fillColor, Coverage(fillMask[i], aa));
                if (strokeMask is not null) px = Over(px, outlineColor, Coverage(strokeMask[i], aa));
                dst[x, y] = px;
            }
        }
        r.Progress?.Report(1);
    }

    private static double Coverage(float c, bool aa) => aa ? c : (c >= 0.5f ? 1 : 0);

    private static ColorBgra Over(ColorBgra under, ColorBgra color, double coverage)
    {
        if (coverage <= 0 || color.A == 0) return under;
        if (coverage < 1) color = color.WithAlpha((byte)Math.Clamp((int)Math.Round(color.A * coverage), 0, 255));
        return Compat.BlendOp(Compat.BlendMode.Normal, under, color);
    }

    /// <summary>Scanline fill with exact horizontal coverage and <see cref="SubRows"/> vertical samples per pixel.</summary>
    private static float[] FillMask(List<ShapeContour> contours, RectI roi, bool evenOdd)
    {
        var mask = new float[roi.Width * roi.Height];
        var edges = new List<(double X0, double Y0, double X1, double Y1, int Dir)>();
        foreach (var c in contours)
        {
            if (!c.Filled || c.Points.Count < 3) continue;
            for (int k = 0; k < c.Points.Count; k++)
            {
                var a = c.Points[k]; var b = c.Points[(k + 1) % c.Points.Count]; // fill always closes the figure
                if (a.Y == b.Y) continue;
                edges.Add(a.Y < b.Y ? (a.X, a.Y, b.X, b.Y, 1) : (b.X, b.Y, a.X, a.Y, -1));
            }
        }
        if (edges.Count == 0) return mask;

        var crossings = new List<(double X, int Dir)>();
        var row = new float[roi.Width];
        const float weight = 1f / SubRows;
        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            Array.Clear(row);
            bool any = false;
            for (int s = 0; s < SubRows; s++)
            {
                double sy = y + (s + 0.5) / SubRows;
                crossings.Clear();
                foreach (var e in edges)
                    if (sy >= e.Y0 && sy < e.Y1)
                        crossings.Add((e.X0 + (e.X1 - e.X0) * (sy - e.Y0) / (e.Y1 - e.Y0), e.Dir));
                if (crossings.Count < 2) continue;
                crossings.Sort((p, q) => p.X.CompareTo(q.X));
                int winding = 0;
                for (int k = 0; k + 1 < crossings.Count; k++)
                {
                    winding += crossings[k].Dir;
                    bool inside = evenOdd ? ((k + 1) & 1) == 1 : winding != 0;
                    if (!inside) continue;
                    AddSpan(row, crossings[k].X - roi.X, crossings[k + 1].X - roi.X, weight);
                    any = true;
                }
            }
            if (any) Array.Copy(row, 0, mask, (y - roi.Y) * roi.Width, roi.Width);
        }
        return mask;
    }

    private static void AddSpan(float[] row, double x0, double x1, float weight)
    {
        x0 = Math.Max(0, x0); x1 = Math.Min(row.Length, x1);
        if (x1 <= x0) return;
        int i0 = (int)Math.Floor(x0), i1 = (int)Math.Floor(x1);
        if (i0 == i1) { row[i0] += (float)(x1 - x0) * weight; return; }
        row[i0] += (float)(i0 + 1 - x0) * weight;
        for (int i = i0 + 1; i < i1 && i < row.Length; i++) row[i] += weight;
        if (i1 < row.Length) row[i1] += (float)(x1 - i1) * weight;
    }

    /// <summary>Round-capped, round-joined stroke coverage; overlapping segments take the maximum, so joins do not darken.</summary>
    private static float[] StrokeMask(List<ShapeContour> contours, RectI roi, double width)
    {
        var mask = new float[roi.Width * roi.Height];
        double r = Math.Max(0.5, width / 2);
        foreach (var c in contours)
        {
            int n = c.Points.Count;
            if (n == 0) continue;
            int segments = c.Closed ? n : n - 1;
            if (segments == 0) Segment(mask, roi, c.Points[0], c.Points[0], r);
            for (int k = 0; k < segments; k++) Segment(mask, roi, c.Points[k], c.Points[(k + 1) % n], r);
        }
        return mask;
    }

    private static void Segment(float[] mask, RectI roi, (double X, double Y) a, (double X, double Y) b, double r)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
        int minX = Math.Max(roi.X, (int)Math.Floor(Math.Min(a.X, b.X) - r - 1));
        int maxX = Math.Min(roi.Right - 1, (int)Math.Ceiling(Math.Max(a.X, b.X) + r + 1));
        int minY = Math.Max(roi.Y, (int)Math.Floor(Math.Min(a.Y, b.Y) - r - 1));
        int maxY = Math.Min(roi.Bottom - 1, (int)Math.Ceiling(Math.Max(a.Y, b.Y) + r + 1));
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                double px = x + 0.5 - a.X, py = y + 0.5 - a.Y;
                double t = len2 <= 1e-12 ? 0 : Math.Clamp((px * dx + py * dy) / len2, 0, 1);
                double qx = px - dx * t, qy = py - dy * t;
                float cov = (float)Math.Clamp(r + 0.5 - Math.Sqrt(qx * qx + qy * qy), 0, 1);
                int i = (y - roi.Y) * roi.Width + (x - roi.X);
                if (cov > mask[i]) mask[i] = cov;
            }
        }
    }
}
