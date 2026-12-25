using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using BitBrush.Core;

namespace BitBrush.IO;

/// <summary>
/// Native BitBrushLX document: a zip containing <c>document.json</c>, per-layer lossless PNGs and a
/// <c>thumbnail.png</c>. Designed for BitBrushLX (ADR-0004).
/// </summary>
public sealed class BblxFileType : IFileType
{
    /// <summary>
    /// 1 is the original form. 2 adds layer masks, clipped layers, and folders that are hidden, faded or blended. It is
    /// only written when there are any: a version that does not know them would show a different picture. Everything else
    /// that was added since is ignored harmlessly.
    /// </summary>
    public const int CurrentVersion = 2;

    public string Id => "bblx";
    public string Name => "BitBrushLX Document";
    public IReadOnlyList<string> Extensions => new[] { ".bblx" };
    public bool CanRead => true;
    public bool CanWrite => true;

    private sealed class LayerDto
    {
        public string Name { get; set; } = "Layer";
        public bool Visible { get; set; } = true;
        public int Opacity { get; set; } = 255;
        public string BlendMode { get; set; } = "Normal";
        public bool IsBackground { get; set; }
        public string File { get; set; } = string.Empty;
        public string? MaskFile { get; set; }
        public bool LockTransparency { get; set; }
        public int FrameDelay { get; set; }
        public TextDto? Text { get; set; }
        /// <summary>The folder the layer is in, as an index into <see cref="DocumentDto.Folders"/>.</summary>
        public int? Folder { get; set; }
        public bool Clipped { get; set; }
    }

    private sealed class FolderDto
    {
        public string Name { get; set; } = "Folder";
        public bool Visible { get; set; } = true;
        public int Opacity { get; set; } = 255;
        /// <summary>Missing for a folder that passes its layers through.</summary>
        public string? BlendMode { get; set; }
        public bool Expanded { get; set; } = true;
        /// <summary>The folder it is in, which always comes earlier in the list.</summary>
        public int? Folder { get; set; }
    }

    private sealed class TextDto
    {
        public string Content { get; set; } = string.Empty;
        public string FontFamily { get; set; } = "Sans";
        public double FontSize { get; set; } = 36;
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Underline { get; set; }
        public string Alignment { get; set; } = "Left";
        public string Rendering { get; set; } = "Smooth";
        public string Color { get; set; } = "FF000000";
        public double X { get; set; }
        public double Y { get; set; }
        public double AngleDegrees { get; set; }
    }

    private sealed class GuideDto
    {
        public bool Vertical { get; set; }
        public double Position { get; set; }
    }

    private sealed class DocumentDto
    {
        public int Version { get; set; } = 1;
        public int Width { get; set; }
        public int Height { get; set; }
        public double Dpi { get; set; } = 96;
        public string Unit { get; set; } = "Pixel";
        public string Name { get; set; } = "Untitled";
        public List<LayerDto> Layers { get; set; } = new();
        public int ActiveLayer { get; set; }
        public List<FolderDto>? Folders { get; set; }
        public int? ActiveFolder { get; set; }
        public List<GuideDto>? Guides { get; set; }
        public Dictionary<string, string> Metadata { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public LoadResult Read(Stream stream, string? fileName = null)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var docEntry = zip.GetEntry("document.json") ?? throw new InvalidDataException("Missing document.json.");
        DocumentDto dto;
        using (var ds = docEntry.Open())
        {
            dto = JsonSerializer.Deserialize<DocumentDto>(ds, JsonOptions) ?? throw new InvalidDataException("Invalid document.json.");
        }
        if (dto.Version > CurrentVersion) throw new InvalidDataException($"Document version {dto.Version} is newer than this build supports.");
        var doc = new Document(dto.Width, dto.Height, dto.Name)
        {
            Dpi = dto.Dpi,
            Unit = Enum.TryParse<MeasurementUnit>(dto.Unit, out var unit) ? unit : MeasurementUnit.Pixel,
        };
        var folders = new List<LayerFolder>();
        LayerFolder? FolderAt(int? index) => index is { } i && i >= 0 && i < folders.Count ? folders[i] : null;
        foreach (var folderDto in dto.Folders ?? new())
        {
            folders.Add(new LayerFolder(folderDto.Name)
            {
                Visible = folderDto.Visible,
                Opacity = (byte)Math.Clamp(folderDto.Opacity, 0, 255),
                BlendMode = Enum.TryParse<LayerBlendMode>(folderDto.BlendMode, out var mode) ? mode : null,
                Expanded = folderDto.Expanded,
                Folder = FolderAt(folderDto.Folder),
            });
        }
        var layers = new List<Layer>();
        foreach (var layerDto in dto.Layers)
        {
            var surface = ReadLayer(layerDto.File, ColorBgra.Transparent);
            var layer = new Layer(surface, layerDto.Name)
            {
                Visible = layerDto.Visible,
                Opacity = (byte)Math.Clamp(layerDto.Opacity, 0, 255),
                BlendMode = Enum.TryParse<LayerBlendMode>(layerDto.BlendMode, out var blend) ? blend : LayerBlendMode.Normal,
                IsBackground = layerDto.IsBackground,
                LockTransparency = layerDto.LockTransparency,
                FrameDelay = Math.Max(0, layerDto.FrameDelay),
                Mask = layerDto.MaskFile is { } mask ? new Layer(ReadLayer(mask, ColorBgra.White), "Mask") : null,
                Text = ToText(layerDto.Text),
                Folder = FolderAt(layerDto.Folder),
                Clipped = layerDto.Clipped,
            };
            layers.Add(layer);
        }
        if (layers.Count == 0) throw new InvalidDataException("Document has no layers.");
        doc.ReplaceLayers(layers);
        doc.ActiveLayerIndex = dto.ActiveLayer;
        if (FolderAt(dto.ActiveFolder) is { } selected) doc.ActiveFolder = selected;
        if (dto.Guides is not null) doc.Guides = dto.Guides.Where(g => double.IsFinite(g.Position)).Select(g => new Guide(g.Vertical, g.Position)).ToList();
        foreach (var kv in dto.Metadata) doc.Metadata[kv.Key] = kv.Value;
        doc.MarkSaved();
        return new LoadResult { Document = doc, FileTypeName = Name };

        Surface ReadLayer(string file, ColorBgra empty)
        {
            var entry = zip.GetEntry(file) ?? throw new InvalidDataException($"Missing layer data: {file}");
            using var es = entry.Open();
            using var ms = new MemoryStream();
            es.CopyTo(ms);
            ms.Position = 0;
            if (!PngCodec.TryRead(ms, out var surface))
            {
                ms.Position = 0;
                surface = SkiaCodec.ReadSurface(ms);
            }
            if (surface.Width == dto.Width && surface.Height == dto.Height) return surface;
            var fitted = new Surface(dto.Width, dto.Height, empty);
            fitted.CopyFrom(surface);
            surface.Dispose();
            return fitted;
        }
    }

    private static LayerText? ToText(TextDto? t)
    {
        if (t is null || !double.IsFinite(t.FontSize) || !double.IsFinite(t.X) || !double.IsFinite(t.Y) || !double.IsFinite(t.AngleDegrees)) return null;
        ColorBgra color;
        try { color = ColorBgra.FromHex(t.Color); }
        catch (FormatException) { color = ColorBgra.Black; }
        return new LayerText(t.Content, t.FontFamily, Math.Clamp(t.FontSize, 1, 2000), t.Bold, t.Italic, t.Underline, t.Alignment,
            Enum.TryParse<TextRenderingMode>(t.Rendering, out var rendering) ? rendering : TextRenderingMode.Smooth, color, t.X, t.Y, t.AngleDegrees);
    }

    private static TextDto? FromText(LayerText? t) => t is null ? null : new TextDto
    {
        Content = t.Content, FontFamily = t.FontFamily, FontSize = t.FontSize, Bold = t.Bold, Italic = t.Italic, Underline = t.Underline,
        Alignment = t.Alignment, Rendering = t.Rendering.ToString(), Color = t.Color.ToHex(), X = t.X, Y = t.Y, AngleDegrees = t.AngleDegrees,
    };

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        var folders = document.Folders.ToList();
        int? IndexOf(LayerFolder? folder) => folder is null ? null : folders.IndexOf(folder);
        bool newer = document.Layers.Any(l => l.Mask is not null || l.Clipped) || folders.Any(f => !f.Visible || f.Opacity != 255 || f.BlendMode is not null);
        var dto = new DocumentDto
        {
            Width = document.Width,
            Height = document.Height,
            Dpi = document.Dpi,
            Unit = document.Unit.ToString(),
            Name = document.Name,
            Version = newer ? 2 : 1,
            ActiveLayer = document.ActiveLayerIndex,
            ActiveFolder = IndexOf(document.ActiveFolder),
            Folders = folders.Count == 0 ? null : folders.Select(f => new FolderDto
            {
                Name = f.Name, Visible = f.Visible, Opacity = f.Opacity, BlendMode = f.BlendMode?.ToString(), Expanded = f.Expanded, Folder = IndexOf(f.Folder),
            }).ToList(),
            Guides = document.Guides.Count == 0 ? null : document.Guides.Select(g => new GuideDto { Vertical = g.Vertical, Position = g.Position }).ToList(),
        };
        for (int i = 0; i < document.Layers.Count; i++)
        {
            var layer = document.Layers[i];
            string file = $"layers/{i:D4}.png";
            dto.Layers.Add(new LayerDto
            {
                Name = layer.Name,
                Visible = layer.Visible,
                Opacity = layer.Opacity,
                BlendMode = layer.BlendMode.ToString(),
                IsBackground = layer.IsBackground,
                File = file,
                MaskFile = layer.Mask is null ? null : $"layers/{i:D4}-mask.png",
                LockTransparency = layer.LockTransparency,
                FrameDelay = layer.FrameDelay,
                Text = FromText(layer.Text),
                Folder = IndexOf(layer.Folder),
                Clipped = layer.Clipped,
            });
            WriteLayer(file, layer.Surface);
            if (layer.Mask is not null) WriteLayer($"layers/{i:D4}-mask.png", layer.Mask.Surface);
        }

        void WriteLayer(string file, Surface surface)
        {
            using var es = zip.CreateEntry(file, CompressionLevel.NoCompression).Open();
            PngCodec.Write(es, surface);
        }
        foreach (var kv in document.Metadata) dto.Metadata[kv.Key] = kv.Value;
        var docEntry = zip.CreateEntry("document.json", CompressionLevel.Optimal);
        using (var ds = docEntry.Open())
        {
            JsonSerializer.Serialize(ds, dto, JsonOptions);
        }
        using var flat = document.Flatten();
        int scale = Math.Max(1, Math.Max(flat.Width, flat.Height) / 256);
        using var thumb = scale > 1
            ? Resampler.Resample(flat, Math.Max(1, flat.Width / scale), Math.Max(1, flat.Height / scale), ResamplingAlgorithm.AdaptiveBestQuality)
            : flat.Clone();
        var thumbEntry = zip.CreateEntry("thumbnail.png", CompressionLevel.NoCompression);
        using (var thumbStream = thumbEntry.Open())
        {
            PngCodec.Write(thumbStream, thumb);
        }
    }
}
