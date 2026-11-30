using System.Runtime.InteropServices;
using BitBrush.Core;
using SkiaSharp;

namespace BitBrush.IO;

internal static class SkiaCodec
{
    public static Surface ReadSurface(Stream stream)
    {
        using var bitmap = SKBitmap.Decode(stream) ?? throw new InvalidDataException("The image could not be decoded.");
        var info = new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var converted = new SKBitmap(info);
        using (var canvas = new SKCanvas(converted))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(bitmap, 0, 0);
        }
        var span = converted.GetPixelSpan();
        var surface = new Surface(bitmap.Width, bitmap.Height);
        span.CopyTo(MemoryMarshal.AsBytes(surface.Pixels.AsSpan()));
        return surface;
    }

    public static void WriteSurface(Stream stream, Surface surface, SKEncodedImageFormat format, int quality, bool lossless = false)
    {
        var info = new SKImageInfo(surface.Width, surface.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var bytes = MemoryMarshal.AsBytes(surface.Pixels.AsSpan()).ToArray();
        using var image = SKImage.FromPixelCopy(info, bytes);
        using var data = image.Encode(format, Math.Clamp(quality, 0, 100));
        if (data is null) throw new InvalidOperationException($"Skia encoder rejected {format}.");
        data.SaveTo(stream);
    }

    public static Surface DecodeToDocument(Surface surface) => surface;
}

public sealed class PngFileType : IFileType
{
    public string Id => "png";
    public string Name => "Portable Network Graphics (PNG)";
    public IReadOnlyList<string> Extensions => new[] { ".png" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null)
    {
        var surface = SkiaCodec.ReadSurface(stream);
        var doc = new Document(surface.Width, surface.Height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        doc.Layers[0].Name = "Background";
        return new LoadResult { Document = doc, FileTypeName = Name };
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        PngCodec.Write(stream, flat, options.BitDepth != SaveBitDepth.TwentyFour);
    }
}

public sealed class JpegFileType : IFileType
{
    public string Id => "jpeg";
    public string Name => "JPEG";
    public IReadOnlyList<string> Extensions => new[] { ".jpg", ".jpeg", ".jpe", ".jfif" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null)
    {
        var surface = SkiaCodec.ReadSurface(stream);
        var doc = new Document(surface.Width, surface.Height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        return new LoadResult { Document = doc, FileTypeName = Name };
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        var opaque = new Surface(flat.Width, flat.Height, ColorBgra.White);
        for (int i = 0; i < flat.Pixels.Length; i++)
        {
            var c = flat.Pixels[i];
            opaque.Pixels[i] = new ColorBgra(
                ByteMath.Clamp(c.B * (c.A / 255.0) + 255 * (1 - c.A / 255.0)),
                ByteMath.Clamp(c.G * (c.A / 255.0) + 255 * (1 - c.A / 255.0)),
                ByteMath.Clamp(c.R * (c.A / 255.0) + 255 * (1 - c.A / 255.0)), 255);
        }
        SkiaCodec.WriteSurface(stream, opaque, SKEncodedImageFormat.Jpeg, options.Quality);
    }
}

public sealed class BmpFileType : IFileType
{
    public string Id => "bmp";
    public string Name => "Bitmap (BMP)";
    public IReadOnlyList<string> Extensions => new[] { ".bmp", ".dib" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null)
    {
        var surface = BmpCodec.Read(stream);
        var doc = new Document(surface.Width, surface.Height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        return new LoadResult { Document = doc, FileTypeName = Name };
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        BmpCodec.Write(stream, flat, options.BitDepth == SaveBitDepth.ThirtyTwo);
    }
}

public sealed class GifFileType : IFileType
{
    public string Id => "gif";
    public string Name => "GIF";
    public IReadOnlyList<string> Extensions => new[] { ".gif" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null)
    {
        var surface = SkiaCodec.ReadSurface(stream);
        var doc = new Document(surface.Width, surface.Height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        return new LoadResult { Document = doc, FileTypeName = Name };
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        GifCodec.Write(stream, flat);
    }
}

public sealed class WebPFileType : IFileType
{
    public string Id => "webp";
    public string Name => "WebP";
    public IReadOnlyList<string> Extensions => new[] { ".webp" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null)
    {
        var surface = SkiaCodec.ReadSurface(stream);
        var doc = new Document(surface.Width, surface.Height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        return new LoadResult { Document = doc, FileTypeName = Name };
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        SkiaCodec.WriteSurface(stream, flat, SKEncodedImageFormat.Webp, options.Quality);
    }
}

public sealed class IcoFileType : IFileType
{
    public string Id => "ico";
    public string Name => "Icon (ICO/CUR)";
    public IReadOnlyList<string> Extensions => new[] { ".ico", ".cur" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null)
    {
        var surface = SkiaCodec.ReadSurface(stream);
        var doc = new Document(surface.Width, surface.Height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        return new LoadResult { Document = doc, FileTypeName = Name };
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        using var png = new MemoryStream();
        PngCodec.Write(png, flat);
        var data = png.ToArray();
        using var bw = new System.IO.BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        bw.Write((ushort)0);          // reserved
        bw.Write((ushort)1);          // type: icon
        bw.Write((ushort)1);          // count
        bw.Write((byte)(flat.Width >= 256 ? 0 : flat.Width));
        bw.Write((byte)(flat.Height >= 256 ? 0 : flat.Height));
        bw.Write((byte)0);            // palette count
        bw.Write((byte)0);            // reserved
        bw.Write((ushort)1);          // planes
        bw.Write((ushort)32);         // bit count
        bw.Write(data.Length);
        bw.Write(22);                 // data offset
        bw.Write(data);
        bw.Flush();
    }
}

public sealed class AvifFileType : IFileType
{
    public string Id => "avif";
    public string Name => "AVIF (optional)";
    public IReadOnlyList<string> Extensions => new[] { ".avif" };
    public bool CanRead => true;
    public bool CanWrite => false;
    public LoadResult Read(Stream stream, string? fileName = null)
    {
        var surface = SkiaCodec.ReadSurface(stream);
        var doc = new Document(surface.Width, surface.Height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        return new LoadResult { Document = doc, FileTypeName = Name };
    }
    public void Write(Stream stream, Document document, SaveOptions options) => throw new NotSupportedException("AVIF writing is not available in this build.");
}

public sealed class JxlFileType : IFileType
{
    public string Id => "jxl";
    public string Name => "JPEG XL (optional)";
    public IReadOnlyList<string> Extensions => new[] { ".jxl" };
    public bool CanRead => true;
    public bool CanWrite => false;
    public LoadResult Read(Stream stream, string? fileName = null)
    {
        var surface = SkiaCodec.ReadSurface(stream);
        var doc = new Document(surface.Width, surface.Height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        return new LoadResult { Document = doc, FileTypeName = Name };
    }
    public void Write(Stream stream, Document document, SaveOptions options) => throw new NotSupportedException("JPEG XL writing is not available in this build.");
}
