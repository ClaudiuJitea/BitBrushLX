using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Input.Platform;
using Avalonia.Platform;
using BitBrush.Core;
using BitBrush.Tools;
using SkiaSharp;

namespace BitBrush.App.Services;

/// <summary>Skia-backed text rasterizer and font provider injected into the Text tool.</summary>
public static class TextRenderer
{
    private static IReadOnlyList<string>? _fontFamilies;

    public static IReadOnlyList<string> GetFontFamilies()
    {
        if (_fontFamilies is not null) return _fontFamilies;
        var list = SKFontManager.Default.FontFamilies
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (list.Count == 0) list.Add("Sans");
        _fontFamilies = list;
        return list;
    }

    public static string DefaultFontFamily()
    {
        var families = GetFontFamilies();
        string[] preferred = { "Inter", "DejaVu Sans", "Liberation Sans", "Noto Sans", "Ubuntu", "Cantarell", "Roboto", "Arial", "Sans" };
        foreach (var p in preferred)
        {
            var match = families.FirstOrDefault(f => string.Equals(f, p, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        return families[0];
    }

    private static SKTypeface ResolveTypeface(string family, SKFontStyle style)
    {
        var tf = SKTypeface.FromFamilyName(family, style);
        if (tf is not null) return tf;
        return SKFontManager.Default.MatchFamily(family, style) ?? SKTypeface.Default;
    }

    private static SKPaint CreatePaint(TextRenderRequest request, SKTypeface typeface) => new()
    {
        Typeface = typeface,
        TextSize = (float)Math.Max(4, request.FontSize),
        IsAntialias = request.Rendering != TextRenderingMode.Classic,
        Color = new SKColor(request.Color.R, request.Color.G, request.Color.B, request.Color.A),
        SubpixelText = request.Rendering == TextRenderingMode.Smooth,
    };

    private static readonly Dictionary<(int CodePoint, bool Bold, bool Italic), SKTypeface?> Fallbacks = new();

    private static float Measure(SKPaint paint, string text)
    {
        float width = 0;
        ForEachRun(paint, text, (run, runPaint) => width += runPaint.MeasureText(run));
        return width;
    }

    private static void Draw(SKCanvas canvas, string text, float x, float baseline, SKPaint paint) => ForEachRun(paint, text, (run, runPaint) =>
    {
        canvas.DrawText(run, x, baseline, runPaint);
        x += runPaint.MeasureText(run);
    });

    /// <summary>
    /// Splits the text where the chosen font lacks a character (emoji, other scripts), which another installed font
    /// then supplies. Without this such characters come out as empty boxes.
    /// </summary>
    private static void ForEachRun(SKPaint paint, string text, Action<string, SKPaint> action)
    {
        if (text.Length == 0) return;
        var main = paint.Typeface ?? SKTypeface.Default;
        if (main.ContainsGlyphs(text)) // almost always
        {
            action(text, paint);
            return;
        }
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
        lock (Fallbacks)
        {
            var key = (codePoint, main.IsBold, main.IsItalic);
            if (!Fallbacks.TryGetValue(key, out var fallback))
                Fallbacks[key] = fallback = SKFontManager.Default.MatchCharacter(null, main.FontStyle, null, codePoint);
            return fallback ?? main;
        }
    }

    public static TextMetrics Measure(TextRenderRequest request, int caretIndex)
    {
        var style = new SKFontStyle(
            request.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
            SKFontStyleWidth.Normal,
            request.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        using var typeface = ResolveTypeface(request.FontFamily, style);
        using var paint = CreatePaint(request, typeface);
        string text = request.Text ?? string.Empty;
        var lines = (text.Length == 0 ? " " : text).Split('\n');
        float lineHeight = (float)(Math.Max(4, request.FontSize) * 1.25);
        float maxWidth = 1;
        foreach (var line in lines) maxWidth = Math.Max(maxWidth, Measure(paint, line));
        int width = Math.Max(20, (int)Math.Ceiling(maxWidth) + 2 * LayerText.Margin);
        int height = Math.Max(20, (int)Math.Ceiling(lines.Length * lineHeight) + 2 * LayerText.Margin);

        int clampedCaret = Math.Clamp(caretIndex, 0, text.Length);
        int lineIdx = 0;
        int col = clampedCaret;
        int pos = 0;
        if (text.Length > 0)
        {
            var rawLines = text.Split('\n');
            for (int i = 0; i < rawLines.Length; i++)
            {
                int len = rawLines[i].Length;
                if (clampedCaret <= pos + len || i == rawLines.Length - 1)
                {
                    lineIdx = i;
                    col = Math.Clamp(clampedCaret - pos, 0, len);
                    break;
                }
                pos += len + 1;
            }
        }
        else
        {
            col = 0;
        }

        string activeLine = lineIdx < lines.Length ? lines[lineIdx] : string.Empty;
        if (text.Length == 0) activeLine = string.Empty;
        float lineWidth = text.Length == 0 ? 0 : Measure(paint, activeLine);
        float lineX = LayerText.Margin;
        if (request.Alignment == "Center") lineX += (maxWidth - lineWidth) / 2;
        else if (request.Alignment == "Right") lineX += maxWidth - lineWidth;

        string prefix = col > 0 && col <= activeLine.Length ? activeLine[..col] : string.Empty;
        float caretX = lineX + (prefix.Length > 0 ? Measure(paint, prefix) : 0);
        float caretTop = LayerText.Margin + lineIdx * lineHeight;
        float caretBottom = caretTop + (float)Math.Max(8, request.FontSize * 1.05);
        return new TextMetrics(width, height, caretX, caretTop, caretBottom);
    }

    public static Surface Render(TextRenderRequest request)
    {
        var style = new SKFontStyle(
            request.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
            SKFontStyleWidth.Normal,
            request.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        using var typeface = ResolveTypeface(request.FontFamily, style);
        using var paint = CreatePaint(request, typeface);
        var lines = (request.Text.Length == 0 ? " " : request.Text).Split('\n');
        float lineHeight = (float)(Math.Max(4, request.FontSize) * 1.25);
        float maxWidth = 1;
        foreach (var line in lines) maxWidth = Math.Max(maxWidth, Measure(paint, line));
        int width = (int)Math.Ceiling(maxWidth) + 2 * LayerText.Margin;
        int height = (int)Math.Ceiling(lines.Length * lineHeight) + 2 * LayerText.Margin;
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            float baseline = LayerText.Margin + (float)Math.Max(4, request.FontSize);
            foreach (var line in lines)
            {
                float x = LayerText.Margin;
                if (request.Alignment == "Center") x += (maxWidth - Measure(paint, line)) / 2;
                else if (request.Alignment == "Right") x += maxWidth - Measure(paint, line);
                Draw(canvas, line, x, baseline, paint);
                if (request.Underline)
                {
                    float w = Measure(paint, line);
                    canvas.DrawRect(x, baseline + 2, w, (float)Math.Max(1, request.FontSize / 16f), paint);
                }
                baseline += lineHeight;
            }
        }
        var span = bitmap.GetPixelSpan();
        var surface = new Surface(width, height);
        span.CopyTo(MemoryMarshal.AsBytes(surface.Pixels.AsSpan()));
        return surface;
    }
}

public static class BitmapHelper
{
    public static WriteableBitmap ToWriteableBitmap(Surface surface, int maxDimension = 0)
    {
        Surface? scaled = null;
        var source = surface;
        if (maxDimension > 0 && Math.Max(surface.Width, surface.Height) > maxDimension)
        {
            double scale = maxDimension / (double)Math.Max(surface.Width, surface.Height);
            scaled = Resampler.Resample(surface, Math.Max(1, (int)(surface.Width * scale)), Math.Max(1, (int)(surface.Height * scale)),
                ResamplingAlgorithm.Bilinear);
            source = scaled;
        }
        var bitmap = new WriteableBitmap(new PixelSize(source.Width, source.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var fb = bitmap.Lock())
        {
            var bytes = MemoryMarshal.AsBytes(source.Pixels.AsSpan()).ToArray();
            for (int y = 0; y < source.Height; y++)
            {
                Marshal.Copy(bytes, y * source.Width * 4, fb.Address + y * fb.RowBytes, source.Width * 4);
            }
        }
        scaled?.Dispose();
        return bitmap;
    }

    /// <summary>
    /// Layer thumbnail: downscaled with an area average (fast and alias-free at large reductions) and composited
    /// over a small checkerboard so transparent and partly transparent layers read as such.
    /// </summary>
    /// <param name="mask">The surface is a layer mask: show how much it lets through, from black to white.</param>
    public static WriteableBitmap ToThumbnail(Surface surface, int maxDimension, bool mask = false)
    {
        double scale = Math.Min(1.0, maxDimension / (double)Math.Max(surface.Width, surface.Height));
        int w = Math.Max(1, (int)Math.Round(surface.Width * scale)), h = Math.Max(1, (int)Math.Round(surface.Height * scale));
        using var small = scale < 1 ? Resampler.Resample(surface, w, h, ResamplingAlgorithm.SuperSampling) : surface.Clone();
        using var shown = new Surface(w, h);
        var light = new ColorBgra(236, 236, 240, 255);
        var dark = new ColorBgra(196, 196, 204, 255);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (mask)
                {
                    byte v = Layer.MaskValue(small[x, y]);
                    shown[x, y] = new ColorBgra(v, v, v, 255);
                    continue;
                }
                var checker = ((x / 6 + y / 6) & 1) == 0 ? light : dark;
                shown[x, y] = BlendOps.Blend(checker, small[x, y], LayerBlendMode.Normal);
            }
        return ToWriteableBitmap(shown);
    }

    public static void CopyInto(WriteableBitmap bitmap, Surface surface, RectI rect)
    {
        rect = rect.Intersect(surface.Bounds).Intersect(new RectI(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height));
        if (rect.IsEmpty) return;
        var row = new byte[rect.Width * 4];
        using var fb = bitmap.Lock();
        for (int y = rect.Y; y < rect.Bottom; y++)
        {
            var source = MemoryMarshal.AsBytes(surface.Pixels.AsSpan(y * surface.Width + rect.X, rect.Width));
            source.CopyTo(row);
            Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes + rect.X * 4, row.Length);
        }
    }

    public static Surface FromEncoded(Stream stream)
    {
        using var bitmap = SKBitmap.Decode(stream) ?? throw new InvalidDataException("Unsupported clipboard image.");
        var info = new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var converted = new SKBitmap(info);
        using (var canvas = new SKCanvas(converted))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(bitmap, 0, 0);
        }
        var surface = new Surface(bitmap.Width, bitmap.Height);
        converted.GetPixelSpan().CopyTo(MemoryMarshal.AsBytes(surface.Pixels.AsSpan()));
        return surface;
    }
}

public static class ClipboardService
{
    private static WriteableBitmap? _retainedBitmap;

    public static async Task SetImageAsync(Avalonia.Input.Platform.IClipboard clipboard, Surface surface)
    {
        // On X11, IClipboard.SetBitmapAsync stores a lazy DataTransfer reference and only calls
        // Bitmap.Save(...) later on SelectionRequest or clipboard flush. Disposing immediately would
        // leave the platform impl null and crash X11ClipboardImpl with a NullReferenceException.
        var bitmap = BitmapHelper.ToWriteableBitmap(surface);
        try
        {
            await clipboard.SetBitmapAsync(bitmap);
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }

        var previous = Interlocked.Exchange<WriteableBitmap?>(ref _retainedBitmap, bitmap);
        if (previous is not null && !ReferenceEquals(previous, bitmap))
        {
            previous.Dispose();
        }
    }

    public static async Task<Surface?> GetImageAsync(Avalonia.Input.Platform.IClipboard clipboard)
    {
        var bitmap = await clipboard.TryGetBitmapAsync();
        if (bitmap is null) return null;
        try
        {
            using var stream = new MemoryStream();
            bitmap.Save(stream);
            stream.Position = 0;
            return BitmapHelper.FromEncoded(stream);
        }
        finally
        {
            if (!ReferenceEquals(bitmap, _retainedBitmap))
            {
                bitmap.Dispose();
            }
        }
    }

    public static async Task SetTextAsync(Avalonia.Input.Platform.IClipboard clipboard, string text)
    {
        await clipboard.SetTextAsync(text);
        Interlocked.Exchange<WriteableBitmap?>(ref _retainedBitmap, null)?.Dispose();
    }
}

/// <summary>Loads the embedded BitBrushLX app icon, strips the outer white background via corner flood fill, and caches UI/window bitmaps.</summary>
public static class BrandIconService
{
    private static readonly Uri AssetUri = new("avares://BitBrush.App/Assets/bitbrushlx.jpg");
    private static WriteableBitmap? _uiBitmap;
    private static Avalonia.Controls.WindowIcon? _windowIcon;
    private static bool _initialized;

    public static WriteableBitmap? UiBitmap
    {
        get
        {
            EnsureLoaded();
            return _uiBitmap;
        }
    }

    public static Avalonia.Controls.WindowIcon? WindowIcon
    {
        get
        {
            EnsureLoaded();
            return _windowIcon;
        }
    }

    private static void EnsureLoaded()
    {
        if (_initialized) return;
        _initialized = true;
        try
        {
            if (!AssetLoader.Exists(AssetUri)) return;
            using var stream = AssetLoader.Open(AssetUri);
            using var decoded = BitmapHelper.FromEncoded(stream);
            using var clean = StripOuterWhiteAndCrop(decoded);
            using var sized = Resampler.Resample(clean, 256, 256, ResamplingAlgorithm.SuperSampling);
            _uiBitmap = BitmapHelper.ToWriteableBitmap(sized);
            _windowIcon = new Avalonia.Controls.WindowIcon(_uiBitmap);
        }
        catch
        {
            // Keep null fallback in headless environments.
        }
    }

    private static Surface StripOuterWhiteAndCrop(Surface src)
    {
        int w = src.Width;
        int h = src.Height;
        var result = src.Clone();
        var pixels = result.Pixels;

        var mask = SelectionMask.FromFlood(src, 0, 0, 30, FloodMode.Local); // ≈46 units, as before the quadratic tolerance curve
        var cov = mask.Coverage;

        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int idx = row + x;
                if (cov[idx] != 0)
                {
                    pixels[idx] = ColorBgra.Transparent;
                    continue;
                }

                // Softly feather any 1px near-white JPEG rim bordering the transparent exterior.
                bool touchesExterior =
                    (x > 0 && cov[idx - 1] != 0) ||
                    (x + 1 < w && cov[idx + 1] != 0) ||
                    (y > 0 && cov[idx - w] != 0) ||
                    (y + 1 < h && cov[idx + w] != 0);
                if (touchesExterior)
                {
                    var c = pixels[idx];
                    int minCh = Math.Min(c.R, Math.Min(c.G, c.B));
                    int maxCh = Math.Max(c.R, Math.Max(c.G, c.B));
                    if (minCh >= 200 && maxCh - minCh < 45)
                    {
                        double dist = Math.Sqrt((255 - c.R) * (255 - c.R) + (255 - c.G) * (255 - c.G) + (255 - c.B) * (255 - c.B));
                        byte alpha = (byte)Math.Clamp((int)Math.Round(dist * 2.6), 0, 255);
                        pixels[idx] = alpha == 0 ? ColorBgra.Transparent : c.WithAlpha(alpha);
                    }
                }

                if (pixels[idx].A > 16)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX < minX || maxY < minY) return result;

        int bw = maxX - minX + 1;
        int bh = maxY - minY + 1;
        int side = Math.Max(bw, bh);
        int pad = Math.Max(4, side / 20);
        int cropSide = side + pad * 2;
        var cropped = new Surface(cropSide, cropSide);
        int dstOffX = (cropSide - bw) / 2;
        int dstOffY = (cropSide - bh) / 2;
        for (int yy = 0; yy < bh; yy++)
        {
            int srcStart = (minY + yy) * w + minX;
            int dstStart = (dstOffY + yy) * cropSide + dstOffX;
            pixels.AsSpan(srcStart, bw).CopyTo(cropped.Pixels.AsSpan(dstStart, bw));
        }
        result.Dispose();
        return cropped;
    }
}
