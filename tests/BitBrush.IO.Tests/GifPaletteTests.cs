using BitBrush.Core;
using BitBrush.IO;
using Xunit;

namespace BitBrush.IO.Tests;

/// <summary>
/// Pins the GIF encoder's colour table. The writer used to ship a fixed 216-entry 6x6x6 cube plus
/// black for every image ever saved; it now computes the table from the picture's own pixels. The
/// properties that matter are (a) flat colours the old cube could never express survive a round
/// trip through a second, independent decoder (Skia), (b) the stream keeps its documented framing
/// bytes, (c) a pixel below the alpha threshold still decodes as black, exactly as it did before,
/// and (d) the encoder is deterministic, which the repository-wide Deterministic build setting
/// assumes.
/// </summary>
public sealed class GifPaletteTests
{
    private static ColorBgra Rgb(byte r, byte g, byte b) => ColorBgra.FromArgb(255, r, g, b);

    /// <summary>
    /// Encodes a surface with our writer, then decodes it back through Skia. The caller disposes the
    /// returned document, which also disposes the decoded surface inside it.
    /// </summary>
    private static Document RoundTrip(Surface source)
    {
        using var ms = new MemoryStream();
        GifCodec.Write(ms, source);
        ms.Position = 0;
        return new GifFileType().Read(ms).Document;
    }

    [Fact]
    public void Gif_AdaptivePalette_ReproducesFlatColoursTheCubeCouldNotExpress()
    {
        // No channel value here sits near a multiple of 51, so the old 6x6x6 cube had to snap each
        // patch by up to 25 levels. An adaptive table gives each flat patch its own box, whose mean
        // colour is the patch colour itself, so the round trip should be all but exact.
        var topLeft = Rgb(120, 121, 122);
        var topRight = Rgb(30, 200, 90);
        var bottomLeft = Rgb(200, 60, 220);
        var bottomRight = Rgb(7, 140, 240);

        using var source = new Surface(32, 32);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                source[x, y] = x < 16
                    ? (y < 16 ? topLeft : bottomLeft)
                    : (y < 16 ? topRight : bottomRight);
            }
        }

        using var doc = RoundTrip(source);
        var back = doc.Layers[0].Surface;

        Assert.Equal(32, back.Width);
        Assert.Equal(32, back.Height);

        // Sampled well inside each quadrant, clear of the error diffused across patch borders.
        AssertPatch(back, 8, 8, topLeft);
        AssertPatch(back, 22, 8, topRight);
        AssertPatch(back, 8, 22, bottomLeft);
        AssertPatch(back, 22, 22, bottomRight);
    }

    [Fact]
    public void Gif_StreamKeepsItsHeaderAndTrailer()
    {
        using var source = new Surface(8, 8, Rgb(10, 20, 30));
        using var ms = new MemoryStream();
        GifCodec.Write(ms, source);
        var bytes = ms.ToArray();

        Assert.Equal("GIF89a", System.Text.Encoding.ASCII.GetString(bytes, 0, 6));
        Assert.Equal((byte)0x3B, bytes[^1]);

        // 13 header bytes, a 256-entry table of 3 bytes each, then the image data behind them.
        Assert.True(bytes.Length > 13 + 768, $"stream is only {bytes.Length} bytes");
    }

    [Fact]
    public void Gif_PixelBelowAlphaThreshold_DecodesAsBlack()
    {
        using var source = new Surface(4, 4, Rgb(0, 255, 0));
        source[1, 1] = ColorBgra.FromArgb(100, 255, 0, 0);

        using var doc = RoundTrip(source);
        var pixel = doc.Layers[0].Surface[1, 1];

        // No Graphic Control Extension is written, so the pixel is not stored as transparent: the
        // encoder writes palette index 0, which it reserves for black. Only RGB is pinned here:
        // the alpha Skia reports for a GIF with no transparency is not something we set.
        Assert.Equal(0, pixel.R);
        Assert.Equal(0, pixel.G);
        Assert.Equal(0, pixel.B);
    }

    [Fact]
    public void Gif_WriteIsDeterministic()
    {
        using var source = new Surface(32, 32);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                source[x, y] = Rgb((byte)(x * 8), (byte)(y * 8), (byte)((x + y) * 4));
            }
        }

        byte[] first;
        byte[] second;
        using (var ms = new MemoryStream())
        {
            GifCodec.Write(ms, source);
            first = ms.ToArray();
        }

        using (var ms = new MemoryStream())
        {
            GifCodec.Write(ms, source);
            second = ms.ToArray();
        }

        Assert.Equal(first, second);
    }

    private static void AssertPatch(Surface decoded, int x, int y, ColorBgra expected)
    {
        var pixel = decoded[x, y];
        Assert.True(
            System.Math.Abs(pixel.R - expected.R) <= 2 &&
            System.Math.Abs(pixel.G - expected.G) <= 2 &&
            System.Math.Abs(pixel.B - expected.B) <= 2,
            $"at ({x},{y}) expected {expected.R},{expected.G},{expected.B} but decoded {pixel.R},{pixel.G},{pixel.B}");
    }
}
