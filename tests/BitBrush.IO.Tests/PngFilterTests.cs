using System.IO.Compression;
using System.Text;
using BitBrush.Core;
using BitBrush.IO;
using Xunit;

namespace BitBrush.IO.Tests;

/// <summary>
/// Pins the PNG encoder's per-row filtering. The encoder picks a filter per scanline, so the important
/// properties are (a) every pixel survives a round trip through our own decoder, not just through Skia,
/// (b) the filter bytes written really are filter bytes, and (c) the result is smaller than the
/// unfiltered stream it used to write.
/// </summary>
public sealed class PngFilterTests
{
    /// <summary>Smooth in both directions, so Sub, Up and Paeth all have something to work with.</summary>
    private static Surface MakeStructured(int w = 32, int h = 24)
    {
        var surface = new Surface(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                surface[x, y] = new ColorBgra((byte)(x * 7), (byte)(y * 9), (byte)((x * 3 + y * 5) % 256), (byte)(255 - x));
        return surface;
    }

    private static Surface MakeFlat(int w = 16, int h = 12) => new Surface(w, h, new ColorBgra(40, 90, 160, 255));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Write_ThenTryRead_RoundTripsEveryPixel(bool alpha)
    {
        var original = MakeStructured();

        using var stream = new MemoryStream();
        PngCodec.Write(stream, original, alpha);
        stream.Position = 0;

        Assert.True(PngCodec.TryRead(stream, out var decoded));
        Assert.Equal(original.Width, decoded.Width);
        Assert.Equal(original.Height, decoded.Height);
        for (int y = 0; y < original.Height; y++)
        {
            for (int x = 0; x < original.Width; x++)
            {
                var want = original[x, y];
                var got = decoded[x, y];
                Assert.Equal(want.R, got.R);
                Assert.Equal(want.G, got.G);
                Assert.Equal(want.B, got.B);
                Assert.Equal(alpha ? want.A : (byte)255, got.A);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Write_ThenTryRead_RoundTripsAFlatImage(bool alpha)
    {
        var original = MakeFlat();

        using var stream = new MemoryStream();
        PngCodec.Write(stream, original, alpha);
        stream.Position = 0;

        Assert.True(PngCodec.TryRead(stream, out var decoded));
        for (int y = 0; y < original.Height; y++)
        {
            for (int x = 0; x < original.Width; x++)
            {
                var want = original[x, y];
                var got = decoded[x, y];
                Assert.Equal(want.R, got.R);
                Assert.Equal(want.G, got.G);
                Assert.Equal(want.B, got.B);
                Assert.Equal(alpha ? want.A : (byte)255, got.A);
            }
        }
    }

    [Fact]
    public void Write_PutsAFilterTypeByteOnEveryRow()
    {
        var source = MakeStructured();
        int stride = source.Width * 4;
        var rows = InflateIdat(WriteToArray(source, alpha: true));

        Assert.Equal((stride + 1) * source.Height, rows.Length);
        bool sawNonZero = false;
        for (int y = 0; y < source.Height; y++)
        {
            byte filter = rows[y * (stride + 1)];
            Assert.InRange(filter, (byte)0, (byte)4);
            if (filter != 0) sawNonZero = true;
        }
        // A smooth gradient must not fall back to "none" everywhere; that is the whole point of the change.
        Assert.True(sawNonZero, "every row was written with filter 0");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Write_CompressesBetterThanTheUnfilteredStream(bool alpha)
    {
        var source = MakeStructured();

        int filteredBytes = IdatBytes(WriteToArray(source, alpha)).Length;
        int unfilteredBytes = UnfilteredIdat(source, alpha).Length;

        Assert.True(
            filteredBytes < unfilteredBytes,
            $"filtered IDAT was {filteredBytes} bytes, unfiltered was {unfilteredBytes}");
    }

    [Fact]
    public void Write_IsDeterministic()
    {
        var source = MakeStructured();
        Assert.Equal(WriteToArray(source, alpha: true), WriteToArray(source, alpha: true));
    }

    private static byte[] WriteToArray(Surface surface, bool alpha)
    {
        using var stream = new MemoryStream();
        PngCodec.Write(stream, surface, alpha);
        return stream.ToArray();
    }

    /// <summary>The compressed bytes of the PNG's IDAT chunk(s), in file order.</summary>
    private static byte[] IdatBytes(byte[] png)
    {
        using var idat = new MemoryStream();
        int offset = 8;
        while (offset + 8 <= png.Length)
        {
            int length = (png[offset] << 24) | (png[offset + 1] << 16) | (png[offset + 2] << 8) | png[offset + 3];
            string type = Encoding.ASCII.GetString(png, offset + 4, 4);
            int dataStart = offset + 8;
            if (type == "IDAT") idat.Write(png, dataStart, length);
            else if (type == "IEND") break;
            offset = dataStart + length + 4;
        }
        return idat.ToArray();
    }

    /// <summary>The IDAT chunk decompressed: one filter-type byte plus one scanline per row.</summary>
    private static byte[] InflateIdat(byte[] png)
    {
        using var compressed = new MemoryStream(IdatBytes(png));
        using var inflate = new ZLibStream(compressed, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        return raw.ToArray();
    }

    /// <summary>
    /// The unfiltered stream the encoder used to write: every row prefixed with filter type 0, then the
    /// same zlib settings. This is the baseline the filtered output has to beat.
    /// </summary>
    private static byte[] UnfilteredIdat(Surface surface, bool alpha)
    {
        int channels = alpha ? 4 : 3;
        int stride = surface.Width * channels;
        using var raw = new MemoryStream();
        var row = new byte[stride];
        for (int y = 0; y < surface.Height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < surface.Width; x++)
            {
                var c = surface[x, y];
                row[x * channels] = c.R;
                row[x * channels + 1] = c.G;
                row[x * channels + 2] = c.B;
                if (alpha) row[x * channels + 3] = c.A;
            }
            raw.Write(row, 0, stride);
        }
        raw.Position = 0;
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) raw.CopyTo(z);
        return compressed.ToArray();
    }
}
