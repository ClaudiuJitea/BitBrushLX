using System.Buffers.Binary;
using System.Text;
using BitBrush.Core;
using SkiaSharp;
using Xunit;

namespace BitBrush.IO.Tests;

public sealed class PhotoInfoTests
{
    /// <summary>What a camera writes: a sideways photo, its date, a place, 72 DPI and a small preview at the end.</summary>
    private static byte[] CameraExif(bool little = true)
    {
        var b = new byte[400];
        int end = 200;
        void P16(int at, int v) { if (little) BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), (ushort)v); else BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(at), (ushort)v); }
        void P32(int at, int v) { if (little) BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at), v); else BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(at), v); }
        void Entry(int list, int i, int tag, int type, int count, int value)
        {
            int e = list + 2 + i * 12;
            P16(e, tag); P16(e + 2, type); P32(e + 4, count);
            if (type == 3) P16(e + 8, value); else P32(e + 8, value);
        }
        Encoding.ASCII.GetBytes(little ? "II" : "MM").CopyTo(b, 0);
        P16(2, 42);
        P32(4, 8);
        P16(8, 5);
        Entry(8, 0, 0x0112, 3, 1, 6);          // turned
        Entry(8, 1, 0x011A, 5, 1, end);        // resolution
        Entry(8, 2, 0x0132, 2, 20, end + 8);   // date
        Entry(8, 3, 0x8769, 4, 1, 80);         // more photo entries
        Entry(8, 4, 0x8825, 4, 1, 110);        // place
        P32(8 + 2 + 5 * 12, 150);              // the preview's list
        P16(80, 2);
        Entry(80, 0, 0xA002, 3, 1, 4000);
        Entry(80, 1, 0xA003, 3, 1, 3000);
        P16(110, 1);
        Entry(110, 0, 2, 5, 3, end + 30);
        P16(150, 2);
        Entry(150, 0, 0x0201, 4, 1, 300);
        Entry(150, 1, 0x0202, 4, 1, 100);
        P32(end, 72); P32(end + 4, 1);
        Encoding.ASCII.GetBytes("2026:12:24 18:30:00").CopyTo(b, end + 8);
        for (int i = 0; i < 24; i++) b[end + 30 + i] = 0x5A;
        for (int i = 300; i < 400; i++) b[i] = 0xEE;
        return b;
    }

    private static Document Photo(bool little = true)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(32, 16, SKColorType.Bgra8888, SKAlphaType.Opaque));
        bitmap.Erase(new SKColor(200, 80, 60));
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Jpeg, 95);
        using var ms = new MemoryStream(PhotoInfo.IntoJpeg(data.ToArray(), 1, CameraExif(little)));
        return new JpegFileType().Read(ms).Document;
    }

    private static (byte[] File, Document Again) Save(Document document, IFileType type, PhotoInfoMode mode)
    {
        using var ms = new MemoryStream();
        type.Write(ms, document, new SaveOptions { PhotoInfo = mode });
        var file = ms.ToArray();
        return (file, type.Read(new MemoryStream(file)).Document);
    }

    private static bool Holds(byte[] file, string text) => file.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;
    private static bool Holds(byte[] file, byte value, int run) => file.AsSpan().IndexOf(Enumerable.Repeat(value, run).ToArray()) >= 0;

    public static TheoryData<string, bool> Formats()
    {
        var data = new TheoryData<string, bool>();
        foreach (string id in new[] { "jpeg", "png", "webp" })
            foreach (bool little in new[] { true, false }) data.Add(id, little);
        return data;
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Saving_KeepsTheDate_ButNotTheOldTurnSizeOrPreview(string id, bool little)
    {
        using var photo = Photo(little);
        Assert.Equal((16, 32), (photo.Width, photo.Height)); // opened upright
        Assert.True(PhotoInfo.Has(photo) && PhotoInfo.HasLocation(photo));
        photo.Dpi = 300;
        var (file, again) = Save(photo, FileTypeRegistry.Find(id)!, PhotoInfoMode.Keep);
        Assert.True(Holds(file, "2026:12:24 18:30:00"));
        Assert.True(Holds(file, 0x5A, 24), "the place");
        Assert.False(Holds(file, 0xEE, 40), "the preview of the unedited photo");
        Assert.Equal((16, 32), (again.Width, again.Height)); // and not turned a second time
        Assert.Equal(300, again.Dpi);
        Assert.InRange(again.Layers[0].Surface[8, 8].R, 190, 210);
        var block = ExifBlock.TryOpen(Convert.FromBase64String(again.Metadata["Exif"]))!;
        Assert.Equal(300, block.Dpi());
        again.Dispose();
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Saving_CanLeaveOutThePlace_OrEverything(string id, bool little)
    {
        using var photo = Photo(little);
        var type = FileTypeRegistry.Find(id)!;
        var (file, again) = Save(photo, type, PhotoInfoMode.KeepWithoutLocation);
        Assert.True(Holds(file, "2026:12:24 18:30:00"));
        Assert.False(Holds(file, 0x5A, 4));
        Assert.True(PhotoInfo.Has(again));
        Assert.False(PhotoInfo.HasLocation(again));
        Assert.Equal((16, 32), (again.Width, again.Height));
        (file, again) = Save(photo, type, PhotoInfoMode.Remove);
        Assert.False(Holds(file, "2026:12:24"));
        Assert.False(PhotoInfo.Has(again));
    }

    [Fact]
    public void PhotoInformation_SurvivesInTheNativeFormat()
    {
        using var photo = Photo();
        var (_, again) = Save(photo, new BblxFileType(), PhotoInfoMode.Keep);
        Assert.Equal(photo.Metadata["Exif"], again.Metadata["Exif"]);
    }

    [Fact]
    public void DamagedPhotoInformation_DoesNotStopThePhotoFromOpening()
    {
        var random = new Random(5);
        using var bitmap = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Jpeg, 90);
        for (int round = 0; round < 400; round++)
        {
            var exif = CameraExif(round % 2 == 0);
            for (int i = 0; i < 6; i++) exif[random.Next(round < 200 ? 4 : 8, 230)] = (byte)random.Next(256);
            // Damage must neither stop the photo from opening nor from being saved again.
            using var ms = new MemoryStream(PhotoInfo.IntoJpeg(data.ToArray(), 96, exif));
            using var document = new JpegFileType().Read(ms).Document;
            document.Metadata["Exif"] = Convert.ToBase64String(exif);
            Save(document, new PngFileType(), PhotoInfoMode.KeepWithoutLocation);
        }
    }

    [Theory]
    [InlineData("png", 300)]
    [InlineData("png", 96)]
    [InlineData("png", 72)]
    [InlineData("jpeg", 300)]
    [InlineData("tiff", 254.5)]
    [InlineData("bmp", 150)]
    [InlineData("bblx", 123.4)]
    public void Resolution_IsKept(string id, double dpi)
    {
        using var document = new Document(8, 8) { Dpi = dpi };
        Assert.Equal(dpi, Save(document, FileTypeRegistry.Find(id)!, PhotoInfoMode.Keep).Again.Dpi);
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png, 1)]
    [InlineData(SKEncodedImageFormat.Jpeg, 4)]
    public void ColorProfiles_AreConvertedOnOpening(SKEncodedImageFormat format, int tolerance)
    {
        // The same red as phones store it: smaller numbers in a wider range of colors.
        using var wide = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Srgb, SKColorSpaceXyz.DisplayP3);
        using var source = new SKBitmap(new SKImageInfo(16, 16, SKColorType.Bgra8888, SKAlphaType.Opaque, SKColorSpace.CreateSrgb()));
        source.Erase(new SKColor(200, 80, 60));
        using var stored = new SKBitmap(new SKImageInfo(16, 16, SKColorType.Bgra8888, SKAlphaType.Opaque, wide));
        using (var canvas = new SKCanvas(stored)) canvas.DrawBitmap(source, 0, 0);
        using var data = SKImage.FromBitmap(stored).Encode(format, 100);
        using var ms = new MemoryStream(data.ToArray());
        using var document = FileTypeRegistry.Find(format == SKEncodedImageFormat.Png ? "png" : "jpeg")!.Read(ms).Document;
        var c = document.Layers[0].Surface[8, 8];
        Assert.InRange(c.R, 200 - tolerance, 200 + tolerance);
        Assert.InRange(c.G, 80 - tolerance, 80 + tolerance);
        Assert.InRange(c.B, 60 - tolerance, 60 + tolerance);
    }

    [Fact]
    public void WebP_Lossless_KeepsEveryPixel()
    {
        using var document = new Document(64, 64);
        var random = new Random(3);
        for (int i = 0; i < 64 * 64; i++) document.Layers[0].Surface.Pixels[i] = new ColorBgra((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)(i % 3 == 0 ? 90 : 255));
        using var ms = new MemoryStream();
        new WebPFileType().Write(ms, document, new SaveOptions { Lossless = true });
        ms.Position = 0;
        using var again = new WebPFileType().Read(ms).Document;
        Assert.Equal(document.Layers[0].Surface.Pixels, again.Layers[0].Surface.Pixels);
    }
}

public sealed class LargePngTests
{
    [Theory]
    [InlineData(1500, 1100, true)]
    [InlineData(1500, 1100, false)]
    [InlineData(1, 3000, true)]
    [InlineData(300000, 3, true)]
    public void PicturesWrittenInSeveralBlocks_ReadBackExactly(int width, int height, bool alpha)
    {
        using var surface = new Surface(width, height);
        var random = new Random(1);
        for (int y = 0, i = 0; y < height; y++)
            for (int x = 0; x < width; x++, i++)
                surface.Pixels[i] = new ColorBgra((byte)(x / 7), (byte)(y / 5 + random.Next(4)), (byte)((x + y) / 9), alpha ? (byte)(200 + random.Next(56)) : (byte)255);
        using var ms = new MemoryStream();
        PngCodec.Write(ms, surface, alpha, 300);
        ms.Position = 0;
        Assert.True(PngCodec.TryRead(ms, out var own));
        Assert.Equal(surface.Pixels, own.Pixels);
        // Another decoder also checks the checksums.
        ms.Position = 0;
        using var codec = SKCodec.Create(ms);
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        Assert.Equal(SKCodecResult.Success, codec.GetPixels(bitmap.Info, bitmap.GetPixels()));
        Assert.True(bitmap.GetPixelSpan().SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(surface.Pixels.AsSpan())));
    }
}

public sealed class AnimationTests
{
    [Fact]
    public void AFolder_IsOneFrame()
    {
        var (red, blue) = (ColorBgra.FromArgb(255, 250, 0, 0), ColorBgra.FromArgb(255, 0, 0, 250));
        using var doc = new Document(12, 6);
        doc.AddLayer(new Layer(12, 6, "red", red));
        doc.AddLayer(new Layer(12, 6, "blue"));
        doc.Layers[2].Surface.Fill(new RectI(0, 0, 6, 6), blue);
        doc.Layers[2].FrameDelay = 300;
        doc.AddLayer(new Layer(12, 6, "hidden", blue) { Visible = false });
        doc.Group(new ILayerItem[] { doc.Layers[1], doc.Layers[2] }, "F");
        using var stream = new MemoryStream();
        new GifFileType().Write(stream, doc, new SaveOptions { Animate = true, FrameDelay = 100 });
        stream.Position = 0;
        using var back = new GifFileType().Read(stream).Document;
        Assert.Equal(new[] { 100, 300 }, back.Layers.Select(l => l.FrameDelay));
        Assert.True(back.Layers[1].Surface[2, 2].B > 240 && back.Layers[1].Surface[8, 2].R > 240);
    }

    [Fact]
    public void LoadPicture_TakesTheFirstFrameOfAnAnimation_ButMergesLayers()
    {
        var (red, half) = (ColorBgra.FromArgb(255, 250, 0, 0), new ColorBgra(0, 0, 0, 0));
        using var doc = new Document(8, 6);
        doc.Layers[0].ReplaceSurface(new Surface(8, 6, red));
        doc.AddLayer(new Layer(8, 6, "two", half), 1);
        doc.ActiveLayer.Surface.Fill(new RectI(0, 0, 4, 6), ColorBgra.FromArgb(255, 0, 0, 250));
        string folder = Directory.CreateTempSubdirectory("bitbrush-test").FullName;
        try
        {
            string gif = Path.Combine(folder, "a.gif"), native = Path.Combine(folder, "a.bblx");
            ImageIO.Save(doc, gif, new SaveOptions { Animate = true });
            ImageIO.Save(doc, native);
            using var frame = ImageIO.LoadPicture(gif);
            Assert.All(frame.Pixels, c => Assert.True(c.R > 240 && c.B < 10));
            using var merged = ImageIO.LoadPicture(native);
            Assert.Equal(250, merged[1, 1].B);
            Assert.Equal(red, merged[6, 1]);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static readonly ColorBgra[] Colors = { new(0, 0, 255, 255), new(0, 255, 0, 255), new(255, 0, 0, 255) };

    private static Document Film(bool transparent)
    {
        var document = new Document(40, 30);
        for (int i = 0; i < 3; i++)
        {
            var layer = new Layer(40, 30, $"f{i}", transparent ? ColorBgra.Transparent : ColorBgra.White) { FrameDelay = i == 1 ? 250 : 0 };
            layer.Surface.Fill(new RectI(5 + i * 8, 10, 6, 6), Colors[i]);
            if (i == 0) document.ReplaceLayers(new[] { layer }); else document.AddLayer(layer);
        }
        return document;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Gif_LayersBecomeFrames_AndFramesBecomeLayers(bool transparent)
    {
        using var film = Film(transparent);
        film.AddLayer(new Layer(40, 30, "hidden") { Visible = false });
        using var ms = new MemoryStream();
        new GifFileType().Write(ms, film, new SaveOptions { Animate = true, FrameDelay = 80 });
        ms.Position = 0;
        using var again = new GifFileType().Read(ms).Document;
        Assert.Equal(3, again.LayerCount);
        Assert.Equal(new[] { 80, 250, 80 }, again.Layers.Select(l => l.FrameDelay));
        for (int i = 0; i < 3; i++)
            for (int y = 0; y < 30; y++)
                for (int x = 0; x < 40; x++)
                {
                    var (expected, actual) = (film.Layers[i].Surface[x, y], again.Layers[i].Surface[x, y]);
                    Assert.True(expected.A == 0 ? actual.A == 0 : expected == actual, $"frame {i} at {x},{y}: {actual.ToHex()} instead of {expected.ToHex()}");
                }
    }

    [Fact]
    public void Gif_OneDelayForAllFrames_AndASinglePicture()
    {
        using var film = Film(false);
        using var ms = new MemoryStream();
        new GifFileType().Write(ms, film, new SaveOptions { Animate = true, SameDelay = true, FrameDelay = 40, Loop = false });
        ms.Position = 0;
        using (var again = new GifFileType().Read(ms).Document) Assert.All(again.Layers, l => Assert.Equal(40, l.FrameDelay));
        using var single = new MemoryStream();
        new GifFileType().Write(single, film, new SaveOptions());
        single.Position = 0;
        using var picture = new GifFileType().Read(single).Document;
        Assert.Equal(1, picture.LayerCount);
        Assert.Equal(0, picture.Layers[0].FrameDelay);
        Assert.Equal(Colors[2], picture.Layers[0].Surface[23, 12]);
    }

    [Fact]
    public void Gif_AFrameThatChangesNothing_IsStillAFrame()
    {
        using var film = Film(false);
        film.AddLayer(film.Layers[2].Clone());
        using var ms = new MemoryStream();
        new GifFileType().Write(ms, film, new SaveOptions { Animate = true });
        ms.Position = 0;
        using var again = new GifFileType().Read(ms).Document;
        Assert.Equal(4, again.LayerCount);
        Assert.Equal(again.Layers[2].Surface.Pixels, again.Layers[3].Surface.Pixels);
    }
}

public sealed class NativeFormatTests
{
    private static (Document Again, string Json) RoundTrip(Document document)
    {
        var ms = new MemoryStream();
        new BblxFileType().Write(ms, document, new SaveOptions());
        ms.Position = 0;
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true))
        using (var reader = new StreamReader(zip.GetEntry("document.json")!.Open()))
        {
            string json = reader.ReadToEnd();
            ms.Position = 0;
            return (new BblxFileType().Read(ms).Document, json);
        }
    }

    [Fact]
    public void KeepsMasksTextGuidesAndLocks()
    {
        using var document = new Document(20, 10);
        var text = new LayerText("Hi\nyou", "Serif", 21.5, true, false, true, "Center", TextRenderingMode.Sharp, new ColorBgra(1, 2, 3, 200), 4.5, -2, 30);
        var layer = new Layer(20, 10, "t") { Text = text, LockTransparency = true, FrameDelay = 70, Mask = new Layer(20, 10, "Mask", ColorBgra.White) };
        layer.Surface.Clear(new ColorBgra(9, 8, 7, 255));
        layer.Mask.Surface[3, 3] = ColorBgra.Black;
        document.AddLayer(layer);
        document.ActiveLayerIndex = 1;
        document.Guides = new Guide[] { new(true, 5), new(false, 2.5) };
        var (again, json) = RoundTrip(document);
        var l = again.Layers[1];
        Assert.Equal((text, true, 70), (l.Text, l.LockTransparency, l.FrameDelay));
        Assert.Equal(layer.Mask.Surface.Pixels, l.Mask!.Surface.Pixels);
        Assert.Equal(document.Guides, again.Guides);
        Assert.Equal(1, again.ActiveLayerIndex);
        Assert.Contains("\"Version\": 2", json);
        using var flat = again.Flatten();
        Assert.Equal(ColorBgra.White, flat[3, 3]); // masked away: the background shows
    }

    [Fact]
    public void WithoutMasks_OlderVersionsCanStillOpenIt()
        => Assert.Contains("\"Version\": 1", RoundTrip(new Document(4, 4) { Guides = new Guide[] { new(true, 1) } }).Json);
}
