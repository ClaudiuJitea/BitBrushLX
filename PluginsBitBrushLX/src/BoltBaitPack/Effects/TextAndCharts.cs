using System.Globalization;
using BitBrush.Core;
using BitBrush.Imaging;
using PluginsBitBrushLX.Shared;
using SkiaSharp;

namespace PluginsBitBrushLX.BoltBaitPack.Effects;

public sealed class ChartGraphEffect : BoltEffect
{
    private const int VerticalBars = 0, HorizontalBars = 1, Line = 2;

    public ChartGraphEffect()
    {
        Add(EffectProperty.Enum("Type", "Chart type", 0, "Vertical bars", "Horizontal bars", "Line", "Pie"));
        Add(EffectProperty.Text("Title", "Title", "Chart"));
        Add(EffectProperty.Text("Data", "Data (label:value; ...)", "Apples:40; Pears:25; Plums:18; Grapes:32"));
        Add(EffectProperty.PaletteColorProperty("Color1", "Bar colour", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.PaletteColorProperty("Color2", "Accent colour", PaletteColor.Secondary).AsColorWheel());
        Add(EffectProperty.Color("TextColor", "Text and axis colour", ColorBgra.Black).AsColorWheel());
        Add(SkiaText.FontProperty());
        Add(EffectProperty.Int("FontSize", "Font size", 14, 8, 72));
        Add(EffectProperty.Bool("ShowValues", "Show values", true));
        Add(EffectProperty.Bool("MaintainBackground", "Maintain background", false));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.chart";
    public override string Name => "Chart or Graph";
    public override string Category => "Render";
    public override string Description => "Draws a bar, line or pie chart from a simple label:value list.";

    private readonly record struct Item(string Label, double Value);

    /// <summary>What all chart types draw with.</summary>
    private sealed record Style(SKPaint Text, SKPaint Axis, SKPaint Grid, SKPaint Edge, SKColor First, SKColor Second, bool Values)
    {
        public float LineHeight => SkiaText.LineHeight(Text);
        public SKColor Alternate(int i) => i % 2 == 0 ? First : Second;

        /// <summary>One of <paramref name="count"/> colours from the first to the second, so that neighbouring pie slices always differ.</summary>
        public SKColor Between(int i, int count)
        {
            float t = count <= 1 ? 0 : i / (float)(count - 1);
            First.ToHsv(out float h0, out float s0, out float v0);
            Second.ToHsv(out float h1, out float s1, out float v1);
            // A gray has no hue of its own; mixing by hue the short way round keeps the colours in between vivid.
            if (s0 < 1) h0 = h1;
            if (s1 < 1) h1 = h0;
            float turn = (h1 - h0 + 540) % 360 - 180;
            return SKColor.FromHsv((h0 + turn * t + 360) % 360, s0 + (s1 - s0) * t, v0 + (v1 - v0) * t);
        }

        /// <summary>A value, readable where a line of the chart passes behind it.</summary>
        public void DrawValue(SKCanvas canvas, string value, float centerX, float top)
        {
            using var letters = new SKPath();
            SkiaText.AddTop(letters, new List<Action<SKCanvas>>(), value, centerX - SkiaText.Measure(Text, value) / 2, top, Text);
            bool dark = Text.Color.Red * 299 + Text.Color.Green * 587 + Text.Color.Blue * 114 < 128_000;
            using var halo = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round, StrokeWidth = Text.TextSize / 4, Color = (dark ? SKColors.White : SKColors.Black).WithAlpha(220) };
            canvas.DrawPath(letters, halo);
            canvas.DrawPath(letters, Text);
        }
    }

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        if (r.Config.GetBool("MaintainBackground")) Copy(r); else r.Destination.Fill(roi, ColorBgra.White);
        var items = Parse(r.Config.GetString("Data"));
        if (items.Count == 0 || roi.IsEmpty) { r.Progress?.Report(1); return; }
        int size = r.Config.GetInt("FontSize"), type = r.Config.GetInt("Type");
        var textColor = r.Config.GetColor("TextColor").WithAlpha(255);
        string title = r.Config.GetString("Title").Trim(), family = SkiaText.Family(r.Config);

        SkiaText.Draw(r.Destination, roi, canvas =>
        {
            using var text = SkiaText.Paint(family, size, false, false, textColor);
            using var axis = Stroke(textColor, 255, Math.Max(1, size / 14f));
            using var grid = Stroke(textColor, 45, 1);
            // A thin edge keeps bars visible that have the colour of the background.
            using var edge = Stroke(textColor, 130, 1);
            var style = new Style(text, axis, grid, edge, SkiaText.ToSk(r.Config.GetColor("Color1").WithAlpha(255)),
                SkiaText.ToSk(r.Config.GetColor("Color2").WithAlpha(255)), r.Config.GetBool("ShowValues"));
            float margin = Math.Max(4, size * 0.75f);
            var area = SKRect.Create(roi.X + margin, roi.Y + margin, Math.Max(1, roi.Width - 2 * margin), Math.Max(1, roi.Height - 2 * margin));
            if (title.Length > 0)
            {
                using var heading = SkiaText.Paint(family, size * 1.5, true, false, textColor);
                SkiaText.ShrinkToFit(heading, new[] { title }, area.Width);
                SkiaText.DrawTopCentered(canvas, title, area.MidX, area.Top, heading);
                area.Top = Math.Min(area.Bottom - 1, area.Top + SkiaText.LineHeight(heading) + size * 0.6f);
            }
            if (type == VerticalBars || type == Line) DrawUpright(canvas, area, items, style, line: type == Line);
            else if (type == HorizontalBars) DrawRows(canvas, area, items, style);
            else DrawPie(canvas, area, items, style);
        });
        r.Progress?.Report(1);
    }

    private static SKPaint Stroke(ColorBgra color, byte alpha, float width) => new()
    {
        Style = SKPaintStyle.Stroke,
        StrokeWidth = width,
        Color = SkiaText.ToSk(color.WithAlpha(alpha)),
        IsAntialias = true,
        StrokeJoin = SKStrokeJoin.Round,
    };

    private static string Number(double value) => value.ToString("#,0.##", CultureInfo.InvariantCulture);

    /// <summary>Steps of 1, 2 or 5 times a power of ten that divide 0..<paramref name="max"/> into at most <paramref name="count"/> parts.</summary>
    private static double NiceStep(double max, int count)
    {
        double raw = max / Math.Max(1, count);
        double power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (double factor in new[] { 1.0, 2.0, 5.0 })
            if (raw <= factor * power * (1 + 1e-9)) return factor * power;
        return 10 * power;
    }

    private static (double Step, double Top) Scale(IReadOnlyList<Item> items, float length, float perTick)
    {
        double max = items.Max(i => i.Value);
        if (max <= 0) return (1, 1);
        double step = NiceStep(max, Math.Clamp((int)(length / perTick), 1, 8));
        return (step, Math.Ceiling(max / step - 1e-9) * step);
    }

    private static void DrawUpright(SKCanvas canvas, SKRect area, IReadOnlyList<Item> items, Style style, bool line)
    {
        float lh = style.LineHeight, gap = lh * 0.3f;
        // Room for the names below, and for the value of the highest bar above.
        var plot = new SKRect(area.Left, area.Top + (style.Values ? lh : 0), area.Right, area.Bottom - lh - gap);
        if (plot.Height < 4) plot = area;
        var (step, top) = Scale(items, plot.Height, lh * 2.2f);
        int ticks = (int)Math.Round(top / step);
        plot.Left += Enumerable.Range(0, ticks + 1).Max(i => SkiaText.Measure(style.Text, Number(i * step))) + gap * 1.5f;
        if (plot.Width < 4) return;
        for (int i = 0; i <= ticks; i++)
        {
            float y = plot.Bottom - plot.Height * i / ticks;
            if (i > 0) canvas.DrawLine(plot.Left, y, plot.Right, y, style.Grid);
            SkiaText.DrawTopRight(canvas, Number(i * step), plot.Left - gap, y - lh / 2, style.Text);
        }

        float slot = plot.Width / items.Count;
        float Middle(int i) => plot.Left + slot * (i + 0.5f);
        float Height(int i) => (float)(plot.Height * items[i].Value / top);
        if (line)
        {
            using var stroke = new SKPath();
            for (int i = 0; i < items.Count; i++)
                if (i == 0) stroke.MoveTo(Middle(i), plot.Bottom - Height(i)); else stroke.LineTo(Middle(i), plot.Bottom - Height(i));
            using var below = new SKPath(stroke);
            below.LineTo(Middle(items.Count - 1), plot.Bottom);
            below.LineTo(Middle(0), plot.Bottom);
            below.Close();
            using var fill = new SKPaint { Color = style.First.WithAlpha(50), IsAntialias = true };
            using var pen = new SKPaint { Color = style.First, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(2, style.Text.TextSize / 6), StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round };
            using var dot = new SKPaint { Color = style.Second, IsAntialias = true };
            canvas.DrawPath(below, fill);
            canvas.DrawPath(stroke, pen);
            float radius = pen.StrokeWidth * 1.6f;
            for (int i = 0; i < items.Count; i++)
            {
                canvas.DrawCircle(Middle(i), plot.Bottom - Height(i), radius, dot);
                canvas.DrawCircle(Middle(i), plot.Bottom - Height(i), radius, style.Edge);
            }
        }
        else
        {
            using var fill = new SKPaint { IsAntialias = true };
            for (int i = 0; i < items.Count; i++)
            {
                fill.Color = style.Alternate(i);
                var bar = SKRect.Create(Middle(i) - slot * 0.36f, plot.Bottom - Height(i), slot * 0.72f, Height(i));
                canvas.DrawRect(bar, fill);
                canvas.DrawRect(bar, style.Edge);
            }
        }
        canvas.DrawLine(plot.Left, plot.Bottom, plot.Right, plot.Bottom, style.Axis);
        for (int i = 0; i < items.Count; i++)
        {
            SkiaText.DrawTopCentered(canvas, SkiaText.Ellipsize(style.Text, items[i].Label, slot * 0.96f), Middle(i), plot.Bottom + gap, style.Text);
            string value = Number(items[i].Value);
            if (style.Values && SkiaText.Measure(style.Text, value) <= slot)
                style.DrawValue(canvas, value, Middle(i), plot.Bottom - Height(i) - lh - (line ? gap * 1.5f : 1));
        }
    }

    private static void DrawRows(SKCanvas canvas, SKRect area, IReadOnlyList<Item> items, Style style)
    {
        float lh = style.LineHeight, gap = lh * 0.4f;
        float names = Math.Min(area.Width * 0.4f, items.Max(i => SkiaText.Measure(style.Text, i.Label)));
        float values = style.Values ? items.Max(i => SkiaText.Measure(style.Text, Number(i.Value))) + gap : 0;
        var plot = new SKRect(area.Left + names + gap, area.Top, area.Right - values, area.Bottom - lh - gap);
        if (plot.Width < 4 || plot.Height < 4) return;
        var (step, top) = Scale(items, plot.Width, SkiaText.Measure(style.Text, Number(items.Max(i => i.Value))) * 2.2f + 1);
        int ticks = (int)Math.Round(top / step);
        for (int i = 0; i <= ticks; i++)
        {
            float x = plot.Left + plot.Width * i / ticks;
            if (i > 0) canvas.DrawLine(x, plot.Top, x, plot.Bottom, style.Grid);
            SkiaText.DrawTopCentered(canvas, Number(i * step), x, plot.Bottom + gap * 0.7f, style.Text);
        }
        float slot = plot.Height / items.Count;
        using var fill = new SKPaint { IsAntialias = true };
        for (int i = 0; i < items.Count; i++)
        {
            float middle = plot.Top + slot * (i + 0.5f), length = (float)(plot.Width * items[i].Value / top);
            fill.Color = style.Alternate(i);
            var bar = SKRect.Create(plot.Left, middle - slot * 0.36f, length, slot * 0.72f);
            canvas.DrawRect(bar, fill);
            canvas.DrawRect(bar, style.Edge);
            SkiaText.DrawTopRight(canvas, SkiaText.Ellipsize(style.Text, items[i].Label, names), plot.Left - gap, middle - lh / 2, style.Text);
            if (style.Values) SkiaText.DrawTop(canvas, Number(items[i].Value), plot.Left + length + gap * 0.7f, middle - lh / 2, style.Text);
        }
        canvas.DrawLine(plot.Left, plot.Top, plot.Left, plot.Bottom, style.Axis);
    }

    private static void DrawPie(SKCanvas canvas, SKRect area, IReadOnlyList<Item> items, Style style)
    {
        double total = items.Sum(i => i.Value);
        if (total <= 0) return;
        float lh = style.LineHeight, row = lh * 1.35f, swatch = lh * 0.75f;
        var legend = items.Select(i => style.Values
            ? $"{i.Label}  {Number(i.Value)} ({(i.Value / total).ToString("0.#%", CultureInfo.InvariantCulture)})"
            : i.Label).ToList();
        float legendWidth = Math.Min(area.Width * 0.6f, swatch * 1.5f + legend.Max(t => SkiaText.Measure(style.Text, t)));
        float legendHeight = row * items.Count;
        // The legend goes where it leaves the larger pie: beside it, or below.
        float beside = Math.Min(area.Width - legendWidth - lh, area.Height), below = Math.Min(area.Width, area.Height - legendHeight - lh * 0.5f);
        bool right = beside >= below;
        float diameter = Math.Max(right ? beside : below, Math.Min(area.Width, area.Height) * 0.25f);
        var pie = right
            ? SKRect.Create(area.Left + (area.Width - legendWidth - lh - diameter) / 2, area.MidY - diameter / 2, diameter, diameter)
            : SKRect.Create(area.MidX - diameter / 2, area.Top, diameter, diameter);
        float x = right ? pie.Right + lh : area.MidX - legendWidth / 2;
        float y = right ? Math.Max(area.Top, area.MidY - legendHeight / 2) : pie.Bottom + lh * 0.5f;

        using var fill = new SKPaint { IsAntialias = true };
        float start = -90;
        for (int i = 0; i < items.Count; i++)
        {
            fill.Color = style.Between(i, items.Count);
            float sweep = (float)(360 * items[i].Value / total);
            if (sweep >= 359.99f)
            {
                canvas.DrawOval(pie, fill);
                canvas.DrawOval(pie, style.Edge);
            }
            else if (sweep > 0)
            {
                using var slice = new SKPath();
                slice.MoveTo(pie.MidX, pie.MidY);
                slice.ArcTo(pie, start, sweep, false);
                slice.Close();
                canvas.DrawPath(slice, fill);
                canvas.DrawPath(slice, style.Edge);
            }
            start += sweep;
            var mark = SKRect.Create(x, y + (lh - swatch) / 2, swatch, swatch);
            canvas.DrawRect(mark, fill);
            canvas.DrawRect(mark, style.Edge);
            SkiaText.DrawTop(canvas, SkiaText.Ellipsize(style.Text, legend[i], legendWidth - swatch * 1.5f + 0.5f), x + swatch * 1.5f, y, style.Text);
            y += row;
        }
    }

    private static List<Item> Parse(string data)
    {
        var list = new List<Item>();
        foreach (var part in data.Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = part.LastIndexOf(':'); // a label may contain one itself, such as a time
            if (colon >= 0 && double.TryParse(part[(colon + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v))
                list.Add(new Item(part[..colon].Trim(), Math.Max(0, v)));
        }
        return list;
    }
}

public sealed class TextFactoryEffect : BoltEffect
{
    public TextFactoryEffect()
    {
        Add(EffectProperty.Text("Text", "Text", "ENTER TEXT HERE"));
        Add(SkiaText.FontProperty());
        Add(EffectProperty.Int("FontSize", "Font size", 114, 10, 500));
        Add(EffectProperty.Bool("Bold", "Bold", true));
        Add(EffectProperty.Bool("Italic", "Italic", false));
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
        var cfg = r.Config;
        if (cfg.GetBool("MaintainBackground")) Copy(r);
        else r.Destination.Fill(roi, ColorBgra.Transparent);
        string text = cfg.GetString("Text");
        if (cfg.GetBool("AllCaps")) text = text.ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(text)) { r.Progress?.Report(1); return; }
        // Outline, shadow and depth are relative to the font size, so the look stays the same at every size.
        float size = cfg.GetInt("FontSize"), unit = size / 10f;
        float outline = cfg.GetInt("OutlineSize") * unit / 4f;
        bool onTop = cfg.GetBool("OutlineOnTop");
        // On top of the fill, the outline reaches at most a quarter of a letter's stroke inwards, so the fill stays visible.
        float inner = onTop ? Math.Min(outline / 2, size / 40f) : 0;
        float outer = outline - inner;
        double shadowAngle = cfg.GetDouble("ShadowDirection") * Math.PI / 180;
        float shadow = cfg.GetInt("ShadowLength") * unit / 6f;
        int depth = (int)Math.Round(cfg.GetInt("D3DDepth") * unit / 6f);
        double strength = Math.Clamp(cfg.GetDouble("D3DStrength"), 0, 1);
        var hilight = cfg.GetColor("D3DHilightColor");
        var shadowColor = cfg.GetColor("ShadowColor").WithAlpha((byte)Math.Round(255 * Math.Clamp(cfg.GetDouble("ShadowStrength"), 0, 1)));
        var outlineColor = cfg.GetColor("OutlineColor").WithAlpha(255);
        var location = cfg.GetPoint("Location");
        float x = (float)(roi.X + roi.Width * location.X), y = (float)(roi.Y + roi.Height * location.Y);

        SkiaText.Draw(r.Destination, roi, canvas =>
        {
            using var font = SkiaText.Paint(SkiaText.Family(cfg), size, cfg.GetBool("Bold"), cfg.GetBool("Italic"), cfg.GetColor("FillColor").WithAlpha(255));
            using var letters = new SKPath();
            var pictures = new List<Action<SKCanvas>>();
            LayOut(letters, pictures, SkiaText.Lines(text), x, y, font, cfg.GetInt("JumbleAmount"));

            // Mirroring and turning happen around the text's own place, which therefore stays where it was chosen.
            canvas.Translate(x, y);
            canvas.RotateDegrees(cfg.GetInt("RotationAmount"));
            if (cfg.GetBool("Mirror")) canvas.Scale(-1, 1);
            canvas.Translate(-x, -y);

            using var paint = new SKPaint { IsAntialias = true, StrokeJoin = SKStrokeJoin.Round, StrokeWidth = 2 * outer };
            void Silhouette(float dx, float dy, SKColor color)
            {
                paint.Style = outer > 0 ? SKPaintStyle.StrokeAndFill : SKPaintStyle.Fill;
                paint.Color = color;
                canvas.Save();
                canvas.Translate(dx, dy);
                canvas.DrawPath(letters, paint);
                canvas.Restore();
            }

            // From back to front: shadow, 3D body, outline, fill.
            if (shadow > 0 && shadowColor.A > 0)
                Silhouette((float)Math.Cos(shadowAngle) * shadow, -(float)Math.Sin(shadowAngle) * shadow, SkiaText.ToSk(shadowColor));
            if (depth > 0 && strength > 0)
            {
                // The body is made of copies one pixel apart, darker towards the back, with the outline's colour as its far edge.
                using var body = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * strength)) };
                canvas.SaveLayer(body);
                for (int k = depth; k >= 1; k--)
                {
                    double shade = 1 - 0.45 * k / depth;
                    Silhouette(k, k, k == depth && depth > 1 ? SkiaText.ToSk(outlineColor)
                        : new SKColor((byte)(hilight.R * shade), (byte)(hilight.G * shade), (byte)(hilight.B * shade)));
                }
                canvas.Restore();
            }
            if (outer > 0) Silhouette(0, 0, SkiaText.ToSk(outlineColor));
            canvas.DrawPath(letters, font);
            foreach (var picture in pictures) picture(canvas);
            if (inner > 0)
            {
                using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round, StrokeWidth = 2 * inner, Color = SkiaText.ToSk(outlineColor) };
                canvas.DrawPath(letters, ring);
            }
        });
        r.Progress?.Report(1);
    }

    /// <summary>Centres the lines on (x, y). With <paramref name="jumble"/> the letters bounce up and down by a seeded amount, up to that percentage of the line height.</summary>
    private static void LayOut(SKPath letters, List<Action<SKCanvas>> pictures, string[] lines, float x, float y, SKPaint font, int jumble)
    {
        float lineHeight = SkiaText.LineHeight(font), top = y - lines.Length * lineHeight / 2;
        var random = new Random(12345);
        int index = 0;
        foreach (string line in lines)
        {
            float left = x - SkiaText.Measure(font, line) / 2;
            if (jumble == 0) SkiaText.AddTop(letters, pictures, line, left, top, font);
            else
            {
                var elements = StringInfo.GetTextElementEnumerator(line);
                while (elements.MoveNext())
                {
                    string letter = elements.GetTextElement();
                    double bounce = (random.NextDouble() * 2 - 1) * Math.Abs(jumble) / 100.0 * lineHeight + Math.Sin(index++ * 1.7) * jumble * font.TextSize / 100;
                    SkiaText.AddTop(letters, pictures, letter, left, top + (float)bounce, font);
                    left += SkiaText.Measure(font, letter);
                }
            }
            top += lineHeight;
        }
    }
}
