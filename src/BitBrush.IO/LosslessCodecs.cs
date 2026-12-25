using System.IO.Compression;
using BitBrush.Core;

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

    /// <param name="dpi">Resolution to note in the file; null leaves it out.</param>
    /// <param name="exif">Photo information to include.</param>
    public static void Write(Stream stream, Surface surface, bool alpha = true, double? dpi = null, byte[]? exif = null)
    {
        int channels = alpha ? 4 : 3, stride = surface.Width * channels, line = stride + 1, height = surface.Height;
        // Filtered rows are deflated in blocks, all of them at the same time: a block only loses the few bytes it could
        // have saved by referring back into the one before it.
        int rowsPerBlock = Math.Max(1, (1 << 20) / line), blocks = (height + rowsPerBlock - 1) / rowsPerBlock;
        var deflated = new byte[blocks][];
        var checksums = new (uint Adler, int Length)[blocks];
        void Block(int block)
        {
            int first = block * rowsPerBlock, count = Math.Min(rowsPerBlock, height - first);
            var data = new byte[count * line];
            FilterRows(surface, first, count, channels, data);
            checksums[block] = (Adler(data), data.Length);
            using var output = new MemoryStream();
            var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true);
            deflate.Write(data);
            // Flushing ends the block on a whole byte without marking it as the last one.
            deflate.Flush();
            long end = output.Length;
            deflate.Dispose();
            if (block < blocks - 1) output.SetLength(end);
            deflated[block] = output.ToArray();
        }
        if (blocks == 1) Block(0);
        else Parallel.For(0, blocks, Block);

        stream.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        Span<byte> ihdr = stackalloc byte[13];
        WriteBE(ihdr, 0, (uint)surface.Width);
        WriteBE(ihdr, 4, (uint)surface.Height);
        ihdr[8] = 8; ihdr[9] = (byte)(alpha ? 6 : 2); ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
        WriteChunk(stream, "IHDR", ihdr);
        if (dpi is > 0)
        {
            Span<byte> phys = stackalloc byte[9];
            uint perMeter = (uint)PhotoInfo.PerMeter(dpi.Value);
            WriteBE(phys, 0, perMeter);
            WriteBE(phys, 4, perMeter);
            phys[8] = 1;
            WriteChunk(stream, "pHYs", phys);
        }
        if (exif is not null) WriteChunk(stream, "eXIf", exif);

        uint adler = 1;
        foreach (var (part, length) in checksums) adler = CombineAdler(adler, part, length);
        var idat = new byte[2 + deflated.Sum(d => (long)d.Length) + 4];
        idat[0] = 0x78;
        idat[1] = 0x9C;
        int at = 2;
        foreach (var part in deflated)
        {
            part.CopyTo(idat, at);
            at += part.Length;
        }
        WriteBE(idat, at, adler);
        WriteChunk(stream, "IDAT", idat);
        WriteChunk(stream, "IEND", ReadOnlySpan<byte>.Empty);
    }

    private static void FilterRows(Surface surface, int first, int count, int channels, byte[] output)
    {
        int stride = surface.Width * channels;
        var row = new byte[stride];
        var prior = new byte[stride];      // the previous row, unfiltered; zeroed for the first row
        var filtered = new byte[stride];
        void Unpack(int y, byte[] into)
        {
            var pixels = surface.Pixels.AsSpan(y * surface.Width, surface.Width);
            for (int x = 0, o = 0; x < pixels.Length; x++, o += channels)
            {
                var c = pixels[x];
                into[o] = c.R;
                into[o + 1] = c.G;
                into[o + 2] = c.B;
                if (channels == 4) into[o + 3] = c.A;
            }
        }
        if (first > 0) Unpack(first - 1, prior);
        for (int i = 0, at = 0; i < count; i++, at += stride + 1)
        {
            Unpack(first + i, row);
            // Try each of the five PNG row filters and keep the one whose output has the smallest
            // sum of absolute values (the standard heuristic: small residuals compress better).
            int bestScore = int.MaxValue;
            for (byte f = 0; f <= 4; f++)
            {
                int score = Filter(f, row, prior, filtered, channels);
                if (score >= bestScore) continue;
                bestScore = score;
                output[at] = f;
                filtered.CopyTo(output, at + 1);
            }
            (prior, row) = (row, prior);
        }
    }

    /// <summary>
    /// Writes one PNG row filter (0 none, 1 sub, 2 up, 3 average, 4 paeth) into <paramref name="dest"/>:
    /// the exact inverse of the reconstruction in <see cref="TryRead"/>. Returns the sum of absolute values.
    /// </summary>
    private static int Filter(byte type, byte[] row, byte[] prior, byte[] dest, int channels)
    {
        for (int i = 0; i < channels; i++)
        {
            dest[i] = type switch
            {
                2 or 4 => (byte)(row[i] - prior[i]), // without a left neighbour paeth is the one above
                3 => (byte)(row[i] - prior[i] / 2),
                _ => row[i],
            };
        }
        var v = row.AsSpan(channels);
        var left = row.AsSpan(0, v.Length);
        var up = prior.AsSpan(channels, v.Length);
        var upLeft = prior.AsSpan(0, v.Length);
        var d = dest.AsSpan(channels, v.Length);
        switch (type)
        {
            case 1: for (int i = 0; i < d.Length; i++) d[i] = (byte)(v[i] - left[i]); break;
            case 2: for (int i = 0; i < d.Length; i++) d[i] = (byte)(v[i] - up[i]); break;
            case 3: for (int i = 0; i < d.Length; i++) d[i] = (byte)(v[i] - (left[i] + up[i]) / 2); break;
            case 4: for (int i = 0; i < d.Length; i++) d[i] = (byte)(v[i] - Paeth(left[i], up[i], upLeft[i])); break;
            default: v.CopyTo(d); break;
        }
        int score = 0;
        foreach (byte value in dest) score += value < 128 ? value : 256 - value;
        return score;
    }

    private const uint AdlerBase = 65521;

    private static uint Adler(ReadOnlySpan<byte> data)
    {
        uint a = 1, b = 0;
        while (data.Length > 0)
        {
            var part = data[..Math.Min(5552, data.Length)]; // as many as fit before the sums could overflow
            foreach (byte v in part)
            {
                a += v;
                b += a;
            }
            a %= AdlerBase;
            b %= AdlerBase;
            data = data[part.Length..];
        }
        return b << 16 | a;
    }

    /// <summary>The checksum of two pieces of data in a row, from those of each.</summary>
    private static uint CombineAdler(uint first, uint second, int secondLength)
    {
        ulong a1 = first & 0xFFFF, b1 = first >> 16, a2 = second & 0xFFFF, b2 = second >> 16, n = (ulong)secondLength % AdlerBase;
        ulong a = (a1 + a2 + AdlerBase - 1) % AdlerBase;
        ulong b = (b1 + b2 + n * a1 + AdlerBase * (ulong)AdlerBase - n) % AdlerBase;
        return (uint)(b << 16 | a);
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
    public static void Write(Stream stream, Surface surface, bool alpha, double dpi = 72)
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
        bw.Write(PhotoInfo.PerMeter(dpi));
        bw.Write(PhotoInfo.PerMeter(dpi));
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

    public static Surface Read(Stream stream) => Read(stream, out _);

    /// <param name="dpi">The resolution noted in the file, or 0.</param>
    public static Surface Read(Stream stream, out double dpi)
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
        dpi = Math.Max(0, PhotoInfo.FromPerMeter(BitConverter.ToInt32(b, 38)));
        if (headerSize < 40) throw new NotSupportedException("OS/2 BMP headers are not supported.");
        int rowSize = ((width * bpp + 31) / 32) * 4;
        var surface = new Surface(width, height);
        // A 32-bit BMP without an alpha channel has zeros in the fourth byte everywhere; with one, zero means transparent.
        bool hasAlpha = false;
        if (bpp == 32 && compression != 3)
            for (int i = dataOffset + 3; i < Math.Min(b.Length, dataOffset + rowSize * height) && !hasAlpha; i += 4) hasAlpha = b[i] != 0;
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
                    if (compression != 3 && !hasAlpha) color = color.WithAlpha(255);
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
/// GIF89a encoder: a palette computed per frame, dithering, LZW compression, single pictures and animations. Reading
/// is delegated to Skia.
/// </summary>
public static class GifCodec
{
    private sealed record Frame(RectI Area, ColorBgra[] Palette, bool Transparent, byte[] Data);

    public static void Write(Stream stream, Surface surface) => Write(stream, new[] { (surface, 0) }, loop: false);

    /// <summary>Writes one picture, or several in turn, each shown for its number of milliseconds.</summary>
    public static void Write(Stream stream, IReadOnlyList<(Surface Picture, int Delay)> pictures, bool loop)
    {
        int width = pictures[0].Picture.Width, height = pictures[0].Picture.Height;
        // Without transparency a frame can stay and the next only paints what is different. Otherwise every frame
        // has to be cleared away first, and is written whole.
        bool opaque = pictures.All(p => !Array.Exists(p.Picture.Pixels, c => c.A < 128));
        var frames = new Frame[pictures.Count];
        Parallel.For(0, frames.Length, i =>
        {
            var picture = pictures[i].Picture;
            var area = opaque && i > 0 ? Difference(pictures[i - 1].Picture, picture) : picture.Bounds;
            frames[i] = Encode(picture, area);
        });

        using var bw = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        void Colors(ColorBgra[] palette) { foreach (var c in palette) { bw.Write(c.R); bw.Write(c.G); bw.Write(c.B); } }
        bw.Write(System.Text.Encoding.ASCII.GetBytes("GIF89a"));
        bw.Write((ushort)width);
        bw.Write((ushort)height);
        bw.Write((byte)0xF7); // global colour table, 256 entries
        bw.Write((byte)0);
        bw.Write((byte)0);
        Colors(frames[0].Palette);
        bool animated = frames.Length > 1;
        if (animated && loop)
        {
            bw.Write(new byte[] { 0x21, 0xFF, 11 });
            bw.Write(System.Text.Encoding.ASCII.GetBytes("NETSCAPE2.0"));
            bw.Write(new byte[] { 3, 1, 0, 0, 0 }); // for ever
        }
        for (int i = 0; i < frames.Length; i++)
        {
            var (area, palette, transparent, data) = frames[i];
            if (animated || transparent)
            {
                // Graphic control extension: what happens to the frame afterwards, its duration in hundredths of a
                // second, and transparent color index 0. Browsers slow down anything faster than 2/100.
                int disposal = !animated ? 0 : opaque ? 1 : 2;
                ushort delay = animated ? (ushort)Math.Clamp((int)Math.Round(pictures[i].Delay / 10.0), 2, 65535) : (ushort)0;
                bw.Write(new byte[] { 0x21, 0xF9, 4, (byte)(disposal << 2 | (transparent ? 1 : 0)), (byte)delay, (byte)(delay >> 8), 0, 0 });
            }
            bw.Write((byte)0x2C);
            bw.Write((ushort)area.X); bw.Write((ushort)area.Y);
            bw.Write((ushort)area.Width); bw.Write((ushort)area.Height);
            bw.Write((byte)(i == 0 ? 0 : 0x87)); // later frames bring their own 256 colors
            if (i > 0) Colors(palette);
            bw.Write((byte)8);
            for (int pos = 0; pos < data.Length;)
            {
                int n = Math.Min(255, data.Length - pos);
                bw.Write((byte)n);
                bw.Write(data, pos, n);
                pos += n;
            }
            bw.Write((byte)0);
        }
        bw.Write((byte)0x3B);
        bw.Flush();
    }

    private static Frame Encode(Surface picture, RectI area)
    {
        using var part = area == picture.Bounds ? null : picture.Clone(area);
        var surface = part ?? picture;
        // Palette index 0 is where every pixel below the alpha threshold lands; when there are any, the graphic
        // control extension declares it transparent.
        // Indices 1..N carry colours computed from this image's own pixels, weighted by
        // how often each one occurs; the table is then padded back to 256 entries because
        // the header flags promise the reader exactly 256.
        var adaptive = Quantizer.BuildPalette(surface, 255);
        var palette = new ColorBgra[256];
        palette[0] = ColorBgra.Black;
        for (int i = 0; i < adaptive.Length && i < 255; i++) palette[i + 1] = adaptive[i];
        for (int i = adaptive.Length + 1; i < 256; i++) palette[i] = palette[i - 1];
        var indices = Quantizer.MapToIndices(surface, palette, dither: true, alphaThreshold: 128, transparentIndex: 0);
        return new Frame(area, palette, Array.Exists(surface.Pixels, c => c.A < 128), EncodeLzw(indices));
    }

    /// <summary>The part of the picture that is not the same as before; one pixel when nothing changed, as a frame cannot be empty.</summary>
    private static RectI Difference(Surface before, Surface after)
    {
        int left = after.Width, top = after.Height, right = -1, bottom = -1;
        for (int y = 0; y < after.Height; y++)
        {
            var a = before.Pixels.AsSpan(y * after.Width, after.Width);
            var b = after.Pixels.AsSpan(y * after.Width, after.Width);
            int first = 0, last = after.Width - 1;
            while (first <= last && a[first] == b[first]) first++;
            if (first > last) continue;
            while (a[last] == b[last]) last--;
            (left, right, top, bottom) = (Math.Min(left, first), Math.Max(right, last), Math.Min(top, y), y);
        }
        return right < 0 ? new RectI(0, 0, 1, 1) : RectI.FromLtrb(left, top, right + 1, bottom + 1);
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
