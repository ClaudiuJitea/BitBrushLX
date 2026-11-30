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
    public const int CurrentVersion = 1;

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
    }

    private sealed class DocumentDto
    {
        public int Version { get; set; } = CurrentVersion;
        public int Width { get; set; }
        public int Height { get; set; }
        public double Dpi { get; set; } = 96;
        public string Unit { get; set; } = "Pixel";
        public string Name { get; set; } = "Untitled";
        public List<LayerDto> Layers { get; set; } = new();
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
        var layers = new List<Layer>();
        foreach (var layerDto in dto.Layers)
        {
            var entry = zip.GetEntry(layerDto.File) ?? throw new InvalidDataException($"Missing layer data: {layerDto.File}");
            using var es = entry.Open();
            using var ms = new MemoryStream();
            es.CopyTo(ms);
            ms.Position = 0;
            Surface surface;
            if (!PngCodec.TryRead(ms, out surface!))
            {
                ms.Position = 0;
                surface = SkiaCodec.ReadSurface(ms);
            }
            if (surface.Width != dto.Width || surface.Height != dto.Height)
            {
                var fixedSurface = new Surface(dto.Width, dto.Height);
                fixedSurface.CopyFrom(surface);
                surface.Dispose();
                surface = fixedSurface;
            }
            var layer = new Layer(surface, layerDto.Name)
            {
                Visible = layerDto.Visible,
                Opacity = (byte)Math.Clamp(layerDto.Opacity, 0, 255),
                BlendMode = Enum.TryParse<LayerBlendMode>(layerDto.BlendMode, out var blend) ? blend : LayerBlendMode.Normal,
                IsBackground = layerDto.IsBackground,
            };
            layers.Add(layer);
        }
        if (layers.Count == 0) throw new InvalidDataException("Document has no layers.");
        doc.ReplaceLayers(layers);
        foreach (var kv in dto.Metadata) doc.Metadata[kv.Key] = kv.Value;
        doc.MarkSaved();
        return new LoadResult { Document = doc, FileTypeName = Name };
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        var dto = new DocumentDto
        {
            Width = document.Width,
            Height = document.Height,
            Dpi = document.Dpi,
            Unit = document.Unit.ToString(),
            Name = document.Name,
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
            });
            var entry = zip.CreateEntry(file, CompressionLevel.NoCompression);
            using var es = entry.Open();
            PngCodec.Write(es, layer.Surface);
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
