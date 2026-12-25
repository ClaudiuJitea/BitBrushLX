using BitBrush.Core;
using BitBrush.Imaging;
using SkiaSharp;

namespace PluginsBitBrushLX.Shared;

/// <summary>
/// Text drawing for the effects that write on the picture, on SkiaSharp: the engine, font list and pixel font sizes
/// that BitBrushLX's own Text tool uses, so effect text matches tool text. A character the chosen font lacks (an
/// emoji, another script) is drawn with an installed font that has it.
/// </summary>
internal static class SkiaText
{
    private static readonly Dictionary<(string Family, bool Bold, bool Italic), SKTypeface> Typefaces = new();
    private static readonly object TypefaceLock = new();
    private static string[]? _families;

    /// <summary>Installed font families, sorted, as the Text tool lists them.</summary>
    public static string[] Families => _families ??= LoadFamilies();

    private static string[] LoadFamilies()
    {
        var list = SKFontManager.Default.FontFamilies
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (list.Count == 0) list.Add("Sans");
        return list.ToArray();
    }

    /// <summary>The first installed of <paramref name="wanted"/>, or else the Text tool's default, as an index into <see cref="Families"/>.</summary>
    private static int DefaultFamilyIndex(params string[] wanted)
    {
        string[] preferred = { "Inter", "DejaVu Sans", "Liberation Sans", "Noto Sans", "Ubuntu", "Cantarell", "Roboto", "Arial", "Sans" };
        foreach (var name in wanted.Concat(preferred))
        {
            int i = Array.FindIndex(Families, f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) return i;
        }
        return 0;
    }

    /// <summary>
    /// A drop-down of the installed fonts (the original's font list), starting on the first installed of
    /// <paramref name="wanted"/> or else on the Text tool's default.
    /// </summary>
    public static EffectProperty FontProperty(params string[] wanted) => EffectProperty.Enum("Font", "Font", DefaultFamilyIndex(wanted), Families);

    public static string DefaultFamily => Families[DefaultFamilyIndex()];

    public static string Family(EffectConfig config)
    {
        int i = config.GetInt("Font");
        return (uint)i < (uint)Families.Length ? Families[i] : DefaultFamily;
    }

    public static SKTypeface Typeface(string family, bool bold, bool italic)
    {
        var key = (family.ToLowerInvariant(), bold, italic);
        lock (TypefaceLock)
        {
            if (Typefaces.TryGetValue(key, out var cached)) return cached;
            var style = new SKFontStyle(
                bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
                SKFontStyleWidth.Normal,
                italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            var typeface = SKTypeface.FromFamilyName(family, style)
                ?? SKFontManager.Default.MatchFamily(family, style)
                ?? SKTypeface.Default;
            Typefaces[key] = typeface;
            return typeface;
        }
    }

    public static SKPaint Paint(string family, double size, bool bold, bool italic, ColorBgra color) => new()
    {
        Typeface = Typeface(family, bold, italic),
        TextSize = (float)Math.Max(1, size),
        IsAntialias = true,
        Color = ToSk(color),
    };

    public static SKColor ToSk(ColorBgra c) => new(c.R, c.G, c.B, c.A);

    /// <summary>Height of one line of text in <paramref name="paint"/>.</summary>
    public static float LineHeight(SKPaint paint)
    {
        var m = paint.FontMetrics;
        return Math.Max(1, m.Descent - m.Ascent);
    }

    /// <summary>Draws with <paramref name="y"/> as the top of the line, like GDI+ DrawString (Skia's y is the baseline).</summary>
    public static void DrawTop(SKCanvas canvas, string text, float x, float y, SKPaint paint)
    {
        ForEachRun(paint, text, (run, runPaint) =>
        {
            canvas.DrawText(run, x, y - paint.FontMetrics.Ascent, runPaint);
            x += runPaint.MeasureText(run);
        });
    }

    public static void DrawTopCentered(SKCanvas canvas, string text, float centerX, float y, SKPaint paint)
        => DrawTop(canvas, text, centerX - Measure(paint, text) / 2, y, paint);

    public static void DrawTopRight(SKCanvas canvas, string text, float rightX, float y, SKPaint paint)
        => DrawTop(canvas, text, rightX - Measure(paint, text), y, paint);

    public static float Measure(SKPaint paint, string text)
    {
        float width = 0;
        ForEachRun(paint, text, (run, runPaint) => width += runPaint.MeasureText(run));
        return width;
    }

    /// <summary>
    /// Adds the letters' shapes to <paramref name="path"/>, with <paramref name="y"/> as the top of the line. Characters
    /// without a shape (colour emoji are pictures) are added to <paramref name="pictures"/>, to be drawn as they are.
    /// </summary>
    public static void AddTop(SKPath path, List<Action<SKCanvas>> pictures, string text, float x, float y, SKPaint paint)
    {
        ForEachRun(paint, text, (run, runPaint) =>
        {
            float left = x, baseline = y - paint.FontMetrics.Ascent;
            using var shape = runPaint.GetTextPath(run, left, baseline);
            if (!shape.IsEmpty) path.AddPath(shape);
            else if (!string.IsNullOrWhiteSpace(run))
            {
                var face = runPaint.Typeface;
                float size = runPaint.TextSize;
                pictures.Add(canvas =>
                {
                    using var picture = new SKPaint { Typeface = face, TextSize = size, IsAntialias = true };
                    canvas.DrawText(run, left, baseline, picture);
                });
            }
            x += runPaint.MeasureText(run);
        });
    }

    /// <summary>The text cut to <paramref name="maxWidth"/>, ending in an ellipsis when something was cut.</summary>
    public static string Ellipsize(SKPaint paint, string text, float maxWidth)
    {
        if (Measure(paint, text) <= maxWidth) return text;
        var elements = System.Globalization.StringInfo.ParseCombiningCharacters(text);
        for (int i = elements.Length - 1; i > 0; i--)
        {
            string cut = text[..elements[i]].TrimEnd() + "…";
            if (Measure(paint, cut) <= maxWidth) return cut;
        }
        return string.Empty;
    }

    /// <summary>Breaks the text into lines no wider than <paramref name="maxWidth"/>, between words. A longer word keeps a line of its own.</summary>
    public static List<string> Wrap(SKPaint paint, string text, float maxWidth)
    {
        var result = new List<string>();
        foreach (var paragraph in Lines(text))
        {
            string line = string.Empty;
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length == 0 || Measure(paint, longer) <= maxWidth) line = longer;
                else
                {
                    result.Add(line);
                    line = word;
                }
            }
            result.Add(line);
        }
        return result;
    }

    /// <summary>Makes the font smaller, if needed, so that none of <paramref name="texts"/> is wider than <paramref name="maxWidth"/>.</summary>
    public static void ShrinkToFit(SKPaint paint, IEnumerable<string> texts, float maxWidth)
    {
        float widest = texts.Select(t => Measure(paint, t)).DefaultIfEmpty(0).Max();
        if (widest > maxWidth && maxWidth > 0) paint.TextSize = Math.Max(1, paint.TextSize * maxWidth / widest);
    }

    private static readonly Dictionary<(int CodePoint, bool Bold, bool Italic), SKTypeface?> Fallbacks = new();

    /// <summary>Splits the text where the font changes, and calls <paramref name="action"/> with each part and the paint to use for it.</summary>
    private static void ForEachRun(SKPaint paint, string text, Action<string, SKPaint> action)
    {
        if (text.Length == 0) return;
        var main = paint.Typeface ?? SKTypeface.Default;
        var face = main;
        var run = new System.Text.StringBuilder();
        void Flush()
        {
            if (run.Length == 0) return;
            if (ReferenceEquals(face, main)) action(run.ToString(), paint);
            else
            {
                using var other = paint.Clone();
                other.Typeface = face;
                action(run.ToString(), other);
            }
            run.Clear();
        }
        foreach (var rune in text.EnumerateRunes())
        {
            // Joiners and variation selectors belong to the character before them and have no look of their own.
            bool follows = rune.Value is 0x200D or (>= 0xFE00 and <= 0xFE0F);
            if (follows && !face.ContainsGlyph(rune.Value)) continue;
            var needed = follows || System.Text.Rune.IsWhiteSpace(rune) ? face : FaceFor(rune.Value, main);
            if (!ReferenceEquals(needed, face))
            {
                Flush();
                face = needed;
            }
            run.Append(rune.ToString());
        }
        Flush();
    }

    private static SKTypeface FaceFor(int codePoint, SKTypeface main)
    {
        if (main.ContainsGlyph(codePoint)) return main;
        lock (TypefaceLock)
        {
            var key = (codePoint, main.IsBold, main.IsItalic);
            if (!Fallbacks.TryGetValue(key, out var fallback))
                Fallbacks[key] = fallback = SKFontManager.Default.MatchCharacter(null, main.FontStyle, null, codePoint);
            return fallback ?? main;
        }
    }

    /// <summary>Lines of a (multi-line) text property.</summary>
    public static string[] Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    /// <summary>
    /// A centred point property (-1..1, 0 at the centre) as a pixel position in the selection, the
    /// convention the rest of the pack uses for Placement and Position settings.
    /// </summary>
    public static (float X, float Y) Place(PointD point, RectI roi) =>
        ((float)(roi.X + (point.X + 1) * 0.5 * roi.Width), (float)(roi.Y + (point.Y + 1) * 0.5 * roi.Height));

    /// <summary>
    /// Draws on the region <paramref name="roi"/> of <paramref name="destination"/>, in image coordinates.
    /// The region is converted to premultiplied alpha for Skia and back, so text and shapes blend with
    /// the layer exactly as the host composites them; drawing outside the region is clipped.
    /// </summary>
    public static void Draw(Surface destination, RectI roi, Action<SKCanvas> draw)
    {
        roi = roi.Intersect(destination.Bounds);
        if (roi.IsEmpty) return;
        using var bitmap = new SKBitmap(new SKImageInfo(roi.Width, roi.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        int count = roi.Width * roi.Height;
        var before = new uint[count];
        for (int y = 0; y < roi.Height; y++)
            for (int x = 0; x < roi.Width; x++)
                before[y * roi.Width + x] = Premultiply(destination[roi.X + x, roi.Y + y]);
        unsafe
        {
            uint* buffer = (uint*)bitmap.GetPixels();
            before.AsSpan().CopyTo(new Span<uint>(buffer, count));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Translate(-roi.X, -roi.Y);
                draw(canvas);
            }
            // Only pixels Skia drew on are written back, so untouched ones keep their exact straight-alpha
            // value (including the colour of fully transparent pixels, which premultiplying would lose).
            for (int y = 0; y < roi.Height; y++)
                for (int x = 0; x < roi.Width; x++)
                {
                    int i = y * roi.Width + x;
                    if (buffer[i] != before[i]) destination[roi.X + x, roi.Y + y] = Unpremultiply(buffer[i]);
                }
        }
    }

    private static uint Premultiply(ColorBgra c)
    {
        uint a = c.A;
        uint b = (c.B * a + 127) / 255, g = (c.G * a + 127) / 255, r = (c.R * a + 127) / 255;
        return b | (g << 8) | (r << 16) | (a << 24);
    }

    private static ColorBgra Unpremultiply(uint p)
    {
        byte a = (byte)(p >> 24);
        if (a == 0) return ColorBgra.Transparent;
        int b = (int)(p & 0xFF), g = (int)((p >> 8) & 0xFF), r = (int)((p >> 16) & 0xFF);
        return new ColorBgra(
            (byte)Math.Min(255, (b * 255 + a / 2) / a),
            (byte)Math.Min(255, (g * 255 + a / 2) / a),
            (byte)Math.Min(255, (r * 255 + a / 2) / a),
            a);
    }
}
