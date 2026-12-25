using System.Runtime.InteropServices;
using BitBrush.Core;
using SkiaSharp;

namespace BitBrush.IO;

internal static class SkiaCodec
{
    private const long MaxFramePixels = 256L * 1024 * 1024;

    public static Surface ReadSurface(Stream stream)
    {
        using var codec = Open(stream, out var data);
        using (data) return Upright(Decode(codec), codec.EncodedOrigin);
    }

    /// <summary>Read an image file into a document: an animation as one layer per frame, anything else as a single layer.</summary>
    public static LoadResult ReadDocument(Stream stream, string? fileName, string typeName)
    {
        using var codec = Open(stream, out var data);
        using (data)
        {
            string? notice = null;
            var layers = new List<Layer>();
            if (codec.FrameCount > 1)
            {
                // Frames are full pictures in memory: a long film could need more than there is.
                int count = (int)Math.Clamp(MaxFramePixels / Math.Max(1L, (long)codec.Info.Width * codec.Info.Height), 1, codec.FrameCount);
                if (count < codec.FrameCount) notice = $"Only the first {count} of {codec.FrameCount} frames were opened: the animation is very large.";
                layers = DecodeFrames(codec, count);
            }
            else layers.Add(new Layer(Upright(Decode(codec), codec.EncodedOrigin), "Background") { IsBackground = true });

            var doc = new Document(layers[0].Width, layers[0].Height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
            doc.ReplaceLayers(layers);
            PhotoInfo.Read(data.ToArray(), doc);
            return new LoadResult { Document = doc, FileTypeName = typeName, Notice = notice };
        }
    }

    private static SKCodec Open(Stream stream, out SKData data)
    {
        data = SKData.Create(stream) ?? throw new InvalidDataException("The image could not be read.");
        var codec = SKCodec.Create(data);
        if (codec is not null) return codec;
        data.Dispose();
        throw new InvalidDataException("The image could not be decoded.");
    }

    /// <summary>
    /// The pixels as this app keeps them: 8 bits, straight alpha, sRGB. The file's own color profile says which colors
    /// its numbers stand for, and phones often use a wider range than sRGB; taken as they are, such photos look dull.
    /// </summary>
    private static SKImageInfo Target(SKCodec codec)
        => new(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Unpremul, SKColorSpace.CreateSrgb());

    private static unsafe Surface Decode(SKCodec codec)
    {
        var info = Target(codec);
        var surface = new Surface(info.Width, info.Height);
        fixed (ColorBgra* pixels = surface.Pixels)
        {
            // An incomplete file still gives the part that is there.
            if (codec.GetPixels(info, (IntPtr)pixels) is SKCodecResult.Success or SKCodecResult.IncompleteInput or SKCodecResult.ErrorInInput) return surface;
        }
        // Not every decoder can convert on its own: let it decode its way and convert afterwards.
        using var bitmap = SKBitmap.Decode(codec) ?? throw new InvalidDataException("The image could not be decoded.");
        using var image = SKImage.FromBitmap(bitmap);
        fixed (ColorBgra* pixels = surface.Pixels)
        {
            if (!image.ReadPixels(info.WithAlphaType(SKAlphaType.Unpremul), (IntPtr)pixels, info.RowBytes, 0, 0)) throw new InvalidDataException("The image could not be decoded.");
        }
        return surface;
    }

    private static unsafe List<Layer> DecodeFrames(SKCodec codec, int count)
    {
        var info = Target(codec).WithAlphaType(SKAlphaType.Unpremul);
        var frames = codec.FrameInfo;
        var layers = new List<Layer>(count);
        for (int i = 0; i < count; i++)
        {
            // A frame may only hold what is new in it, on top of an earlier one.
            int basis = frames[i].RequiredFrame;
            var surface = basis >= 0 && basis < i ? layers[basis].Surface.Clone() : new Surface(info.Width, info.Height);
            fixed (ColorBgra* pixels = surface.Pixels)
            {
                var result = codec.GetPixels(info, (IntPtr)pixels, info.RowBytes, new SKCodecOptions(i, basis >= 0 && basis < i ? basis : -1));
                if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput or SKCodecResult.ErrorInInput))
                    throw new InvalidDataException($"Frame {i + 1} of the animation could not be decoded.");
            }
            layers.Add(new Layer(surface, $"Frame {i + 1}") { FrameDelay = frames[i].Duration > 0 ? frames[i].Duration : 100, IsBackground = i == 0 });
        }
        return layers;
    }

    /// <summary>
    /// Cameras store the picture as the sensor saw it and note in the EXIF data which way is up. Turn the pixels, so
    /// that a portrait photo opens upright; saving then writes them that way.
    /// </summary>
    private static Surface Upright(Surface s, SKEncodedOrigin origin) => origin switch
    {
        SKEncodedOrigin.TopRight => ImageOps.FlipHorizontal(s),
        SKEncodedOrigin.BottomRight => ImageOps.Rotate180(s),
        SKEncodedOrigin.BottomLeft => ImageOps.FlipVertical(s),
        SKEncodedOrigin.LeftTop => ImageOps.FlipHorizontal(ImageOps.Rotate90(s, clockwise: true)),
        SKEncodedOrigin.RightTop => ImageOps.Rotate90(s, clockwise: true),
        SKEncodedOrigin.RightBottom => ImageOps.FlipHorizontal(ImageOps.Rotate90(s, clockwise: false)),
        SKEncodedOrigin.LeftBottom => ImageOps.Rotate90(s, clockwise: false),
        _ => s,
    };

    /// <summary>The image on white, for formats without transparency: elsewhere the hidden color of transparent pixels would show.</summary>
    public static Surface OnWhite(Surface surface)
    {
        var result = new Surface(surface.Width, surface.Height);
        for (int i = 0; i < surface.Pixels.Length; i++)
        {
            var c = surface.Pixels[i];
            double a = c.A / 255.0, white = 255 * (1 - a);
            result.Pixels[i] = new ColorBgra(ByteMath.Clamp(c.B * a + white), ByteMath.Clamp(c.G * a + white), ByteMath.Clamp(c.R * a + white), 255);
        }
        return result;
    }

    public static unsafe byte[] Encode(Surface surface, SKEncodedImageFormat format, int quality, bool lossless = false)
    {
        var info = new SKImageInfo(surface.Width, surface.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        fixed (ColorBgra* pixels = surface.Pixels)
        {
            using var pixmap = new SKPixmap(info, (IntPtr)pixels);
            using var data = lossless && format == SKEncodedImageFormat.Webp
                ? pixmap.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 75)) // here the number is effort, not quality
                : pixmap.Encode(format, Math.Clamp(quality, 0, 100));
            return data?.ToArray() ?? throw new InvalidOperationException($"Skia encoder rejected {format}.");
        }
    }
}

public sealed class PngFileType : IFileType
{
    public string Id => "png";
    public string Name => "Portable Network Graphics (PNG)";
    public IReadOnlyList<string> Extensions => new[] { ".png" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null) => SkiaCodec.ReadDocument(stream, fileName, Name);

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        var exif = PhotoInfo.ForSaving(document, options);
        if (options.BitDepth != SaveBitDepth.TwentyFour) { PngCodec.Write(stream, flat, true, document.Dpi, exif); return; }
        using var opaque = SkiaCodec.OnWhite(flat);
        PngCodec.Write(stream, opaque, false, document.Dpi, exif);
    }
}

public sealed class JpegFileType : IFileType
{
    public string Id => "jpeg";
    public string Name => "JPEG";
    public IReadOnlyList<string> Extensions => new[] { ".jpg", ".jpeg", ".jpe", ".jfif" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null) => SkiaCodec.ReadDocument(stream, fileName, Name);

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        using var opaque = SkiaCodec.OnWhite(flat);
        var jpeg = SkiaCodec.Encode(opaque, SKEncodedImageFormat.Jpeg, options.Quality);
        stream.Write(PhotoInfo.IntoJpeg(jpeg, document.Dpi, PhotoInfo.ForSaving(document, options)));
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
        var surface = BmpCodec.Read(stream, out double dpi);
        var doc = new Document(surface.Width, surface.Height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        if (dpi >= 1) doc.Dpi = dpi;
        return new LoadResult { Document = doc, FileTypeName = Name };
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        // Most programs ignore the alpha channel of a BMP, so 32 bit is only written when there is transparency to keep.
        bool transparent = Array.Exists(flat.Pixels, c => c.A != 255);
        if (transparent && options.BitDepth == SaveBitDepth.ThirtyTwo) { BmpCodec.Write(stream, flat, alpha: true, document.Dpi); return; }
        using var opaque = SkiaCodec.OnWhite(flat);
        BmpCodec.Write(stream, opaque, alpha: false, document.Dpi);
    }
}

public sealed class GifFileType : IFileType
{
    public string Id => "gif";
    public string Name => "GIF";
    public IReadOnlyList<string> Extensions => new[] { ".gif" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null) => SkiaCodec.ReadDocument(stream, fileName, Name);

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        var plan = LayerPlan.Of(document);
        if (!options.Animate || plan.Count < 2)
        {
            using var flat = document.Flatten();
            GifCodec.Write(stream, flat);
            return;
        }
        var frames = Enumerable.Range(0, plan.Count).Select(i => (plan.RenderFrame(i, document.Width, document.Height),
            options.SameDelay || plan.FrameDelay(i) <= 0 ? options.FrameDelay : plan.FrameDelay(i))).ToList();
        try { GifCodec.Write(stream, frames, options.Loop); }
        finally { foreach (var (picture, _) in frames) picture.Dispose(); }
    }
}

public sealed class WebPFileType : IFileType
{
    public string Id => "webp";
    public string Name => "WebP";
    public IReadOnlyList<string> Extensions => new[] { ".webp" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null) => SkiaCodec.ReadDocument(stream, fileName, Name);

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        var webp = SkiaCodec.Encode(flat, SKEncodedImageFormat.Webp, options.Quality, options.Lossless);
        bool alpha = Array.Exists(flat.Pixels, c => c.A != 255);
        stream.Write(PhotoInfo.IntoWebP(webp, flat.Width, flat.Height, alpha, PhotoInfo.ForSaving(document, options)));
    }
}

public sealed class IcoFileType : IFileType
{
    public string Id => "ico";
    public string Name => "Icon (ICO/CUR)";
    public IReadOnlyList<string> Extensions => new[] { ".ico", ".cur" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null) => SkiaCodec.ReadDocument(stream, fileName, Name);

    /// <summary>The largest image an icon file can hold.</summary>
    public const int MaxSize = 256;

    public static IReadOnlyList<int> StandardSizes { get; } = new[] { 16, 24, 32, 48, 64, 128, 256 };

    /// <summary>The sizes worth writing for a picture: the usual ones it is large enough for, and its own when that is unusual.</summary>
    public static IReadOnlyList<int> SuggestSizes(int width, int height)
    {
        int own = Math.Min(MaxSize, Math.Max(width, height));
        return StandardSizes.Where(s => s <= own && (s is 16 or 32 or 48 or 256)).Append(own).Distinct().OrderBy(s => s).ToList();
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        var images = new List<(int Width, int Height, byte[] Png)>();
        void Add(Surface image)
        {
            using var png = new MemoryStream();
            PngCodec.Write(png, image);
            images.Add((image.Width, image.Height, png.ToArray()));
        }
        var sizes = options.IconSizes.Where(s => s is > 0 and <= MaxSize).Distinct().OrderBy(s => s).ToList();
        if (sizes.Count == 0)
        {
            using var own = Fit(flat, null);
            Add(own);
        }
        foreach (int size in sizes)
        {
            using var image = Fit(flat, size);
            Add(image);
        }

        using var bw = new System.IO.BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        bw.Write((ushort)0);          // reserved
        bw.Write((ushort)1);          // type: icon
        bw.Write((ushort)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach (var (width, height, png) in images)
        {
            bw.Write((byte)(width >= 256 ? 0 : width));
            bw.Write((byte)(height >= 256 ? 0 : height));
            bw.Write((byte)0);        // palette count
            bw.Write((byte)0);        // reserved
            bw.Write((ushort)1);      // planes
            bw.Write((ushort)32);     // bit count
            bw.Write(png.Length);
            bw.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, _, png) in images) bw.Write(png);
        bw.Flush();
    }

    /// <summary>The picture scaled into a square of the given size and centred on it, or, without a size, only shrunk if it is too large.</summary>
    private static Surface Fit(Surface source, int? size)
    {
        double scale = (size ?? Math.Min(MaxSize, Math.Max(source.Width, source.Height))) / (double)Math.Max(source.Width, source.Height);
        int width = Math.Max(1, (int)Math.Round(source.Width * scale)), height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var scaled = width == source.Width && height == source.Height ? source.Clone()
            // Pixel art enlarged by a whole factor stays sharp.
            : Resampler.Resample(source, width, height, scale > 1 && scale == Math.Floor(scale) ? ResamplingAlgorithm.NearestNeighbor : ResamplingAlgorithm.AdaptiveBestQuality);
        if (size is not { } edge || (width == edge && height == edge)) return scaled;
        using (scaled)
        {
            var square = new Surface(edge, edge);
            int left = (edge - width) / 2, top = (edge - height) / 2;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++) square[left + x, top + y] = scaled[x, y];
            return square;
        }
    }
}

public sealed class AvifFileType : IFileType
{
    public string Id => "avif";
    public string Name => "AVIF (optional)";
    public IReadOnlyList<string> Extensions => new[] { ".avif" };
    public bool CanRead => true;
    public bool CanWrite => false;
    public LoadResult Read(Stream stream, string? fileName = null) => SkiaCodec.ReadDocument(stream, fileName, Name);
    public void Write(Stream stream, Document document, SaveOptions options) => throw new NotSupportedException("AVIF writing is not available in this build.");
}

public sealed class JxlFileType : IFileType
{
    public string Id => "jxl";
    public string Name => "JPEG XL (optional)";
    public IReadOnlyList<string> Extensions => new[] { ".jxl" };
    public bool CanRead => true;
    public bool CanWrite => false;
    public LoadResult Read(Stream stream, string? fileName = null) => SkiaCodec.ReadDocument(stream, fileName, Name);
    public void Write(Stream stream, Document document, SaveOptions options) => throw new NotSupportedException("JPEG XL writing is not available in this build.");
}
