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
        Add(EffectProperty.PaletteColorProperty("Color1", "Bar colour", PaletteColor.Primary));
        Add(EffectProperty.PaletteColorProperty("Color2", "Accent colour", PaletteColor.Secondary));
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
        Add(EffectProperty.Color("FillColor", "Fill colour", new ColorBgra(0, 0, 255, 255)));
        Add(EffectProperty.Color("OutlineColor", "Outline colour", ColorBgra.Black));
        Add(EffectProperty.Int("OutlineSize", "Outline size", 3, 0, 10));
        Add(EffectProperty.Int("ShadowLength", "Shadow length", 5, 0, 50));
        Add(EffectProperty.Angle("ShadowDirection", "Shadow direction", -45.0));
        Add(EffectProperty.Color("ShadowColor", "Shadow colour", ColorBgra.Black));
        Add(EffectProperty.Double("ShadowStrength", "Shadow strength", 0.75, 0.0, 1.0, 0.01));
        Add(EffectProperty.Int("D3DDepth", "3D depth", 7, 0, 30));
        Add(EffectProperty.Color("D3DHilightColor", "3D highlight", ColorBgra.White));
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
        int outline = r.Config.GetInt("OutlineSize") * scale;
        var fill = r.Config.GetColor("FillColor").WithAlpha(255);
        var outlineColor = r.Config.GetColor("OutlineColor").WithAlpha(255);
        var shadowColor = r.Config.GetColor("ShadowColor").WithAlpha((byte)(255 * r.Config.GetDouble("ShadowStrength")));
        int shadowLength = r.Config.GetInt("ShadowLength");
        double shadowAngle = r.Config.GetDouble("ShadowDirection") * Math.PI / 180;
        int depth = r.Config.GetInt("D3DDepth");
        var location = r.Config.GetPoint("Location");
        double x = roi.X + roi.Width * location.X;
        double y = roi.Y + roi.Height * location.Y;
        int jumble = Math.Abs(r.Config.GetInt("JumbleAmount"));
        bool mirror = r.Config.GetBool("Mirror");
        int rotation = r.Config.GetInt("RotationAmount");

        // Draw onto a transparent text layer, then composite it so outline/shadow order is explicit.
        var layer = new Surface(r.Source.Width, r.Source.Height);
        int width = Font5x7.Measure(text, scale);
        double top = y - Font5x7.LineHeight(scale) / 2.0;
        double left = x - width / 2.0;
        var rnd = new Random(12345);
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\n') continue;
            double cx = left + i * 6 * scale;
            double cy = top + (jumble == 0 ? 0 : rnd.Next(-jumble, jumble + 1) * scale / 10.0);
            if (jumble != 0) cy += Math.Sin(i * 1.7) * jumble;
            double angle = rotation * Math.PI / 180 + (jumble == 0 ? 0 : Math.Sin(i) * jumble * Math.PI / 180.0);
            Raster.DrawText(layer, ch.ToString(), cx, cy, scale, fill);
            if (outline > 0) Raster.DrawText(layer, ch.ToString(), cx, cy, scale, outlineColor, outline, outlineColor);
            if (shadowLength > 0)
            {
                double sx = Math.Cos(shadowAngle) * shadowLength * scale / 6;
                double sy = -Math.Sin(shadowAngle) * shadowLength * scale / 6;
                Raster.DrawText(layer, ch.ToString(), cx + sx, cy + sy, scale, shadowColor);
            }
            if (depth > 0)
            {
                var hi = r.Config.GetColor("D3DHilightColor").WithAlpha(200);
                for (int d = depth; d > 0; d--) Raster.DrawText(layer, ch.ToString(), cx + d * scale / 2.0, cy + d * scale / 2.0, scale, d == depth ? outlineColor : hi);
            }
            if (angle != 0 || rotation != 0) { /* the per-glyph transform is approximated by the rotation below */ }
        }
        if (mirror) { var flipped = FlipX(layer); layer.Dispose(); layer = flipped; }
        if (rotation != 0) { var rotated = Rotate(layer, rotation); layer.Dispose(); layer = rotated; }
        for (int yy = roi.Y; yy < roi.Bottom; yy++)
            for (int xx = roi.X; xx < roi.Right; xx++)
                r.Destination[xx, yy] = Compat.BlendOp(Compat.BlendMode.Normal, r.Destination[xx, yy], layer[xx, yy]);
        layer.Dispose();
        r.Progress?.Report(1);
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
