using System.IO.Compression;
using BitBrush.Core;
using SkiaSharp;

namespace BitBrush.IO;

/// <summary>
/// Exact 8-bit PNG encoder/decoder (RGBA colour type 6, filter 0-4). Used for .bblx layer storage where
/// byte-exact round-tripping matters; the general PNG file type uses Skia for broad format coverage.
/// </summary>
public static class PngCodec
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in type) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    public static void Write(Stream stream, Surface surface, bool alpha = true)
    {
        using var raw = new MemoryStream();
        int channels = alpha ? 4 : 3;
        int stride = surface.Width * channels;
        var row = new byte[stride];
        var prior = new byte[stride];      // the previous row, unfiltered; zeroed for the first row
        var filtered = new byte[stride];
        var best = new byte[stride];
        for (int y = 0; y < surface.Height; y++)
        {
            for (int x = 0; x < surface.Width; x++)
            {
                var c = surface[x, y];
                row[x * channels] = c.R;
                row[x * channels + 1] = c.G;
                row[x * channels + 2] = c.B;
                if (alpha) row[x * channels + 3] = c.A;
            }
            // Try each of the five PNG row filters and keep the one whose output has the smallest
            // sum of absolute values (the standard heuristic: small residuals compress better).
            byte bestFilter = 0;
            int bestScore = int.MaxValue;
            for (byte f = 0; f <= 4; f++)
            {
                Filter(f, row, prior, filtered, channels);
                int score = 0;
                foreach (byte v in filtered) score += v < 128 ? v : 256 - v;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestFilter = f;
                    Buffer.BlockCopy(filtered, 0, best, 0, stride);
                }
            }
            raw.WriteByte(bestFilter);
            raw.Write(best, 0, stride);
            // After the swap `prior` is this row, unfiltered, which is what the next row filters against.
            (prior, row) = (row, prior);
        }
        raw.Position = 0;
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) raw.CopyTo(z);
        var idat = compressed.ToArray();

        stream.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        Span<byte> ihdr = stackalloc byte[13];
        WriteBE(ihdr, 0, (uint)surface.Width);
        WriteBE(ihdr, 4, (uint)surface.Height);
        ihdr[8] = 8; ihdr[9] = (byte)(alpha ? 6 : 2); ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
        WriteChunk(stream, "IHDR", ihdr);
        WriteChunk(stream, "IDAT", idat);
        WriteChunk(stream, "IEND", ReadOnlySpan<byte>.Empty);
    }

    /// <summary>
    /// Writes one PNG row filter (0 none, 1 sub, 2 up, 3 average, 4 paeth) into <paramref name="dest"/>:
    /// the exact inverse of the reconstruction in <see cref="TryRead"/>.
    /// </summary>
    private static void Filter(byte type, ReadOnlySpan<byte> row, ReadOnlySpan<byte> prior, Span<byte> dest, int channels)
    {
        for (int i = 0; i < row.Length; i++)
        {
            int left = i >= channels ? row[i - channels] : 0;
            int up = prior[i];
            int upLeft = i >= channels ? prior[i - channels] : 0;
            int v = row[i];
            dest[i] = type switch
            {
                1 => (byte)(v - left),
                2 => (byte)(v - up),
                3 => (byte)(v - (left + up) / 2),
                4 => (byte)(v - Paeth(left, up, upLeft)),
                _ => (byte)v,
            };
        }
    }

    private static void WriteBE(Span<byte> target, int offset, uint value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }

    private static void WriteChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        WriteBE(len, 0, (uint)data.Length);
        stream.Write(len);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        Span<byte> crc = stackalloc byte[4];
        WriteBE(crc, 0, Crc(typeBytes, data));
        stream.Write(crc);
    }

    public static bool TryRead(Stream stream, out Surface surface)
    {
        surface = null!;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var bytes = ms.ToArray();
        if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50) return false;
        int offset = 8;
        int width = 0, height = 0, bitDepth = 0, colorType = 0;
        using var idat = new MemoryStream();
        while (offset + 8 <= bytes.Length)
        {
            int length = (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
            string type = System.Text.Encoding.ASCII.GetString(bytes, offset + 4, 4);
            int dataStart = offset + 8;
            if (type == "IHDR" && length >= 13)
            {
                width = (bytes[dataStart] << 24) | (bytes[dataStart + 1] << 16) | (bytes[dataStart + 2] << 8) | bytes[dataStart + 3];
                height = (bytes[dataStart + 4] << 24) | (bytes[dataStart + 5] << 16) | (bytes[dataStart + 6] << 8) | bytes[dataStart + 7];
                bitDepth = bytes[dataStart + 8];
                colorType = bytes[dataStart + 9];
            }
            else if (type == "IDAT")
            {
                idat.Write(bytes, dataStart, length);
            }
            else if (type == "IEND") break;
            offset = dataStart + length + 4;
        }
        if (width <= 0 || height <= 0 || bitDepth != 8 || colorType is not (0 or 2 or 6)) return false;
        int channels = colorType switch { 0 => 1, 2 => 3, _ => 4 };
        int stride = width * channels;
        idat.Position = 0;
        using var inflate = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        var data = raw.ToArray();
        if (data.Length < (stride + 1) * height) return false;
        var previous = new byte[stride];
        var current = new byte[stride];
        surface = new Surface(width, height);
        for (int y = 0; y < height; y++)
        {
            int filter = data[y * (stride + 1)];
            Array.Copy(data, y * (stride + 1) + 1, current, 0, stride);
            for (int i = 0; i < stride; i++)
            {
                int a = i >= channels ? current[i - channels] : 0;
                int b = previous[i];
                int c = i >= channels ? previous[i - channels] : 0;
                int v = current[i];
                current[i] = filter switch
                {
                    0 => (byte)v,
                    1 => (byte)(v + a),
                    2 => (byte)(v + b),
                    3 => (byte)(v + (a + b) / 2),
                    4 => (byte)(v + Paeth(a, b, c)),
                    _ => (byte)v,
                };
            }
            for (int x = 0; x < width; x++)
            {
                ColorBgra color;
                if (channels == 4) color = new ColorBgra(current[x * 4 + 2], current[x * 4 + 1], current[x * 4], current[x * 4 + 3]);
                else if (channels == 3) color = new ColorBgra(current[x * 3 + 2], current[x * 3 + 1], current[x * 3], 255);
                else color = new ColorBgra(current[x], current[x], current[x], 255);
                surface[x, y] = color;
            }
            (previous, current) = (current, previous);
        }
        return true;
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}

/// <summary>BMP writer/reader (32-bit BI_RGB write; 24/32-bit BI_RGB and BI_BITFIELDS read).</summary>
public static class BmpCodec
{
    public static void Write(Stream stream, Surface surface, bool alpha)
    {
        int bpp = alpha ? 32 : 24;
        int rowSize = ((surface.Width * bpp + 31) / 32) * 4;
        int dataSize = rowSize * surface.Height;
        using var bw = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        bw.Write((byte)'B'); bw.Write((byte)'M');
        bw.Write(14 + 40 + dataSize);
        bw.Write(0);
        bw.Write(14 + 40);
        bw.Write(40);
        bw.Write(surface.Width);
        bw.Write(surface.Height);
        bw.Write((short)1);
        bw.Write((short)bpp);
        bw.Write(0);
        bw.Write(dataSize);
        bw.Write(2835);
        bw.Write(2835);
        bw.Write(0);
        bw.Write(0);
        var row = new byte[rowSize];
        for (int y = surface.Height - 1; y >= 0; y--)
        {
            Array.Clear(row);
            for (int x = 0; x < surface.Width; x++)
            {
                var c = surface[x, y];
                row[x * (bpp / 8)] = c.B;
                row[x * (bpp / 8) + 1] = c.G;
                row[x * (bpp / 8) + 2] = c.R;
                if (alpha) row[x * 4 + 3] = c.A;
            }
            bw.Write(row);
        }
        bw.Flush();
    }

    public static Surface Read(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var b = ms.ToArray();
        if (b.Length < 54 || b[0] != 'B' || b[1] != 'M') throw new InvalidDataException("Not a BMP file.");
        int dataOffset = BitConverter.ToInt32(b, 10);
        int headerSize = BitConverter.ToInt32(b, 14);
        int width = BitConverter.ToInt32(b, 18);
        int height = BitConverter.ToInt32(b, 22);
        bool topDown = height < 0;
        height = Math.Abs(height);
        int bpp = BitConverter.ToInt16(b, 28);
        int compression = BitConverter.ToInt32(b, 30);
        if (headerSize < 40) throw new NotSupportedException("OS/2 BMP headers are not supported.");
        int rowSize = ((width * bpp + 31) / 32) * 4;
        var surface = new Surface(width, height);
        for (int y = 0; y < height; y++)
        {
            int srcY = topDown ? y : height - 1 - y;
            int rowOffset = dataOffset + srcY * rowSize;
            for (int x = 0; x < width; x++)
            {
                ColorBgra color;
                if (bpp == 32)
                {
                    int o = rowOffset + x * 4;
                    color = compression == 3
                        ? new ColorBgra(Extract(BitConverter.ToUInt32(b, o), BitConverter.ToUInt32(b, 54)),
                            Extract(BitConverter.ToUInt32(b, o), BitConverter.ToUInt32(b, 58)),
                            Extract(BitConverter.ToUInt32(b, o), BitConverter.ToUInt32(b, 62)),
                            Extract(BitConverter.ToUInt32(b, o), BitConverter.ToUInt32(b, 66)))
                        : new ColorBgra(b[o], b[o + 1], b[o + 2], b[o + 3]);
                    if (compression != 3 && color.A == 0) color = color.WithAlpha(255);
                }
                else if (bpp == 24)
                {
                    int o = rowOffset + x * 3;
                    color = new ColorBgra(b[o], b[o + 1], b[o + 2], 255);
                }
                else throw new NotSupportedException($"BMP bit depth {bpp} is not supported.");
                surface[x, y] = color;
            }
        }
        return surface;
    }

    private static byte Extract(uint v, uint mask)
    {
        if (mask == 0) return 255;
        int shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
        uint max = mask >> shift;
        return (byte)(((v & mask) >> shift) * 255 / max);
    }
}

/// <summary>
/// Minimal GIF89a encoder: single frame, 6x6x6 colour cube palette, LZW compression. Reading is delegated
/// to Skia.
/// </summary>
public static class GifCodec
{
    public static void Write(Stream stream, Surface surface)
    {
        int width = surface.Width, height = surface.Height;

        // Palette index 0 stays black: it is still where every pixel below the alpha
        // threshold lands, so semi-transparent areas look exactly as they did before.
        // Indices 1..N carry colours computed from this image's own pixels, weighted by
        // how often each one occurs; the table is then padded back to 256 entries because
        // the 0xF7 header flag written below promises the reader exactly 256.
        var adaptive = Quantizer.BuildPalette(surface, 255);
        var palette = new ColorBgra[256];
        palette[0] = ColorBgra.Black;
        for (int i = 0; i < adaptive.Length && i < 255; i++) palette[i + 1] = adaptive[i];
        for (int i = adaptive.Length + 1; i < 256; i++) palette[i] = palette[i - 1];

        var indices = Quantizer.MapToIndices(surface, palette, dither: true, alphaThreshold: 128, transparentIndex: 0);
        using var bw = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("GIF89a"));
        bw.Write((ushort)width);
        bw.Write((ushort)height);
        bw.Write((byte)0xF7); // global colour table, 256 entries
        bw.Write((byte)0);
        bw.Write((byte)0);
        foreach (var c in palette) { bw.Write(c.R); bw.Write(c.G); bw.Write(c.B); }
        bw.Write((byte)0x2C);
        bw.Write((ushort)0); bw.Write((ushort)0);
        bw.Write((ushort)width); bw.Write((ushort)height);
        bw.Write((byte)0);
        bw.Write((byte)8);
        var lzw = EncodeLzw(indices);
        int pos = 0;
        while (pos < lzw.Length)
        {
            int n = Math.Min(255, lzw.Length - pos);
            bw.Write((byte)n);
            bw.Write(lzw, pos, n);
            pos += n;
        }
        bw.Write((byte)0);
        bw.Write((byte)0x3B);
        bw.Flush();
    }

    private static byte[] EncodeLzw(byte[] indices)
    {
        const int clearCode = 256, endCode = 257;
        int codeSize = 9, nextCode = 258;
        var dictionary = new Dictionary<(int Prefix, byte Suffix), int>();
        var output = new List<byte>();
        int bitBuffer = 0, bitCount = 0;
        void Emit(int code)
        {
            bitBuffer |= code << bitCount;
            bitCount += codeSize;
            while (bitCount >= 8)
            {
                output.Add((byte)(bitBuffer & 0xFF));
                bitBuffer >>= 8;
                bitCount -= 8;
            }
        }
        Emit(clearCode);
        int prefix = indices.Length > 0 ? indices[0] : 0;
        for (int i = 1; i < indices.Length; i++)
        {
            byte suffix = indices[i];
            if (dictionary.TryGetValue((prefix, suffix), out int code))
            {
                prefix = code;
                continue;
            }
            Emit(prefix);
            if (nextCode < 4096)
            {
                dictionary[(prefix, suffix)] = nextCode++;
                if (nextCode > (1 << codeSize) && codeSize < 12) codeSize++;
            }
            else
            {
                Emit(clearCode);
                dictionary.Clear();
                codeSize = 9;
                nextCode = 258;
            }
            prefix = suffix;
        }
        Emit(prefix);
        Emit(endCode);
        if (bitCount > 0) output.Add((byte)(bitBuffer & 0xFF));
        return output.ToArray();
    }
}
