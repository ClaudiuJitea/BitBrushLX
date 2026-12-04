using BitBrush.Core;
using BitBrush.Imaging;
using SkiaSharp;

namespace PluginsBitBrushLX.DpyPack.Shared;

/// <summary>
/// Text drawing for the dpy text effects, on SkiaSharp: the engine, font list and pixel font sizes that
/// BitBrushLX's own Text tool uses, so effect text matches tool text.
/// </summary>
internal static class DpyText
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

    /// <summary>The Text tool's default family, as an index into <see cref="Families"/>.</summary>
    private static int DefaultFamilyIndex()
    {
        string[] preferred = { "Inter", "DejaVu Sans", "Liberation Sans", "Noto Sans", "Ubuntu", "Cantarell", "Roboto", "Arial", "Sans" };
        foreach (var name in preferred)
        {
            int i = Array.FindIndex(Families, f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) return i;
        }
        return 0;
    }

    /// <summary>A drop-down of the installed fonts (the original's font list), starting on the Text tool's default.</summary>
    public static EffectProperty FontProperty() => EffectProperty.Enum("Font", "Font", DefaultFamilyIndex(), Families);

    public static string Family(EffectConfig config)
    {
        int i = config.GetInt("Font");
        return (uint)i < (uint)Families.Length ? Families[i] : Families[DefaultFamilyIndex()];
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
        if (text.Length > 0) canvas.DrawText(text, x, y - paint.FontMetrics.Ascent, paint);
    }

    public static void DrawTopCentered(SKCanvas canvas, string text, float centerX, float y, SKPaint paint)
        => DrawTop(canvas, text, centerX - paint.MeasureText(text) / 2, y, paint);

    public static void DrawTopRight(SKCanvas canvas, string text, float rightX, float y, SKPaint paint)
        => DrawTop(canvas, text, rightX - paint.MeasureText(text), y, paint);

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
