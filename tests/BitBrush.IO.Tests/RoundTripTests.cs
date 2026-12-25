using BitBrush.Core;
using Xunit;

namespace BitBrush.IO.Tests;

public sealed class RoundTripTests
{
    private static Document MakeDocument()
    {
        var doc = new Document(8, 6, "Test");
        doc.Layers[0].ReplaceSurface(new Surface(8, 6, new ColorBgra(10, 20, 30, 255)));
        var top = new Layer(8, 6, "Top");
        top.Surface[1, 1] = new ColorBgra(200, 100, 50, 128);
        top.Opacity = 180;
        top.BlendMode = LayerBlendMode.Screen;
        doc.AddLayer(top);
        doc.Dpi = 144;
        doc.Metadata["author"] = "BitBrushLX";
        return doc;
    }

    [Fact]
    public void Bblx_PreservesLayersAndProperties()
    {
        using var doc = MakeDocument();
        using var stream = new MemoryStream();
        new BblxFileType().Write(stream, doc, new SaveOptions());
        stream.Position = 0;
        var loaded = new BblxFileType().Read(stream).Document;
        Assert.Equal(8, loaded.Width);
        Assert.Equal(6, loaded.Height);
        Assert.Equal(144, loaded.Dpi);
        Assert.Equal(2, loaded.LayerCount);
        Assert.Equal("Top", loaded.Layers[1].Name);
        Assert.Equal(180, loaded.Layers[1].Opacity);
        Assert.Equal(LayerBlendMode.Screen, loaded.Layers[1].BlendMode);
        Assert.Equal(new ColorBgra(200, 100, 50, 128), loaded.Layers[1].Surface[1, 1]);
        Assert.Equal("BitBrushLX", loaded.Metadata["author"]);
    }

    [Theory]
    [InlineData("png")]
    [InlineData("bmp")]
    [InlineData("tga")]
    [InlineData("dds")]
    [InlineData("tiff")]
    [InlineData("gif")]
    [InlineData("webp")]
    public void FlatFormats_RoundTripDimensions(string id)
    {
        using var doc = MakeDocument();
        var type = FileTypeRegistry.Find(id)!;
        using var stream = new MemoryStream();
        type.Write(stream, doc, new SaveOptions { BitDepth = SaveBitDepth.ThirtyTwo });
        stream.Position = 0;
        var loaded = type.Read(stream).Document;
        Assert.Equal(doc.Width, loaded.Width);
        Assert.Equal(doc.Height, loaded.Height);
    }

    [Fact]
    public void Png_PreservesOpaquePixels()
    {
        using var doc = new Document(4, 4);
        doc.Layers[0].ReplaceSurface(new Surface(4, 4, new ColorBgra(12, 34, 56, 255)));
        using var stream = new MemoryStream();
        new PngFileType().Write(stream, doc, new SaveOptions());
        stream.Position = 0;
        var loaded = new PngFileType().Read(stream).Document;
        Assert.Equal(new ColorBgra(12, 34, 56, 255), loaded.Layers[0].Surface[2, 2]);
    }

    [Fact]
    public void Png_24BitModeWritesRgb()
    {
        using var doc = new Document(2, 2);
        doc.Layers[0].ReplaceSurface(new Surface(2, 2, new ColorBgra(10, 20, 30, 255)));
        using var stream = new MemoryStream();
        new PngFileType().Write(stream, doc, new SaveOptions { BitDepth = SaveBitDepth.TwentyFour });
        stream.Position = 0;
        var loaded = new PngFileType().Read(stream).Document;
        Assert.Equal(new ColorBgra(10, 20, 30, 255), loaded.Layers[0].Surface[0, 0]);
    }

    [Fact]
    public void Tga_SupportsAlpha()
    {
        using var doc = new Document(2, 2);
        doc.Layers[0].ReplaceSurface(new Surface(2, 2, new ColorBgra(1, 2, 3, 4)));
        using var stream = new MemoryStream();
        new TgaFileType().Write(stream, doc, new SaveOptions { BitDepth = SaveBitDepth.ThirtyTwo });
        stream.Position = 0;
        var loaded = new TgaFileType().Read(stream).Document;
        Assert.Equal(new ColorBgra(1, 2, 3, 4), loaded.Layers[0].Surface[0, 0]);
    }

    [Fact]
    public void Tiff_WriterProducesReadableBaseline()
    {
        using var doc = new Document(3, 2);
        doc.Layers[0].ReplaceSurface(new Surface(3, 2, new ColorBgra(9, 8, 7, 255)));
        using var stream = new MemoryStream();
        new TiffFileType().Write(stream, doc, new SaveOptions { BitDepth = SaveBitDepth.TwentyFour });
        stream.Position = 0;
        var loaded = new TiffFileType().Read(stream).Document;
        Assert.Equal(3, loaded.Width);
        Assert.Equal(new ColorBgra(9, 8, 7, 255), loaded.Layers[0].Surface[1, 1]);
    }

    [Fact]
    public void Registry_ResolvesKnownExtensions()
    {
        Assert.Equal("png", FileTypeRegistry.ForExtension("a.png")!.Id);
        Assert.Equal("bblx", FileTypeRegistry.ForExtension("a.bblx")!.Id);
        Assert.Equal("jpeg", FileTypeRegistry.ForExtension("a.JPG")!.Id);
    }
}

public sealed class IcoTests
{
    [Fact]
    public void Ico_WriteAndReadRoundTrips()
    {
        using var doc = new Document(32, 32);
        doc.Layers[0].ReplaceSurface(new Surface(32, 32, new ColorBgra(3, 4, 5, 255)));
        using var stream = new MemoryStream();
        new IcoFileType().Write(stream, doc, new SaveOptions());
        stream.Position = 0;
        var loaded = new IcoFileType().Read(stream).Document;
        Assert.Equal(32, loaded.Width);
        Assert.Equal(32, loaded.Height);
    }
}

public sealed class IconFileTests
{
    private static List<(int Size, Surface Image)> Read(byte[] icon)
    {
        var images = new List<(int, Surface)>();
        for (int i = 0; i < BitConverter.ToUInt16(icon, 4); i++)
        {
            int entry = 6 + 16 * i, length = BitConverter.ToInt32(icon, entry + 8), offset = BitConverter.ToInt32(icon, entry + 12);
            using var png = new MemoryStream(icon, offset, length);
            images.Add((icon[entry] == 0 ? 256 : icon[entry], new PngFileType().Read(png).Document.Flatten()));
        }
        return images;
    }

    private static byte[] Write(Document document, params int[] sizes)
    {
        using var stream = new MemoryStream();
        new IcoFileType().Write(stream, document, new SaveOptions { IconSizes = sizes });
        return stream.ToArray();
    }

    [Fact]
    public void HoldsThePictureInEverySize()
    {
        using var document = new Document(300, 150);
        document.Layers[0].Surface.Clear(new ColorBgra(10, 20, 200, 255));
        var icon = Write(document, 256, 16, 48);
        var images = Read(icon);
        Assert.Equal(new[] { 16, 48, 256 }, images.Select(i => i.Size));
        foreach (var (size, image) in images)
        {
            Assert.Equal((size, size), (image.Width, image.Height));
            Assert.Equal(0, image[size / 2, 0].A);                                             // centred: empty above
            Assert.Equal(new ColorBgra(10, 20, 200, 255), image[size / 2, size / 2]);
        }
        using var stream = new MemoryStream(icon);
        Assert.Equal(256, new IcoFileType().Read(stream).Document.Width);
    }

    [Fact]
    public void WithoutSizes_KeepsAPictureThatFits_AndShrinksOneThatDoesNot()
    {
        using var small = new Document(20, 10);
        Assert.Equal((20, 10), Read(Write(small)).Select(i => (i.Image.Width, i.Image.Height)).Single());
        using var large = new Document(1000, 500);
        Assert.Equal((256, 128), Read(Write(large)).Select(i => (i.Image.Width, i.Image.Height)).Single());
    }

    [Theory]
    [InlineData(16, 16, new[] { 16 })]
    [InlineData(64, 40, new[] { 16, 32, 48, 64 })]
    [InlineData(1920, 1080, new[] { 16, 32, 48, 256 })]
    [InlineData(10, 4, new[] { 10 })]
    public void SuggestsSizesThePictureIsLargeEnoughFor(int width, int height, int[] expected)
        => Assert.Equal(expected, IcoFileType.SuggestSizes(width, height));
}

public sealed class PaletteFileTests
{
    private static readonly ColorBgra[] Colors = { new(0, 0, 255, 255), new(1, 128, 7, 255), new(255, 255, 255, 255) };

    [Theory]
    [InlineData("a.gpl")]
    [InlineData("a.txt")]
    [InlineData("a.hex")]
    public void SavesAndLoads(string name)
    {
        string folder = Directory.CreateTempSubdirectory("bitbrush-palette-").FullName;
        try
        {
            string path = Path.Combine(folder, name);
            PaletteFile.Save(path, Colors);
            Assert.Equal(Colors, PaletteFile.Load(path));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void ReadsFilesOfOtherPrograms()
    {
        Assert.Equal(new[] { new ColorBgra(3, 2, 1, 255), new ColorBgra(30, 20, 10, 255) },
            PaletteFile.Parse("GIMP Palette\r\nName: Two\r\nColumns: 4\r\n# note\r\n  1   2   3\tUntitled\r\n 10 20 30\r\n"));
        Assert.Equal(new[] { new ColorBgra(0x33, 0x22, 0x11, 0x80), new ColorBgra(0xCC, 0xBB, 0xAA, 255) },
            PaletteFile.Parse("; paint.net Palette File\n80112233\n\n#aabbcc ; light\n"));
        Assert.Throws<FormatException>(() => PaletteFile.Parse("hello\nworld"));
        Assert.Throws<FormatException>(() => PaletteFile.Parse(""));
    }
}
