using BitBrush.Core;

namespace BitBrush.IO;

public enum SaveBitDepth
{
    Eight = 8,
    Sixteen = 16,
    TwentyFour = 24,
    ThirtyTwo = 32,
}

public sealed class SaveOptions
{
    public int Quality { get; set; } = 90;
    public bool Lossless { get; set; }
    public SaveBitDepth BitDepth { get; set; } = SaveBitDepth.ThirtyTwo;
    public string? FormatSpecific { get; set; }
    /// <summary>Edge lengths of the images in an icon file; empty for one image in the size of the picture.</summary>
    public IReadOnlyList<int> IconSizes { get; set; } = Array.Empty<int>();
    /// <summary>Date, camera, place and so on, as they came with the photo.</summary>
    public PhotoInfoMode PhotoInfo { get; set; }
    /// <summary>Write every visible layer as a frame of an animation, from the bottom up, instead of one flat picture (GIF).</summary>
    public bool Animate { get; set; }
    /// <summary>How long the frames that do not say so themselves are shown, in milliseconds.</summary>
    public int FrameDelay { get; set; } = 100;
    /// <summary>Show this delay for all frames, whatever the layers say.</summary>
    public bool SameDelay { get; set; }
    public bool Loop { get; set; } = true;
}

public sealed class LoadResult
{
    public required Document Document { get; init; }
    public required string FileTypeName { get; init; }
    /// <summary>Something about the loaded image that the user should know, such as frames that had to be left out.</summary>
    public string? Notice { get; init; }
}

/// <summary>
/// File type contract. Each format declares its extensions, read/write
/// capabilities and per-format save options.
/// </summary>
public interface IFileType
{
    string Id { get; }
    string Name { get; }
    IReadOnlyList<string> Extensions { get; }
    bool CanRead { get; }
    bool CanWrite { get; }
    LoadResult Read(Stream stream, string? fileName = null);
    void Write(Stream stream, Document document, SaveOptions options);
}

public static class FileTypeRegistry
{
    private static readonly List<IFileType> _types = new();

    static FileTypeRegistry()
    {
        Register(new BblxFileType());
        Register(new PngFileType());
        Register(new JpegFileType());
        Register(new BmpFileType());
        Register(new GifFileType());
        Register(new WebPFileType());
        Register(new TiffFileType());
        Register(new TgaFileType());
        Register(new DdsFileType());
        Register(new IcoFileType());
        Register(new AvifFileType());
        Register(new JxlFileType());
    }

    public static IReadOnlyList<IFileType> All => _types;

    public static void Register(IFileType type)
    {
        if (_types.Any(t => string.Equals(t.Id, type.Id, StringComparison.OrdinalIgnoreCase))) return;
        _types.Add(type);
    }

    /// <summary>Stop offering a plugin's file type.</summary>
    public static bool Unregister(IFileType type) => _types.Remove(type);

    public static IFileType? ForExtension(string path)
    {
        string ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        return _types.FirstOrDefault(t => t.Extensions.Any(e => string.Equals(e.TrimStart('.'), ext, StringComparison.OrdinalIgnoreCase)));
    }

    public static IFileType? ForFile(string path)
    {
        var byExt = ForExtension(path);
        if (byExt is not null) return byExt;
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[12];
        int read = stream.Read(header);
        if (read >= 8 && header[0] == 0x89 && header[1] == 0x50) return Find("png");
        if (read >= 2 && header[0] == 0xFF && header[1] == 0xD8) return Find("jpeg");
        if (read >= 2 && header[0] == 'B' && header[1] == 'M') return Find("bmp");
        if (read >= 4 && header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F') return Find("webp");
        if (read >= 4 && header[0] == 'D' && header[1] == 'D' && header[2] == 'S' && header[3] == ' ') return Find("dds");
        if (read >= 4 && (header[0] == 'I' && header[1] == 'I' && header[2] == 42 || header[0] == 'M' && header[1] == 'M' && header[3] == 42)) return Find("tiff");
        return null;
    }

    public static IFileType? Find(string id) => _types.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
}

public static class ImageIO
{
    /// <summary>Load a file: a native document with its layers, an animation with a layer for every frame, anything else as one layer.</summary>
    public static LoadResult Load(string path)
    {
        var type = FileTypeRegistry.ForFile(path) ?? throw new NotSupportedException($"Unsupported file type: {Path.GetFileName(path)}");
        if (!type.CanRead) throw new NotSupportedException($"{type.Name} is not readable in this build.");
        using var stream = File.OpenRead(path);
        var result = type.Read(stream, path);
        result.Document.FilePath = path;
        result.Document.Name = Path.GetFileNameWithoutExtension(path);
        result.Document.MarkSaved();
        return result;
    }

    /// <summary>Load a file as one picture: all its layers merged, but of an animation only the first frame.</summary>
    public static Surface LoadPicture(string path)
    {
        using var document = Load(path).Document;
        bool frames = document.LayerCount > 1 && document.Layers.All(l => l.FrameDelay > 0);
        return frames ? document.Layers[0].Surface.Clone() : document.Flatten();
    }

    public static void Save(Document document, string path, SaveOptions? options = null)
    {
        var type = FileTypeRegistry.ForExtension(path) ?? throw new NotSupportedException($"Unsupported file type: {Path.GetExtension(path)}");
        if (!type.CanWrite) throw new NotSupportedException($"{type.Name} is not writable in this build.");
        using var stream = File.Create(path);
        type.Write(stream, document, options ?? new SaveOptions());
        document.FilePath = path;
        document.MarkSaved();
    }
}
