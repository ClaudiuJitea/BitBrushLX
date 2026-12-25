using BitBrush.Core;
using SkiaSharp;
using Xunit;

namespace BitBrush.IO.Tests;

public sealed class TransparencyAndOrientationTests
{
    private static readonly ColorBgra Red = ColorBgra.FromArgb(255, 220, 20, 20);

    private static Document RoundTrip(IFileType type, SaveOptions options)
    {
        using var source = new Document(4, 4, "t");
        source.Layers[0].Surface.Fill(source.Layers[0].Surface.Bounds, ColorBgra.Transparent);
        source.Layers[0].Surface[0, 0] = Red;
        using var ms = new MemoryStream();
        type.Write(ms, source, options);
        ms.Position = 0;
        return type.Read(ms).Document;
    }

    [Fact]
    public void Bmp_32Bit_KeepsTransparency()
    {
        using var doc = RoundTrip(new BmpFileType(), new SaveOptions { BitDepth = SaveBitDepth.ThirtyTwo });
        Assert.Equal(Red, doc.Layers[0].Surface[0, 0]);
        Assert.Equal(0, doc.Layers[0].Surface[2, 2].A);
    }

    [Fact]
    public void Bmp_24Bit_PutsTransparentAreasOnWhite()
    {
        using var doc = RoundTrip(new BmpFileType(), new SaveOptions { BitDepth = SaveBitDepth.TwentyFour });
        Assert.Equal(Red, doc.Layers[0].Surface[0, 0]);
        Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[2, 2]);
    }

    [Fact]
    public void Png_24Bit_PutsTransparentAreasOnWhite()
    {
        using var doc = RoundTrip(new PngFileType(), new SaveOptions { BitDepth = SaveBitDepth.TwentyFour });
        Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[2, 2]);
    }

    /// <summary>A 32×16 JPEG with a red top-left quarter, stored with each EXIF orientation: where must the red end up?</summary>
    [Theory]
    [InlineData(1, 32, 16, 4, 4)]
    [InlineData(2, 32, 16, 28, 4)]
    [InlineData(3, 32, 16, 28, 12)]
    [InlineData(4, 32, 16, 4, 12)]
    [InlineData(5, 16, 32, 4, 4)]
    [InlineData(6, 16, 32, 12, 4)]
    [InlineData(7, 16, 32, 12, 28)]
    [InlineData(8, 16, 32, 4, 28)]
    public void Jpeg_OpensUpright(int orientation, int width, int height, int redX, int redY)
    {
        using var ms = new MemoryStream(JpegWithOrientation((byte)orientation));
        using var doc = new JpegFileType().Read(ms).Document;
        Assert.Equal((width, height), (doc.Width, doc.Height));
        var red = doc.Layers[0].Surface[redX, redY];
        Assert.True(red.R > 180 && red.G < 90, $"expected red at {redX},{redY}, found {red}");
        var opposite = doc.Layers[0].Surface[width - 1 - redX, height - 1 - redY];
        Assert.True(opposite.G > 180, $"expected white opposite, found {opposite}");
    }

    private static byte[] JpegWithOrientation(byte orientation)
    {
        using var bitmap = new SKBitmap(32, 16);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = new SKColor(220, 20, 20) };
            canvas.DrawRect(0, 0, 16, 8, paint);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 100);
        var jpeg = data.ToArray();
        // APP1 with a big-endian TIFF header and one entry: tag 0x0112 (orientation), SHORT, count 1.
        byte[] tiff = { (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0 };
        byte[] exif = "Exif\0\0"u8.ToArray();
        int length = 2 + exif.Length + tiff.Length;
        byte[] marker = { 0xFF, 0xE1, (byte)(length >> 8), (byte)length };
        return jpeg[..2].Concat(marker).Concat(exif).Concat(tiff).Concat(jpeg[2..]).ToArray();
    }
}
