using BitBrush.Core;
using BitBrush.Imaging;
using PluginsBitBrushLX.BoltBaitPack.Support;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Effects;

public sealed class RemoveDustEffect : BoltEffect
{
    public RemoveDustEffect() => Add(EffectProperty.Enum("Mode", "Mode", 0, "White specks", "Black specks"));
    public override string Id => "pluginsbitbrushlx.boltbait.removedust";
    public override string Name => "Remove Dust";
    public override string Category => "Photo";
    public override string Description => "Replaces isolated white or black specks with the darker/lighter neighbour on the other side.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        bool white = r.Config.GetInt("Mode") == 0;
        var src = r.Source; var dst = r.Destination;
        // Paint.NET blends the layer with a one-pixel shifted copy using Darken (white dust) or
        // Lighten (black dust); the darker/lighter neighbour wins and the speck disappears.
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = src[x, y];
                var n = src.GetPixel(x + 1, y);
                ColorBgra chosen;
                if (white)
                {
                    chosen = new ColorBgra(Math.Min(c.B, n.B), Math.Min(c.G, n.G), Math.Min(c.R, n.R), c.A);
                }
                else
                {
                    chosen = new ColorBgra(Math.Max(c.B, n.B), Math.Max(c.G, n.G), Math.Max(c.R, n.R), c.A);
                }
                dst[x, y] = chosen;
            }
        r.Progress?.Report(1);
    }
}

public sealed class GridCheckerboardEffect : BoltEffect
{
    public GridCheckerboardEffect()
    {
        Add(EffectProperty.Enum("Style", "Style", 0, "Grid", "Checkerboard"));
        Add(EffectProperty.Int("Size", "Size", 33, 1, 1000, "px"));
        Add(EffectProperty.Int("LineWidth", "Line width", 1, 1, 100, "px"));
        Add(EffectProperty.PaletteColorProperty("LineColor", "Line colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.Enum("SecondColorSource", "Second colour", 0, "Palette secondary", "Custom"));
        Add(EffectProperty.Color("SecondColor", "Secondary colour", ColorBgra.White).AsColorWheel());
        Add(EffectProperty.Bool("Swap", "Swap colours", false));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.gridcheckerboard";
    public override string Name => "Grid / Checkerboard";
    public override string Category => "Render";
    public override string Description => "Draws a square grid or checkerboard with a configurable cell and line width.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        int style = r.Config.GetInt("Style");
        int size = Math.Max(1, r.Config.GetInt("Size"));
        int line = Math.Max(1, r.Config.GetInt("LineWidth"));
        var c1 = r.Config.GetColor("LineColor").WithAlpha(255);
        var c2 = r.Config.GetInt("SecondColorSource") == 0 ? EffectEnvironment.SecondaryColor.WithAlpha(255) : r.Config.GetColor("SecondColor").WithAlpha(255);
        if (r.Config.GetBool("Swap")) (c1, c2) = (c2, c1);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                bool on = style == 0
                    ? (x % size) < line || (y % size) < line
                    : ((x / size) + (y / size)) % 2 == 0;
                r.Destination[x, y] = on ? c1 : c2;
            }
        r.Progress?.Report(1);
    }
}

public sealed class ComplementaryColorsEffect : BoltEffect
{
    public ComplementaryColorsEffect()
    {
        Add(EffectProperty.PaletteColorProperty("Color", "Primary colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.Bool("Swatches", "Large swatches", false));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.complementarycolors";
    public override string Name => "Complementary Colors";
    public override string Category => "Color";
    public override string Description => "Paints the primary colour and three complementary accent colours as a swatch reference.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        Copy(r);
        var primary = r.Config.GetColor("Color").WithAlpha(255);
        var hsv = PdnColor.ToHsv(primary);
        var comp1 = PdnColor.FromHsv((hsv.Hue + 180) % 360, hsv.Saturation, hsv.Value);
        var comp2 = PdnColor.FromHsv((hsv.Hue + 150) % 360, hsv.Saturation, hsv.Value);
        var comp3 = PdnColor.FromHsv((hsv.Hue + 210) % 360, hsv.Saturation, hsv.Value);
        bool big = r.Config.GetBool("Swatches");
        int x = roi.X + 5, y = roi.Y + 5;
        if (big)
        {
            Raster.FillRect(r.Destination, new RectI(x, y, 50, 50), primary);
            Raster.FillRect(r.Destination, new RectI(x + 95, y, 50, 50), comp1);
            Raster.FillRect(r.Destination, new RectI(x + 195, y, 50, 50), comp2);
            Raster.FillRect(r.Destination, new RectI(x + 255, y, 50, 50), comp3);
        }
        else
        {
            var colors = new[] { primary, comp1, comp2, comp3 };
            for (int i = 0; i < colors.Length; i++)
            {
                Raster.FillRect(r.Destination, new RectI(x + i * 70, y + 20, 60, 60), colors[i]);
                Raster.DrawRect(r.Destination, new RectI(x + i * 70, y + 20, 60, 60), ColorBgra.Black, 1);
            }
            Raster.DrawText(r.Destination, "PRIMARY", x, y, 1, ColorBgra.Black);
            Raster.DrawText(r.Destination, "COMPLEMENTARY", x, y + 90, 1, ColorBgra.Black);
        }
        r.Progress?.Report(1);
    }
}

public sealed class HsvGradientsEffect : BoltEffect
{
    public HsvGradientsEffect()
    {
        Add(EffectProperty.PaletteColorProperty("FromColor", "From colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.PaletteColorProperty("ToColor", "To colour", PaletteColor.Secondary).AsColorWheel());
        Add(EffectProperty.Bool("AlphaOnly", "Alpha only", false));
        Add(EffectProperty.Enum("Style", "Style", 0, "Vertical", "Horizontal", "Diagonal", "Diagonal (other)", "Radial corner", "Radial side", "Square", "Conical"));
        Add(EffectProperty.Enum("Interpolation", "Interpolation", 0, "RGB", "HSV (short)", "HSV (long)"));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.hsvgradients";
    public override string Name => "Gradient";
    public override string Category => "Render";
    public override string Description => "Fills the selection with a two-colour gradient in RGB or HSV, in eight geometric styles.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        var a = r.Config.GetColor("FromColor");
        var b = r.Config.GetColor("ToColor");
        bool alphaOnly = r.Config.GetBool("AlphaOnly");
        int style = r.Config.GetInt("Style");
        int interp = r.Config.GetInt("Interpolation");
        var ha = PdnColor.ToHsv(a); var hb = PdnColor.ToHsv(b);
        double cx = (roi.X + roi.Right) / 2.0, cy = (roi.Y + roi.Bottom) / 2.0;
        double maxR = Math.Max(1, Math.Min(roi.Width, roi.Height) / 2.0);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                double t = style switch
                {
                    1 => roi.Width <= 1 ? 0 : (x - roi.X) / (double)(roi.Width - 1),
                    2 => roi.Width + roi.Height <= 2 ? 0 : (x - roi.X + y - roi.Y) / (double)(roi.Width + roi.Height - 2),
                    3 => roi.Width + roi.Height <= 2 ? 0 : (x - roi.X + roi.Height - 1 - (y - roi.Y)) / (double)(roi.Width + roi.Height - 2),
                    4 => Math.Clamp(Math.Sqrt((x - roi.X) * (x - roi.X) + (y - roi.Y) * (y - roi.Y)) / Math.Max(1, Math.Sqrt(roi.Width * roi.Width + roi.Height * roi.Height)), 0, 1),
                    5 => Math.Clamp(Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / maxR, 0, 1),
                    6 => Math.Clamp(Math.Max(Math.Abs(x - cx), Math.Abs(y - cy)) / maxR, 0, 1),
                    7 => (Math.Atan2(y - cy, x - cx) + Math.PI) / (2 * Math.PI),
                    _ => roi.Height <= 1 ? 0 : (y - roi.Y) / (double)(roi.Height - 1),
                };
                t = Math.Clamp(t, 0, 1);
                ColorBgra c;
                if (alphaOnly) c = new ColorBgra(r.Source[x, y].B, r.Source[x, y].G, r.Source[x, y].R, (byte)Math.Round(a.A + (b.A - a.A) * t));
                else if (interp == 0) c = ColorBgra.Lerp(a, b, t);
                else
                {
                    int h = (int)Math.Round(ha.Hue + (hb.Hue - ha.Hue + (Math.Abs(hb.Hue - ha.Hue) > 180 ? (hb.Hue < ha.Hue ? 360 : -360) : 0)) * t);
                    c = PdnColor.FromHsv(h, (int)Math.Round(ha.Saturation + (hb.Saturation - ha.Saturation) * t), (int)Math.Round(ha.Value + (hb.Value - ha.Value) * t));
                    c = c.WithAlpha((byte)Math.Round(a.A + (b.A - a.A) * t));
                }
                r.Destination[x, y] = c;
            }
        r.Progress?.Report(1);
    }
}

public sealed class PolygonStarsEffect : BoltEffect
{
    public PolygonStarsEffect()
    {
        Add(EffectProperty.Int("Points", "Points", 5, 3, 100));
        Add(EffectProperty.Int("LineWidth", "Line width", 2, 1, 100));
        Add(EffectProperty.Bool("AntiAlias", "Anti-alias", true));
        Add(EffectProperty.Double("InnerRadius", "Inner radius", 0.0, 0.0, 1.0, 0.01));
        Add(EffectProperty.PaletteColorProperty("Color", "Colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.Double("OuterRadius", "Outer radius", 0.9, 0.01, 1.0, 0.01));
        Add(EffectProperty.Angle("Angle", "Angle", 90.0));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.polygonstars";
    public override string Name => "Polygon / Stars";
    public override string Category => "Render";
    public override string Description => "Draws a polygon, star or sunburst from evenly spaced radii.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        Copy(r);
        int points = r.Config.GetInt("Points");
        double inner = r.Config.GetDouble("InnerRadius");
        double outer = r.Config.GetDouble("OuterRadius");
        double angle = r.Config.GetDouble("Angle");
        var color = r.Config.GetColor("Color").WithAlpha(255);
        bool antiAlias = r.Config.GetBool("AntiAlias");
        double cx = (roi.X + roi.Right) / 2.0, cy = (roi.Y + roi.Bottom) / 2.0;
        double radius = Math.Min(roi.Width, roi.Height) / 2.0 * outer;
        var pts = new List<(double X, double Y)>();
        for (int i = 0; i < points * 2; i++)
        {
            double rad = (angle + 360.0 * i / (points * 2)) * Math.PI / 180.0;
            double rr = i % 2 == 0 ? radius : radius * inner;
            pts.Add((cx + Math.Cos(rad) * rr, cy + Math.Sin(rad) * rr));
        }
        if (inner <= 0.001)
        {
            for (int i = 0; i < points; i++)
            {
                double rad = (angle + 360.0 * i / points) * Math.PI / 180.0;
                Raster.DrawLine(r.Destination, cx, cy, cx + Math.Cos(rad) * radius, cy + Math.Sin(rad) * radius, color, r.Config.GetInt("LineWidth"), antiAlias);
            }
        }
        else Raster.StrokePolygon(r.Destination, pts, color, r.Config.GetInt("LineWidth"), antiAlias);
        r.Progress?.Report(1);
    }
}

public sealed class DimensionsEffect : BoltEffect
{
    public DimensionsEffect()
    {
        Add(EffectProperty.Point("Start", "Start", -0.9, 0, PointSpace.Centered));
        Add(EffectProperty.Point("End", "End", 0.9, 0, PointSpace.Centered));
        Add(EffectProperty.Int("ArrowSize", "Arrow size", 3, 1, 100));
        Add(EffectProperty.PaletteColorProperty("Color", "Colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.Text("Label", "Label", ""));
        Add(EffectProperty.Bool("RotateText", "Rotate text", true));
        Add(EffectProperty.Bool("ExtensionLines", "Extension lines", true));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.dimensions";
    public override string Name => "Dimensions";
    public override string Category => "Render";
    public override string Description => "Draws a measured dimension line with arrowheads and an optional label.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        Copy(r);
        var a = r.Config.GetPoint("Start"); var b = r.Config.GetPoint("End");
        a = new PointD(Math.Clamp(a.X, -1, 1), Math.Clamp(a.Y, -1, 1));
        b = new PointD(Math.Clamp(b.X, -1, 1), Math.Clamp(b.Y, -1, 1));
        int x1 = (int)Math.Round((a.X + 1) / 2 * roi.Width + roi.X), y1 = (int)Math.Round((a.Y + 1) / 2 * roi.Height + roi.Y);
        int x2 = (int)Math.Round((b.X + 1) / 2 * roi.Width + roi.X), y2 = (int)Math.Round((b.Y + 1) / 2 * roi.Height + roi.Y);
        int arrow = r.Config.GetInt("ArrowSize");
        var color = r.Config.GetColor("Color").WithAlpha(255);
        Raster.DrawLine(r.Destination, x1, y1, x2, y2, color, Math.Max(1, arrow / 2));
        var ux = x2 - x1; var uy = y2 - y1; double len = Math.Sqrt(ux * ux + uy * uy); if (len < 1) len = 1;
        double nx = -uy / len, ny = ux / len;
        Raster.FillPolygon(r.Destination, new[] { ((double)x1, (double)y1), (x1 + ux / len * arrow * 2 + nx * arrow, y1 + uy / len * arrow * 2 + ny * arrow), (x1 + ux / len * arrow * 2 - nx * arrow, y1 + uy / len * arrow * 2 - ny * arrow) }, color);
        Raster.FillPolygon(r.Destination, new[] { ((double)x2, (double)y2), (x2 - ux / len * arrow * 2 + nx * arrow, y2 - uy / len * arrow * 2 + ny * arrow), (x2 - ux / len * arrow * 2 - nx * arrow, y2 - uy / len * arrow * 2 - ny * arrow) }, color);
        if (r.Config.GetBool("ExtensionLines"))
        {
            double nx2 = -uy / len, ny2 = ux / len;
            Raster.DrawLine(r.Destination, x1 - nx2 * arrow * 2, y1 - ny2 * arrow * 2, x1 + nx2 * arrow * 2, y1 + ny2 * arrow * 2, color, 1);
            Raster.DrawLine(r.Destination, x2 - nx2 * arrow * 2, y2 - ny2 * arrow * 2, x2 + nx2 * arrow * 2, y2 + ny2 * arrow * 2, color, 1);
        }
        string label = r.Config.GetString("Label");
        if (label.Length == 0) label = $"{Math.Round(len)} px";
        DrawLabel(r.Destination, label, x1, y1, x2, y2, Math.Max(2, (arrow + 1) / 2), color, r.Config.GetBool("RotateText"));
        r.Progress?.Report(1);
    }

    /// <summary>
    /// Draws the label centred just above the middle of the dimension line, with a one-dot halo in a colour that
    /// contrasts with the label so it stays readable over the line and the picture. With <paramref name="rotate"/>
    /// the label runs along the line, turned so it never reads upside down.
    /// </summary>
    private static void DrawLabel(Surface dst, string label, int x1, int y1, int x2, int y2, int scale, ColorBgra color, bool rotate)
    {
        int luma = (color.R * 299 + color.G * 587 + color.B * 114) / 1000;
        var halo = luma < 128 ? ColorBgra.White : ColorBgra.Black;
        int pad = scale;
        int tw = Font5x7.Measure(label, scale) + 2 * pad, th = Font5x7.LineHeight(scale) + 2 * pad;
        using var text = new Surface(tw, th);
        Raster.DrawText(text, label, pad, pad, scale, color, 1, halo);

        double angle = rotate ? Math.Atan2(y2 - y1, x2 - x1) : 0;
        if (angle > Math.PI / 2) angle -= Math.PI;
        else if (angle < -Math.PI / 2) angle += Math.PI;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        // The label's centre sits half its height (plus a gap) off the line, on the "up" side of the text.
        double off = th / 2.0 + scale;
        double cx = (x1 + x2) / 2.0 + sin * off, cy = (y1 + y2) / 2.0 - cos * off;
        double hw = tw / 2.0, hh = th / 2.0;
        double ex = Math.Abs(cos) * hw + Math.Abs(sin) * hh, ey = Math.Abs(sin) * hw + Math.Abs(cos) * hh;
        int minX = Math.Max(0, (int)Math.Floor(cx - ex)), maxX = Math.Min(dst.Width - 1, (int)Math.Ceiling(cx + ex));
        int minY = Math.Max(0, (int)Math.Floor(cy - ey)), maxY = Math.Min(dst.Height - 1, (int)Math.Ceiling(cy + ey));
        for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
                double u = dx * cos + dy * sin + hw - 0.5, v = -dx * sin + dy * cos + hh - 0.5;
                if (u < -0.5 || v < -0.5 || u > tw - 0.5 || v > th - 0.5) continue;
                var c = angle == 0 ? text[Math.Clamp((int)Math.Round(u), 0, tw - 1), Math.Clamp((int)Math.Round(v), 0, th - 1)]
                                   : Compat.GetBilinearSample(text, (float)u, (float)v);
                if (c.A != 0) dst[x, y] = Compat.BlendOp(Compat.BlendMode.Normal, dst[x, y], c);
            }
    }
}

public sealed class LevelHorizonEffect : BoltEffect
{
    public LevelHorizonEffect()
    {
        Add(EffectProperty.Point("UpperLeft", "Horizon start", -0.9, -0.33, PointSpace.Centered));
        Add(EffectProperty.Point("LowerRight", "Horizon end", 0.9, -0.33, PointSpace.Centered));
        Add(EffectProperty.Double("Zoom", "Zoom", 1.0, 0.06, 16.0, 0.01));
        Add(EffectProperty.Bool("PreserveBG", "Preserve background", false));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.levelhorizon";
    public override string Name => "Level Horizon / Plumb Bob";
    public override string Category => "Photo";
    public override string Description => "Rotates and zooms the picture so the line you draw becomes level or plumb.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        Copy(r);
        var a = r.Config.GetPoint("UpperLeft"); var b = r.Config.GetPoint("LowerRight");
        a = new PointD(Math.Clamp(a.X, -1, 1), Math.Clamp(a.Y, -1, 1));
        b = new PointD(Math.Clamp(b.X, -1, 1), Math.Clamp(b.Y, -1, 1));
        double x1 = (a.X + 1) / 2 * roi.Width + roi.X, y1 = (a.Y + 1) / 2 * roi.Height + roi.Y;
        double x2 = (b.X + 1) / 2 * roi.Width + roi.X, y2 = (b.Y + 1) / 2 * roi.Height + roi.Y;
        double angle = Math.Atan2(x2 - x1, y2 - y1) * 180 / Math.PI - 90;
        if (angle <= -45 || angle >= 45) angle += 90;
        double rad = -angle * Math.PI / 180, cos = Math.Cos(rad), sin = Math.Sin(rad);
        double cx = (roi.X + roi.Right) / 2.0, cy = (roi.Y + roi.Bottom) / 2.0;
        double zoom = Math.Max(0.01, r.Config.GetDouble("Zoom"));
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                double dx = (x - cx) / zoom, dy = (y - cy) / zoom;
                double sx = cx + dx * cos - dy * sin, sy = cy + dx * sin + dy * cos;
                var c = Compat.GetBilinearSample(r.Source, (float)sx, (float)sy);
                if (c.A == 0 && r.Config.GetBool("PreserveBG")) c = r.Source[x, y];
                r.Destination[x, y] = c;
            }
        r.Progress?.Report(1);
    }
}

public sealed class LandscapeEffect : BoltEffect
{
    public LandscapeEffect()
    {
        Add(EffectProperty.Point("Horizon", "Position of horizon", 0, -0.25, PointSpace.Centered));
        Add(EffectProperty.Int("Sky", "Sky strength", 50, 0, 100));
        Add(EffectProperty.Int("Grass", "Grass strength", 50, 0, 100));
        Add(EffectProperty.Int("Sharpen", "Sharpen", 100, 0, 200));
        Add(EffectProperty.Int("Saturation", "Saturation", 50, 0, 100));
        Add(EffectProperty.Int("DynamicRange", "Dynamic range", 50, 0, 100));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.landscape";
    public override string Name => "Sharpen Landscape";
    public override string Category => "Photo";
    public override string Description => "Warms the sky, greens the ground, sharpens and adds saturation and dynamic range to a landscape.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        int horizon = (int)Math.Round((r.Config.GetPoint("Horizon").Y + 1) / 2 * roi.Height + roi.Y);
        int sky = r.Config.GetInt("Sky"), grass = r.Config.GetInt("Grass");
        int sharpen = r.Config.GetInt("Sharpen");
        double sat = (100 + r.Config.GetInt("Saturation") * 3) / 100.0;
        int dyn = r.Config.GetInt("DynamicRange");
        using var sharp = new Surface(r.Source.Width, r.Source.Height);
        if (sharpen > 0) Classic.Sharpen(r.Source, sharp, roi, Math.Clamp(sharpen / 10, 1, 20), r.CancellationToken);
        else sharp.CopyPixelsFrom(r.Source);
        var skyColor = new ColorBgra(0, 128, 255, 255);
        var grassColor = new ColorBgra(0, 128, 0, 255);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = sharp[x, y];
                double t = y < horizon ? sky / 100.0 * (1.0 - y / (double)Math.Max(1, horizon)) : grass / 100.0 * ((y - horizon) / (double)Math.Max(1, roi.Bottom - horizon));
                var tint = y < horizon ? skyColor : grassColor;
                c = ColorBgra.Lerp(c, tint, Math.Clamp(t * 0.35, 0, 1));
                c = PdnColor.SetHueSaturationLightness(c, 0, sat, 0);
                if (dyn > 0) c = ColorBgra.Lerp(c, PdnColor.SetHueSaturationLightness(c, 0, 1.0 + dyn / 100.0, 0), dyn / 100.0);
                r.Destination[x, y] = c;
            }
        r.Progress?.Report(1);
    }
}

public sealed class FloydSteinbergEffect : BoltEffect
{
    private static readonly string[] PaletteNames = { "Black & white", "4 shades of gray", "8 shades of gray", "4 colours CMYK", "16 colour Windows", "16 colour custom", "Pebble Time 64", "Black & white plus one", "Current palette" };
    private static readonly string[] MethodNames = { "Floyd–Steinberg (1/16)", "Custom (1/32)" };

    public FloydSteinbergEffect()
    {
        Add(EffectProperty.Enum("Palette", "Palette", 0, PaletteNames));
        Add(EffectProperty.Enum("Method", "Dithering method", 0, MethodNames));
        Add(EffectProperty.Int("Brightness", "Brightness", 0, -100, 100));
        Add(EffectProperty.Int("Contrast", "Contrast", 0, -100, 100));
        Add(EffectProperty.Color("CustomColor", "Custom colour", new ColorBgra(0, 0, 255, 255)).AsColorWheel());
        Add(EffectProperty.Int("CustomColors", "Colours from current palette", 4, 2, 96));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.floydsteinberg";
    public override string Name => "Floyd-Steinberg Dithering";
    public override string Category => "Stylize";
    public override string Description => "Reduces the picture to a fixed palette with Floyd–Steinberg error diffusion.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        using var stage = new Surface(r.Source.Width, r.Source.Height);
        Compat.BrightnessContrast(r.Source, stage, roi, r.Config.GetInt("Brightness"), r.Config.GetInt("Contrast"));
        var palette = BuildPalette(r.Config.GetInt("Palette"), r.Config.GetColor("CustomColor").WithAlpha(255), r.Config.GetInt("CustomColors"));
        double diffusion = r.Config.GetInt("Method") == 0 ? 1.0 : 0.5;
        int w = r.Source.Width, h = r.Source.Height;
        var pixels = new double[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = stage[x, y];
                int i = (y * w + x) * 4;
                pixels[i] = c.B; pixels[i + 1] = c.G; pixels[i + 2] = c.R; pixels[i + 3] = c.A;
            }
        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            if (r.CancellationToken.IsCancellationRequested) return;
            for (int x = roi.X; x < roi.Right; x++)
            {
                int i = (y * w + x) * 4;
                var old = new ColorBgra((byte)Math.Clamp(pixels[i], 0, 255), (byte)Math.Clamp(pixels[i + 1], 0, 255), (byte)Math.Clamp(pixels[i + 2], 0, 255), (byte)Math.Clamp(pixels[i + 3], 0, 255));
                var near = Nearest(palette, old);
                r.Destination[x, y] = near.WithAlpha(old.A);
                double eb = old.B - near.B, eg = old.G - near.G, er = old.R - near.R;
                Diffuse(pixels, w, h, x + 1, y, eb, eg, er, 7.0 / 16 * diffusion);
                Diffuse(pixels, w, h, x - 1, y + 1, eb, eg, er, 3.0 / 16 * diffusion);
                Diffuse(pixels, w, h, x, y + 1, eb, eg, er, 5.0 / 16 * diffusion);
                Diffuse(pixels, w, h, x + 1, y + 1, eb, eg, er, 1.0 / 16 * diffusion);
            }
        }
        r.Progress?.Report(1);
    }

    private static void Diffuse(double[] p, int w, int h, int x, int y, double b, double g, double rr, double f)
    {
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
        int i = (y * w + x) * 4;
        p[i] += b * f; p[i + 1] += g * f; p[i + 2] += rr * f;
    }

    private static ColorBgra Nearest(IReadOnlyList<ColorBgra> palette, ColorBgra c)
    {
        ColorBgra best = palette[0];
        int bd = int.MaxValue;
        foreach (var p in palette)
        {
            int dr = p.R - c.R, dg = p.G - c.G, db = p.B - c.B;
            int d = dr * dr + dg * dg + db * db;
            if (d < bd) { bd = d; best = p; }
        }
        return best;
    }

    private static ColorBgra[] BuildPalette(int which, ColorBgra custom, int count)
    {
        switch (which)
        {
            case 0: return new[] { ColorBgra.Black, ColorBgra.White };
            case 1: return new[] { 0, 85, 170, 255 }.Select(v => new ColorBgra((byte)v, (byte)v, (byte)v, 255)).ToArray();
            case 2: return new[] { 0, 36, 73, 109, 146, 182, 219, 255 }.Select(v => new ColorBgra((byte)v, (byte)v, (byte)v, 255)).ToArray();
            case 3: return new[] { ColorBgra.Black, new ColorBgra(255, 255, 0, 255), new ColorBgra(255, 0, 255, 255), new ColorBgra(0, 255, 255, 255) };
            case 6: return Enumerable.Range(0, 64).Select(i => new ColorBgra((byte)((i & 3) * 85), (byte)(((i >> 2) & 3) * 85), (byte)(((i >> 4) & 3) * 85), 255)).ToArray();
            case 7: return new[] { ColorBgra.Black, ColorBgra.White, custom };
            case 8: return new[] { EffectEnvironment.PrimaryColor, EffectEnvironment.SecondaryColor, ColorBgra.Black, ColorBgra.White, custom }.Take(Math.Clamp(count, 2, 96)).ToArray();
            default:
                return new[]
                {
                    ColorBgra.Black, new ColorBgra(128, 0, 0, 255), new ColorBgra(0, 128, 0, 255), new ColorBgra(128, 128, 0, 255),
                    new ColorBgra(0, 0, 128, 255), new ColorBgra(128, 0, 128, 255), new ColorBgra(0, 128, 128, 255), new ColorBgra(192, 192, 192, 255),
                    new ColorBgra(128, 128, 128, 255), new ColorBgra(255, 0, 0, 255), new ColorBgra(0, 255, 0, 255), new ColorBgra(255, 255, 0, 255),
                    new ColorBgra(0, 0, 255, 255), new ColorBgra(255, 0, 255, 255), new ColorBgra(0, 255, 255, 255), ColorBgra.White,
                };
        }
    }
}

public sealed class BurninateEffect : BoltEffect
{
    public BurninateEffect()
    {
        Add(EffectProperty.Int("Scale", "Scale", 250, 2, 1000));
        Add(EffectProperty.Double("Roughness", "Roughness", 0.5, 0.0, 1.0, 0.01));
        Add(EffectProperty.Enum("Style", "Style", 0, "Normal flames", "Transparent flames", "Fog / smoke", "Transparent smoke / steam"));
        Add(EffectProperty.Action("Seed", "Randomize"));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.burninate";
    public override string Name => "Flames";
    public override string Category => "Render";
    public override string Description => "Renders flames, smoke or fog from the layer's brightness and a seeded cloud field.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        int scale = r.Config.GetInt("Scale");
        double rough = r.Config.GetDouble("Roughness");
        int style = r.Config.GetInt("Style");
        int seed = r.Config.GetInt("Seed");
        var noise = new EffectMath.NoiseField(seed, 4096);
        int octaves = 2 + (int)(rough * 5);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = r.Source[x, y];
                double gray = (c.R + c.G + c.B) / 765.0;
                double n = noise.Fractal(x / (double)scale, y / (double)scale, octaves, 0.5 + rough * 0.4);
                double v = Math.Clamp(gray * 0.4 + n * 0.9, 0, 1);
                if (style >= 2)
                {
                    byte g = (byte)(v * 255);
                    byte a = style == 3 ? (byte)(v * 255) : (byte)255;
                    r.Destination[x, y] = new ColorBgra(g, g, g, a);
                }
                else
                {
                    double rr = v, gg = Math.Clamp(2.2173 * v - 1.2173, 0, 1), bb = Math.Clamp(5.0 * v - 4.0, 0, 1);
                    byte a = style == 1 ? (byte)(n * 255) : (byte)255;
                    r.Destination[x, y] = new ColorBgra((byte)(bb * 255), (byte)(gg * 255), (byte)(rr * 255), a);
                }
            }
        r.Progress?.Report(1);
    }
}

public sealed class CalendarEffect : BoltEffect
{
    public CalendarEffect()
    {
        Add(EffectProperty.Int("Month", "Month", DateTime.Now.Month, 1, 12));
        Add(EffectProperty.Int("Year", "Year", DateTime.Now.Year, 1900, 2100));
        Add(EffectProperty.Int("FontSize", "Font size", 16, 8, 72));
        Add(EffectProperty.Int("LineWidth", "Line width", 1, 1, 10));
        Add(EffectProperty.Bool("Surrounding", "Show surrounding days", true));
        Add(EffectProperty.Bool("ShortLabels", "Short weekday labels", false));
        Add(EffectProperty.Bool("HorizontalLines", "Horizontal lines", true));
        Add(EffectProperty.Bool("VerticalLines", "Vertical lines", true));
        Add(EffectProperty.Bool("MondayFirst", "Monday starts the week", false));
        Add(EffectProperty.Bool("RedWeekends", "Red weekends", true));
        Add(EffectProperty.Bool("AlignLeft", "Align left", false));
        Add(EffectProperty.Bool("MaintainBackground", "Maintain background", true));
        Add(EffectProperty.Text("SpecialDates", "Special dates (yyyy-MM-dd, label; ...)", ""));
        Add(EffectProperty.Int("SpecialFontSize", "Special font size", 12, 8, 72));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.calendar";
    public override string Name => "Calendar";
    public override string Category => "Render";
    public override string Description => "Draws a month calendar on the layer, with optional weekend colour, grid lines and special dates.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        if (r.Config.GetBool("MaintainBackground")) Copy(r); else r.Destination.Fill(roi, ColorBgra.White);
        int month = Math.Clamp(r.Config.GetInt("Month"), 1, 12);
        int year = Math.Clamp(r.Config.GetInt("Year"), 1900, 2100);
        int fontSize = r.Config.GetInt("FontSize");
        // A 5×7 dot glyph at scale s is 7·s pixels tall, about the cap height of an 8·s pixel font.
        int scale = Math.Max(1, (int)Math.Round(fontSize / 8.0));
        int lineWidth = r.Config.GetInt("LineWidth");
        bool monday = r.Config.GetBool("MondayFirst");
        bool red = r.Config.GetBool("RedWeekends");
        bool horiz = r.Config.GetBool("HorizontalLines"), vert = r.Config.GetBool("VerticalLines");
        bool shortLabels = r.Config.GetBool("ShortLabels");
        bool surrounding = r.Config.GetBool("Surrounding");
        bool alignLeft = r.Config.GetBool("AlignLeft");
        int specialSize = Math.Max(1, (int)Math.Round(r.Config.GetInt("SpecialFontSize") / 8.0));
        var black = ColorBgra.Black; var redColor = new ColorBgra(0, 0, 200, 255);
        // Eight rows: the title, the weekday names, then six weeks.
        int cellW = roi.Width / 7, cellH = Math.Max(Font5x7.LineHeight(scale) + 4, roi.Height / 8);
        string title = new DateTime(year, month, 1).ToString("MMMM yyyy").ToUpperInvariant();
        Raster.DrawText(r.Destination, title, roi.X + roi.Width / 2.0, roi.Y + Math.Max(2, (cellH - Font5x7.LineHeight(scale + 1)) / 2), scale + 1, black, centered: true);
        string[] days = shortLabels
            ? (monday ? new[] { "M", "T", "W", "T", "F", "S", "S" } : new[] { "S", "M", "T", "W", "T", "F", "S" })
            : (monday ? new[] { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" } : new[] { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" });
        for (int i = 0; i < 7; i++)
        {
            int cx = alignLeft ? roi.X + i * cellW + 2 : roi.X + i * cellW + cellW / 2;
            bool weekendColumn = monday ? i >= 5 : i == 0 || i == 6;
            Raster.DrawText(r.Destination, days[i], cx, roi.Y + cellH + (cellH - Font5x7.LineHeight(scale)) / 2, scale, red && weekendColumn ? redColor : black, centered: !alignLeft);
        }
        if (horiz)
            for (int i = 0; i <= 8; i++) Raster.FillRect(r.Destination, new RectI(roi.X, roi.Y + i * cellH, roi.Width, lineWidth), black);
        if (vert)
            for (int i = 0; i <= 7; i++)
            {
                // The outer frame spans the title row too; the column dividers start below it.
                int y0 = i == 0 || i == 7 ? roi.Y : roi.Y + cellH;
                Raster.FillRect(r.Destination, new RectI(roi.X + i * cellW, y0, lineWidth, roi.Y + cellH * 8 - y0), black);
            }
        var first = new DateTime(year, month, 1);
        int offset = monday ? ((int)first.DayOfWeek + 6) % 7 : (int)first.DayOfWeek;
        int daysInMonth = DateTime.DaysInMonth(year, month);
        var special = ParseSpecial(r.Config.GetString("SpecialDates"));
        if (surrounding)
        {
            var prev = first.AddDays(-1);
            for (int i = offset - 1; i >= 0; i--)
            {
                int cx = alignLeft ? roi.X + i * cellW + 2 : roi.X + i * cellW + cellW / 2;
                Raster.DrawText(r.Destination, prev.Day.ToString(), cx, roi.Y + 2 * cellH + 4, scale, new ColorBgra(150, 150, 150, 255), centered: !alignLeft);
                prev = prev.AddDays(-1);
            }
            var next = first.AddMonths(1);
            int total = offset + daysInMonth;
            for (int i = total; i < 42; i++)
            {
                int col = i % 7, row = i / 7;
                int cx = alignLeft ? roi.X + col * cellW + 2 : roi.X + col * cellW + cellW / 2;
                Raster.DrawText(r.Destination, next.Day.ToString(), cx, roi.Y + (row + 2) * cellH + 4, scale, new ColorBgra(150, 150, 150, 255), centered: !alignLeft);
                next = next.AddDays(1);
            }
        }
        for (int day = 1; day <= daysInMonth; day++)
        {
            int idx = offset + day - 1;
            int col = idx % 7, row = idx / 7;
            int cx = alignLeft ? roi.X + col * cellW + 2 : roi.X + col * cellW + cellW / 2;
            int cy = roi.Y + (row + 2) * cellH + 4;
            bool weekend = monday ? col >= 5 : col == 0 || col == 6;
            var c = red && weekend ? redColor : black;
            Raster.DrawText(r.Destination, day.ToString(), cx, cy, scale, c, centered: !alignLeft);
            var date = new DateTime(year, month, day);
            if (special.TryGetValue(date, out var label))
                Raster.DrawText(r.Destination, label.Length > 8 ? label[..8] : label, roi.X + col * cellW + 2, cy + Font5x7.LineHeight(scale), specialSize, c);
        }
        r.Progress?.Report(1);
    }

    private static Dictionary<DateTime, string> ParseSpecial(string text)
    {
        var result = new Dictionary<DateTime, string>();
        foreach (var part in text.Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var bits = part.Split(',', 2);
            if (bits.Length != 2) continue;
            string when = bits[0].Trim();
            // The documented form is yyyy-MM-dd; other forms are read in the invariant culture, never the user's locale.
            if (DateTime.TryParseExact(when, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
                || DateTime.TryParse(when, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d))
                result[d.Date] = bits[1].Trim();
        }
        return result;
    }
}

public sealed class MemeMakerEffect : BoltEffect
{
    public MemeMakerEffect()
    {
        Add(EffectProperty.Text("TopText", "Top text", "ENTER TOP TEXT HERE"));
        Add(EffectProperty.Int("TopSize", "Top size", 36, 10, 255));
        Add(EffectProperty.Text("BottomText", "Bottom text", "ENTER BOTTOM TEXT HERE"));
        Add(EffectProperty.Int("BottomSize", "Bottom size", 36, 10, 255));
        Add(EffectProperty.Bool("AllCaps", "All caps", true));
        Add(EffectProperty.Bool("Centered", "Centered", true));
        Add(EffectProperty.Color("TextColor", "Text colour", ColorBgra.White).AsColorWheel());
        Add(EffectProperty.Color("OutlineColor", "Outline colour", ColorBgra.Black).AsColorWheel());
        Add(EffectProperty.Bool("SwapColors", "Swap colours", false));
        Add(EffectProperty.Bool("Shadow", "Shadow", true));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.mememaker";
    public override string Name => "Meme Maker";
    public override string Category => "Photo";
    public override string Description => "Places classic outlined top and bottom meme text on the layer.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        Copy(r);
        string top = r.Config.GetString("TopText"), bottom = r.Config.GetString("BottomText");
        if (r.Config.GetBool("AllCaps")) { top = top.ToUpperInvariant(); bottom = bottom.ToUpperInvariant(); }
        var textColor = r.Config.GetColor("TextColor").WithAlpha(255);
        var outlineColor = r.Config.GetColor("OutlineColor").WithAlpha(255);
        if (r.Config.GetBool("SwapColors")) (textColor, outlineColor) = (outlineColor, textColor);
        bool centered = r.Config.GetBool("Centered");
        bool shadow = r.Config.GetBool("Shadow");
        int topScale = Math.Max(1, r.Config.GetInt("TopSize") / 12);
        int bottomScale = Math.Max(1, r.Config.GetInt("BottomSize") / 12);
        // Keep the outline (one dot all round) and the shadow (two dots down and right) inside the picture; the
        // bottom block is lifted by its full height, so multi-line bottom text stays on the canvas.
        if (!string.IsNullOrWhiteSpace(top))
            Raster.DrawText(r.Destination, top, centered ? roi.X + roi.Width / 2.0 : roi.X + 4 + topScale, roi.Y + 4 + topScale, topScale, textColor, 1, outlineColor, centered, shadow, outlineColor);
        if (!string.IsNullOrWhiteSpace(bottom))
        {
            int lines = bottom.Replace("\r", string.Empty).Split('\n').Length;
            double below = (shadow ? 2 : 1) * bottomScale + 4;
            Raster.DrawText(r.Destination, bottom, centered ? roi.X + roi.Width / 2.0 : roi.X + 4 + bottomScale, roi.Bottom - lines * Font5x7.LineHeight(bottomScale) - below, bottomScale, textColor, 1, outlineColor, centered, shadow, outlineColor);
        }
        r.Progress?.Report(1);
    }
}

public sealed class SeamCarvingVerticalEffect : BoltEffect
{
    public SeamCarvingVerticalEffect() => Add(EffectProperty.Int("Amount", "Amount to cut", 1, 0, 200));
    public override string Id => "pluginsbitbrushlx.boltbait.seamcarving.vertical";
    public override string Name => "Seam Carving - Vertical";
    public override string Category => "Photo";
    public override string Description => "Removes vertical seams of least visual energy, shrinking the picture horizontally.";
    public override void Render(EffectRenderRequest r)
    {
        SeamCarver.Carve(r, vertical: true);
        r.Progress?.Report(1);
    }
}

public sealed class SeamCarvingHorizontalEffect : BoltEffect
{
    public SeamCarvingHorizontalEffect() => Add(EffectProperty.Int("Amount", "Amount to cut", 1, 0, 200));
    public override string Id => "pluginsbitbrushlx.boltbait.seamcarving.horizontal";
    public override string Name => "Seam Carving - Horizontal";
    public override string Category => "Photo";
    public override string Description => "Removes horizontal seams of least visual energy, shrinking the picture vertically.";
    public override void Render(EffectRenderRequest r)
    {
        SeamCarver.Carve(r, vertical: false);
        r.Progress?.Report(1);
    }
}

internal static class SeamCarver
{
    public static void Carve(EffectRenderRequest r, bool vertical)
    {
        var roi = r.Roi.Intersect(r.Source.Bounds);
        int amount = Math.Min(r.Config.GetInt("Amount"), vertical ? r.Source.Width - 1 : r.Source.Height - 1);
        using var current = r.Source.Clone();
        for (int n = 0; n < amount; n++)
        {
            if (r.CancellationToken.IsCancellationRequested) return;
            if (vertical) RemoveVerticalSeam(current, r.CancellationToken);
            else RemoveHorizontalSeam(current, r.CancellationToken);
        }
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
                r.Destination[x, y] = current[x, y];
    }

    private static void RemoveVerticalSeam(Surface s, CancellationToken ct)
    {
        int w = s.Width, h = s.Height;
        var energy = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = s[x, y];
                int v = c.R + c.G + c.B;
                int e = 0;
                if (x > 0) { var l = s[x - 1, y]; e += Math.Abs(v - (l.R + l.G + l.B)); }
                if (x < w - 1) { var rr = s[x + 1, y]; e += Math.Abs(v - (rr.R + rr.G + rr.B)); }
                energy[y * w + x] = e;
            }
        var cost = new int[w * h];
        for (int x = 0; x < w; x++) cost[x] = energy[x];
        for (int y = 1; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int best = cost[(y - 1) * w + x];
                if (x > 0) best = Math.Min(best, cost[(y - 1) * w + x - 1]);
                if (x < w - 1) best = Math.Min(best, cost[(y - 1) * w + x + 1]);
                cost[y * w + x] = best + energy[y * w + x];
            }
        int seamX = 0;
        for (int x = 1; x < w; x++) if (cost[(h - 1) * w + x] < cost[(h - 1) * w + seamX]) seamX = x;
        var seam = new int[h];
        seam[h - 1] = seamX;
        for (int y = h - 2; y >= 0; y--)
        {
            int bx = seam[y + 1];
            int best = cost[y * w + bx];
            if (bx > 0 && cost[y * w + bx - 1] < best) { best = cost[y * w + bx - 1]; bx--; }
            if (seam[y + 1] + 1 < w && cost[y * w + seam[y + 1] + 1] < best) bx = seam[y + 1] + 1;
            seam[y] = Math.Clamp(bx, 0, w - 1);
        }
        for (int y = 0; y < h; y++)
        {
            for (int x = seam[y]; x < w - 1; x++) s[x, y] = s[x + 1, y];
            s[w - 1, y] = ColorBgra.Transparent;
        }
    }

    private static void RemoveHorizontalSeam(Surface s, CancellationToken ct)
    {
        int w = s.Width, h = s.Height;
        var energy = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = s[x, y]; int v = c.R + c.G + c.B; int e = 0;
                if (y > 0) { var u = s[x, y - 1]; e += Math.Abs(v - (u.R + u.G + u.B)); }
                if (y < h - 1) { var d = s[x, y + 1]; e += Math.Abs(v - (d.R + d.G + d.B)); }
                energy[y * w + x] = e;
            }
        var cost = new int[w * h];
        for (int y = 0; y < h; y++) cost[y * w] = energy[y * w];
        for (int x = 1; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                int best = cost[y * w + x - 1];
                if (y > 0) best = Math.Min(best, cost[(y - 1) * w + x - 1]);
                if (y < h - 1) best = Math.Min(best, cost[(y + 1) * w + x - 1]);
                cost[y * w + x] = best + energy[y * w + x];
            }
        int seamY = 0;
        for (int y = 1; y < h; y++) if (cost[y * w + w - 1] < cost[seamY * w + w - 1]) seamY = y;
        var seam = new int[w];
        seam[w - 1] = seamY;
        for (int x = w - 2; x >= 0; x--)
        {
            int by = seam[x + 1];
            int best = cost[by * w + x];
            if (by > 0 && cost[(by - 1) * w + x] < best) { best = cost[(by - 1) * w + x]; by--; }
            if (seam[x + 1] + 1 < h && cost[(seam[x + 1] + 1) * w + x] < best) by = seam[x + 1] + 1;
            seam[x] = Math.Clamp(by, 0, h - 1);
        }
        for (int x = 0; x < w; x++)
        {
            for (int y = seam[x]; y < h - 1; y++) s[x, y] = s[x, y + 1];
            s[x, h - 1] = ColorBgra.Transparent;
        }
    }
}
