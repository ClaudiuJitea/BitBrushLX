using BitBrush.Core;
using BitBrush.IO;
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
