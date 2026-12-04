using BitBrush.Core;
using BitBrush.Imaging;
using PluginsBitBrushLX.BoltBaitPack.Support;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Effects;

public sealed class ChartGraphEffect : BoltEffect
{
    public ChartGraphEffect()
    {
        Add(EffectProperty.Enum("Type", "Chart type", 0, "Vertical bars", "Horizontal bars", "Line", "Pie"));
        Add(EffectProperty.Text("Title", "Title", "CHART"));
        Add(EffectProperty.Text("Data", "Data (label:value; ...)", "Apples:40; Pears:25; Plums:18; Grapes:32"));
        Add(EffectProperty.PaletteColorProperty("Color1", "Bar colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.PaletteColorProperty("Color2", "Accent colour", PaletteColor.Secondary).AsColorWheel());
        Add(EffectProperty.Bool("MaintainBackground", "Maintain background", false));
        Add(EffectProperty.Int("FontSize", "Font size", 14, 8, 72));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.chart";
    public override string Name => "Chart or Graph";
    public override string Category => "Render";
    public override string Description => "Draws a bar, line or pie chart from a simple label:value list.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        if (r.Config.GetBool("MaintainBackground")) Copy(r); else r.Destination.Fill(roi, ColorBgra.White);
        var items = Parse(r.Config.GetString("Data"));
        if (items.Count == 0) { r.Progress?.Report(1); return; }
        int type = r.Config.GetInt("Type");
        int scale = Math.Max(1, r.Config.GetInt("FontSize") / 10);
        var c1 = r.Config.GetColor("Color1").WithAlpha(255);
        var c2 = r.Config.GetColor("Color2").WithAlpha(255);
        var black = ColorBgra.Black;
        int top = roi.Y + 8;
        string title = r.Config.GetString("Title");
        if (title.Length > 0) { Raster.DrawText(r.Destination, title, roi.X + roi.Width / 2.0, top, scale + 1, black, centered: true); top += Font5x7.LineHeight(scale + 1) + 6; }
        double max = items.Max(i => i.Value);
        int chartBottom = roi.Bottom - 8;
        if (type == 0)
        {
            int n = items.Count;
            int gap = 6;
            int bw = Math.Max(4, (roi.Width - 16 - gap * (n - 1)) / n);
            for (int i = 0; i < n; i++)
            {
                int h = (int)((chartBottom - top - 20) * items[i].Value / Math.Max(1, max));
                int x = roi.X + 8 + i * (bw + gap);
                var c = i % 2 == 0 ? c1 : c2;
                Raster.FillRect(r.Destination, new RectI(x, chartBottom - h, bw, h), c);
                Raster.DrawText(r.Destination, items[i].Label, x + bw / 2.0, chartBottom + 4, scale, black, centered: true);
                Raster.DrawText(r.Destination, items[i].Value.ToString("0.#"), x + bw / 2.0, chartBottom - h - Font5x7.LineHeight(scale) - 2, scale, black, centered: true);
            }
        }
        else if (type == 1)
        {
            int rowH = Math.Max(Font5x7.LineHeight(scale) + 4, (chartBottom - top) / Math.Max(1, items.Count));
            int labelW = 70;
            for (int i = 0; i < items.Count; i++)
            {
                int y = top + i * rowH;
                int w = (int)((roi.Width - labelW - 16) * items[i].Value / Math.Max(1, max));
                Raster.DrawText(r.Destination, items[i].Label, roi.X + 8, y, scale, black);
                Raster.FillRect(r.Destination, new RectI(roi.X + 8 + labelW, y, w, Math.Max(6, rowH - 6)), i % 2 == 0 ? c1 : c2);
            }
        }
        else if (type == 2)
        {
            double total = items.Sum(i => i.Value);
            double sum = 0;
            var pts = new List<(double X, double Y)> { (roi.X + 8, chartBottom) };
            foreach (var item in items)
            {
                sum += item.Value;
                double x = roi.X + 8 + (roi.Width - 16) * sum / Math.Max(1, total);
                double y = chartBottom - (chartBottom - top - 12) * item.Value / Math.Max(1, max);
                pts.Add((x, y));
            }
            pts.Add((roi.X + roi.Width - 8, chartBottom));
            Raster.FillPolygon(r.Destination, pts, c1);
            Raster.DrawLine(r.Destination, pts[0].X, pts[0].Y, pts[^1].X, pts[^1].Y, black, 1);
        }
        else
        {
            double total = items.Sum(i => i.Value);
            double cx = roi.X + roi.Width / 2.0, cy = top + (chartBottom - top) / 2.0;
            double radius = Math.Max(4, Math.Min(roi.Width, chartBottom - top) / 2.0 - 8);
            double start = -90;
            for (int i = 0; i < items.Count; i++)
            {
                double sweep = 360 * items[i].Value / Math.Max(1, total);
                var c = i % 2 == 0 ? c1 : c2;
                var pts = new List<(double X, double Y)> { (cx, cy) };
                for (double a = start; a <= start + sweep; a += 2)
                    pts.Add((cx + Math.Cos(a * Math.PI / 180) * radius, cy + Math.Sin(a * Math.PI / 180) * radius));
                Raster.FillPolygon(r.Destination, pts, c);
                start += sweep;
            }
        }
        r.Progress?.Report(1);
    }

    private static List<(string Label, double Value)> Parse(string data)
    {
        var list = new List<(string, double)>();
        foreach (var part in data.Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var bits = part.Split(':', 2);
            if (bits.Length == 2 && double.TryParse(bits[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v))
                list.Add((bits[0].Trim(), Math.Max(0, v)));
        }
        return list;
    }
}

public sealed class TextFactoryEffect : BoltEffect
{
    public TextFactoryEffect()
    {
        Add(EffectProperty.Text("Text", "Text", "ENTER TEXT HERE"));
        Add(EffectProperty.Int("FontSize", "Font size", 114, 10, 500));
        Add(EffectProperty.Bool("AllCaps", "All caps", true));
        Add(EffectProperty.Color("FillColor", "Fill colour", new ColorBgra(0, 0, 255, 255)).AsColorWheel());
        Add(EffectProperty.Color("OutlineColor", "Outline colour", ColorBgra.Black).AsColorWheel());
        Add(EffectProperty.Int("OutlineSize", "Outline size", 3, 0, 10));
        Add(EffectProperty.Int("ShadowLength", "Shadow length", 5, 0, 50));
        Add(EffectProperty.Angle("ShadowDirection", "Shadow direction", -45.0));
        Add(EffectProperty.Color("ShadowColor", "Shadow colour", ColorBgra.Black).AsColorWheel());
        Add(EffectProperty.Double("ShadowStrength", "Shadow strength", 0.75, 0.0, 1.0, 0.01));
        Add(EffectProperty.Int("D3DDepth", "3D depth", 7, 0, 30));
        Add(EffectProperty.Color("D3DHilightColor", "3D highlight", ColorBgra.White).AsColorWheel());
        Add(EffectProperty.Double("D3DStrength", "3D strength", 0.75, 0.0, 1.0, 0.01));
        Add(EffectProperty.Bool("MaintainBackground", "Maintain background", false));
        Add(EffectProperty.Point("Location", "Location", 0.5, 0.5));
        Add(EffectProperty.Int("RotationAmount", "Rotation", 0, -90, 90));
        Add(EffectProperty.Int("JumbleAmount", "Jumble", 0, -50, 50));
        Add(EffectProperty.Bool("Mirror", "Mirror", false));
        Add(EffectProperty.Bool("OutlineOnTop", "Outline on top", false));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.textfactory";
    public override string Name => "Text Fun Factory";
    public override string Category => "Render";
    public override string Description => "Outlined, shadowed and 3D text placed on the layer, with rotation, jumble and fill controls.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        if (r.Config.GetBool("MaintainBackground")) Copy(r);
        else r.Destination.Fill(roi, ColorBgra.Transparent);
        string text = r.Config.GetString("Text");
        if (r.Config.GetBool("AllCaps")) text = text.ToUpperInvariant();
        if (text.Length == 0) { r.Progress?.Report(1); return; }
        int scale = Math.Max(1, r.Config.GetInt("FontSize") / 10);
        var fill = r.Config.GetColor("FillColor").WithAlpha(255);
        var outlineColor = r.Config.GetColor("OutlineColor").WithAlpha(255);
        var shadowColor = r.Config.GetColor("ShadowColor").WithAlpha((byte)Math.Round(255 * Math.Clamp(r.Config.GetDouble("ShadowStrength"), 0, 1)));
        var hilight = r.Config.GetColor("D3DHilightColor");
        double d3dStrength = Math.Clamp(r.Config.GetDouble("D3DStrength"), 0, 1);
        int shadowLength = r.Config.GetInt("ShadowLength");
        double shadowAngle = r.Config.GetDouble("ShadowDirection") * Math.PI / 180;
        int depth = r.Config.GetInt("D3DDepth");
        var location = r.Config.GetPoint("Location");
        double x = roi.X + roi.Width * location.X;
        double y = roi.Y + roi.Height * location.Y;
        int jumble = r.Config.GetInt("JumbleAmount");
        bool mirror = r.Config.GetBool("Mirror");
        int rotation = r.Config.GetInt("RotationAmount");
        bool outlineOnTop = r.Config.GetBool("OutlineOnTop");
        int w = r.Source.Width, h = r.Source.Height;

        // 1. The letters as a coverage mask; every other part is derived from it, so the layers line up exactly.
        var body = new byte[w * h];
        var lines = text.Replace("\r", string.Empty).Split('\n');
        int lineHeight = Font5x7.LineHeight(scale);
        double top = y - lines.Length * lineHeight / 2.0;
        var rnd = new Random(12345);
        int glyphIndex = 0;
        for (int line = 0; line < lines.Length; line++)
        {
            string s = lines[line];
            double left = x - Font5x7.Measure(s, scale) / 2.0;
            for (int i = 0; i < s.Length; i++, glyphIndex++)
            {
                // Jumble bounces the letters up and down by a seeded amount (up to |jumble|% of the line height).
                double dy = jumble == 0 ? 0 : (rnd.NextDouble() * 2 - 1) * Math.Abs(jumble) / 100.0 * lineHeight + Math.Sin(glyphIndex * 1.7) * jumble * scale / 10.0;
                StampGlyph(body, w, h, s[i], left + i * 6 * scale, top + line * lineHeight + dy, scale);
            }
        }

        // 2. Outline: the letters grown by a ring proportional to the font size. Normally the ring sits behind the
        // fill (the letters keep their full shape); "outline on top" centres it on the edge, over the fill.
        int outlinePx = (int)Math.Round(r.Config.GetInt("OutlineSize") * scale / 4.0);
        byte[] silhouette = body;
        byte[]? ring = null;
        if (outlinePx > 0)
        {
            if (outlineOnTop)
            {
                // The ring straddles the edge, but reaches at most a quarter of a stroke inwards so the fill stays visible.
                int half = Math.Clamp(outlinePx / 2, 1, Math.Max(1, scale / 4));
                var grown = Dilate(body, w, h, outlinePx - half);
                var shrunk = Erode(body, w, h, half);
                ring = new byte[w * h];
                for (int i = 0; i < ring.Length; i++) ring[i] = (byte)(grown[i] != 0 && shrunk[i] == 0 ? 1 : 0);
                silhouette = grown;
            }
            else silhouette = Dilate(body, w, h, outlinePx);
        }

        var layer = new Surface(w, h);
        // 3. Drop shadow, furthest back: the whole silhouette offset along the shadow direction.
        if (shadowLength > 0 && shadowColor.A > 0)
        {
            int sx = (int)Math.Round(Math.Cos(shadowAngle) * shadowLength * scale / 6.0);
            int sy = (int)Math.Round(-Math.Sin(shadowAngle) * shadowLength * scale / 6.0);
            Paint(layer, silhouette, sx, sy, shadowColor);
        }
        // 4. 3D extrusion: copies of the silhouette stepped down and to the right one pixel at a time, shading from
        // the highlight colour near the face to darker at the back; the rearmost step takes the outline colour.
        int extrude = (int)Math.Round(depth * scale / 6.0);
        if (extrude > 0 && d3dStrength > 0)
        {
            using var solid = new Surface(w, h);
            for (int k = extrude; k >= 1; k--)
            {
                double t = (double)k / extrude;
                var c = k == extrude && extrude > 1 ? outlineColor
                    : new ColorBgra((byte)(hilight.B * (1 - 0.45 * t)), (byte)(hilight.G * (1 - 0.45 * t)), (byte)(hilight.R * (1 - 0.45 * t)), 255);
                Paint(solid, silhouette, k, k, c, replace: true);
            }
            byte a = (byte)Math.Round(255 * d3dStrength);
            for (int i = 0; i < solid.PixelCount; i++)
                if (solid.Pixels[i].A != 0)
                    layer.Pixels[i] = Compat.BlendOp(Compat.BlendMode.Normal, layer.Pixels[i], solid.Pixels[i].WithAlpha(a));
        }
        // 5. Outline behind the fill, 6. the fill, 7. or the outline ring on top of the fill.
        if (outlinePx > 0 && !outlineOnTop) Paint(layer, silhouette, 0, 0, outlineColor);
        Paint(layer, body, 0, 0, fill);
        if (ring is not null) Paint(layer, ring, 0, 0, outlineColor);

        if (mirror) { var flipped = FlipX(layer); layer.Dispose(); layer = flipped; }
        if (rotation != 0) { var rotated = Rotate(layer, rotation); layer.Dispose(); layer = rotated; }
        for (int yy = roi.Y; yy < roi.Bottom; yy++)
            for (int xx = roi.X; xx < roi.Right; xx++)
                r.Destination[xx, yy] = Compat.BlendOp(Compat.BlendMode.Normal, r.Destination[xx, yy], layer[xx, yy]);
        layer.Dispose();
        r.Progress?.Report(1);
    }

    /// <summary>Sets the mask pixels covered by one 5×7(+descender) glyph drawn at <paramref name="scale"/>.</summary>
    private static void StampGlyph(byte[] mask, int w, int h, char c, double gx, double gy, int scale)
    {
        for (int row = 0; row < Font5x7.Rows; row++)
            for (int col = 0; col < 5; col++)
            {
                if (!Font5x7.IsSet(c, row, col)) continue;
                int x0 = (int)Math.Round(gx + col * scale), y0 = (int)Math.Round(gy + row * scale);
                for (int yy = Math.Max(0, y0); yy < Math.Min(h, y0 + scale); yy++)
                    for (int xx = Math.Max(0, x0); xx < Math.Min(w, x0 + scale); xx++)
                        mask[yy * w + xx] = 1;
            }
    }

    /// <summary>Square dilation of a 0/1 mask by <paramref name="radius"/>, in linear time (separable running counts).</summary>
    private static byte[] Dilate(byte[] mask, int w, int h, int radius)
    {
        if (radius <= 0) return (byte[])mask.Clone();
        var tmp = new byte[w * h];
        var res = new byte[w * h];
        Parallel.For(0, h, y =>
        {
            int count = 0, row = y * w;
            for (int x = 0; x < Math.Min(radius, w); x++) count += mask[row + x];
            for (int x = 0; x < w; x++)
            {
                if (x + radius < w) count += mask[row + x + radius];
                if (x - radius - 1 >= 0) count -= mask[row + x - radius - 1];
                tmp[row + x] = (byte)(count > 0 ? 1 : 0);
            }
        });
        Parallel.For(0, w, x =>
        {
            int count = 0;
            for (int y = 0; y < Math.Min(radius, h); y++) count += tmp[y * w + x];
            for (int y = 0; y < h; y++)
            {
                if (y + radius < h) count += tmp[(y + radius) * w + x];
                if (y - radius - 1 >= 0) count -= tmp[(y - radius - 1) * w + x];
                res[y * w + x] = (byte)(count > 0 ? 1 : 0);
            }
        });
        return res;
    }

    /// <summary>Square erosion: the complement of the dilated complement.</summary>
    private static byte[] Erode(byte[] mask, int w, int h, int radius)
    {
        var inv = new byte[mask.Length];
        for (int i = 0; i < inv.Length; i++) inv[i] = (byte)(1 - mask[i]);
        var grown = Dilate(inv, w, h, radius);
        for (int i = 0; i < grown.Length; i++) grown[i] = (byte)(1 - grown[i]);
        return grown;
    }

    /// <summary>Composites <paramref name="color"/> wherever the mask, shifted by (dx, dy), is set.</summary>
    private static void Paint(Surface dst, byte[] mask, int dx, int dy, ColorBgra color, bool replace = false)
    {
        int w = dst.Width, h = dst.Height;
        for (int y = Math.Max(0, dy); y < Math.Min(h, h + dy); y++)
            for (int x = Math.Max(0, dx); x < Math.Min(w, w + dx); x++)
            {
                if (mask[(y - dy) * w + (x - dx)] == 0) continue;
                int i = y * w + x;
                dst.Pixels[i] = replace ? color : Compat.BlendOp(Compat.BlendMode.Normal, dst.Pixels[i], color);
            }
    }

    private static Surface FlipX(Surface s)
    {
        var d = new Surface(s.Width, s.Height);
        for (int y = 0; y < s.Height; y++)
            for (int x = 0; x < s.Width; x++)
                d[x, y] = s[s.Width - 1 - x, y];
        return d;
    }

    private static Surface Rotate(Surface s, double degrees)
    {
        var d = new Surface(s.Width, s.Height);
        double rad = degrees * Math.PI / 180, cos = Math.Cos(rad), sin = Math.Sin(rad);
        double cx = s.Width / 2.0, cy = s.Height / 2.0;
        for (int y = 0; y < s.Height; y++)
            for (int x = 0; x < s.Width; x++)
            {
                double dx = x - cx, dy = y - cy;
                double sx = cx + dx * cos + dy * sin, sy = cy - dx * sin + dy * cos;
                d[x, y] = Compat.GetBilinearSample(s, (float)sx, (float)sy);
            }
        return d;
    }
}
