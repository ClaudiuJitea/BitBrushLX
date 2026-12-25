using System.Text;
using BitBrush.Core;

namespace BitBrush.IO;

/// <summary>
/// Baseline TIFF reader/writer (uncompressed and PackBits, 8/16-bit RGB/RGBA/greyscale). This is the subset
/// needed for a Linux-first editor; the full TIFF feature matrix is out of scope by design.
/// </summary>
public sealed class TiffFileType : IFileType
{
    public string Id => "tiff";
    public string Name => "TIFF";
    public IReadOnlyList<string> Extensions => new[] { ".tif", ".tiff" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var bytes = ms.ToArray();
        bool little = bytes[0] == (byte)'I';
        int ReadU16(int o) => little ? bytes[o] | (bytes[o + 1] << 8) : (bytes[o] << 8) | bytes[o + 1];
        int ReadU32(int o) => little
            ? bytes[o] | (bytes[o + 1] << 8) | (bytes[o + 2] << 16) | (bytes[o + 3] << 24)
            : (bytes[o] << 24) | (bytes[o + 1] << 16) | (bytes[o + 2] << 8) | bytes[o + 3];
        if (ReadU16(2) != 42) throw new InvalidDataException("Not a TIFF file.");
        int ifd = ReadU32(4);
        int count = ReadU16(ifd);
        var tags = new Dictionary<int, int>();
        for (int i = 0; i < count; i++)
        {
            int e = ifd + 2 + i * 12;
            tags[ReadU16(e)] = e;
        }
        int width = ReadU32(tags[256] + 8);
        int height = ReadU32(tags[257] + 8);
        int compression = tags.TryGetValue(259, out var c) ? ReadU16(c + 8) : 1;
        int photometric = tags.TryGetValue(262, out var p) ? ReadU16(p + 8) : 2;
        int bitsPerSample = tags.ContainsKey(258) ? ReadSingle(258) : 8;
        int spp = tags.TryGetValue(277, out var s) ? ReadU16(s + 8) : photometric == 2 ? 3 : 1;
        int rowsPerStrip = tags.TryGetValue(278, out var rps) ? ReadU32(rps + 8) : height;
        var stripOffsets = ReadArray(273);
        var stripCounts = ReadArray(279);
        var surface = new Surface(width, height);
        int row = 0;
        for (int strip = 0; strip < stripOffsets.Count && row < height; strip++)
        {
            int rows = Math.Min(rowsPerStrip, height - row);
            int byteCount = stripCounts.Count > strip ? stripCounts[strip] : rows * width * spp * (bitsPerSample / 8);
            var data = DecodeStrip(bytes, stripOffsets[strip], byteCount, compression);
            int src = 0;
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    ColorBgra color;
                    if (photometric == 2)
                    {
                        byte r = ReadSample(data, ref src, bitsPerSample);
                        byte g = ReadSample(data, ref src, bitsPerSample);
                        byte bl = ReadSample(data, ref src, bitsPerSample);
                        byte a = spp >= 4 ? ReadSample(data, ref src, bitsPerSample) : (byte)255;
                        color = new ColorBgra(bl, g, r, a);
                    }
                    else if (photometric == 1)
                    {
                        byte v = ReadSample(data, ref src, bitsPerSample);
                        byte a = spp >= 2 ? ReadSample(data, ref src, bitsPerSample) : (byte)255;
                        color = new ColorBgra(v, v, v, a);
                    }
                    else if (photometric == 0)
                    {
                        byte v = (byte)(255 - ReadSample(data, ref src, bitsPerSample));
                        color = new ColorBgra(v, v, v, 255);
                    }
                    else throw new NotSupportedException($"TIFF photometric interpretation {photometric} is not supported.");
                    surface[x, row + y] = color;
                }
            }
            row += rows;
        }
        var doc = new Document(width, height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        if (tags.TryGetValue(282, out var xres) && (uint)ReadU32(xres + 8) + 8L <= bytes.Length)
        {
            double value = (uint)ReadU32(ReadU32(xres + 8)) / (double)Math.Max(1u, (uint)ReadU32(ReadU32(xres + 8) + 4));
            int unit = tags.TryGetValue(296, out var ru) ? ReadU16(ru + 8) : 2;
            double dpi = unit switch { 2 => Math.Round(value, 2), 3 => Math.Round(value * 2.54, 2), _ => 0 };
            if (dpi is >= 1 and <= 100_000) doc.Dpi = dpi;
        }
        return new LoadResult { Document = doc, FileTypeName = Name };

        int ReadSingle(int tag)
        {
            int e = tags[tag];
            int type = ReadU16(e + 2);
            int n = ReadU32(e + 4);
            int size = type switch { 3 => 2, 4 => 4, _ => 1 };
            int valueOffset = n * size <= 4 ? e + 8 : ReadU32(e + 8);
            return size switch
            {
                2 => ReadU16(valueOffset),
                4 => ReadU32(valueOffset),
                _ => bytes[valueOffset],
            };
        }

        List<int> ReadArray(int tag)
        {
            int e = tags[tag];
            int type = ReadU16(e + 2);
            int n = ReadU32(e + 4);
            int size = type switch { 3 => 2, 4 => 4, _ => 1 };
            int valueOffset = n * size <= 4 ? e + 8 : ReadU32(e + 8);
            var result = new List<int>(n);
            for (int i = 0; i < n; i++)
            {
                result.Add(size switch
                {
                    2 => ReadU16(valueOffset + i * 2),
                    4 => ReadU32(valueOffset + i * 4),
                    _ => bytes[valueOffset + i],
                });
            }
            return result;
        }
    }

    private static byte ReadSample(byte[] data, ref int index, int bits)
    {
        if (bits == 8) return data[index++];
        if (bits == 16)
        {
            byte value = data[index];
            index += 2;
            return value;
        }
        throw new NotSupportedException($"TIFF bits-per-sample {bits} is not supported.");
    }

    private static byte[] DecodeStrip(byte[] data, int offset, int count, int compression)
    {
        if (compression == 1)
        {
            var copy = new byte[count];
            Array.Copy(data, offset, copy, 0, Math.Min(count, data.Length - offset));
            return copy;
        }
        if (compression == 32773)
        {
            var output = new List<byte>(count);
            int i = offset;
            while (i < data.Length && output.Count < count)
            {
                sbyte n = (sbyte)data[i++];
                if (n >= 0)
                {
                    for (int k = 0; k <= n && i < data.Length; k++) output.Add(data[i++]);
                }
                else if (n != -128)
                {
                    byte v = data[i++];
                    for (int k = 0; k < 1 - n; k++) output.Add(v);
                }
            }
            return output.ToArray();
        }
        throw new NotSupportedException($"TIFF compression {compression} is not supported (uncompressed and PackBits are).");
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        bool alpha = options.BitDepth == SaveBitDepth.ThirtyTwo;
        int width = flat.Width, height = flat.Height;
        int samples = alpha ? 4 : 3;
        int dataLength = width * height * samples;
        int bitsOffset = 8 + 2 + 12 * 12 + 4;
        int xresOffset = bitsOffset + samples * 2;
        int dataOffset = xresOffset + 16;
        using var bw = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        bw.Write((byte)'I'); bw.Write((byte)'I'); bw.Write((ushort)42); bw.Write((uint)8);
        bw.Write((ushort)12);
        void Entry(ushort tag, ushort type, uint count, uint value)
        {
            bw.Write(tag); bw.Write(type); bw.Write(count); bw.Write(value);
        }
        Entry(256, 4, 1, (uint)width);
        Entry(257, 4, 1, (uint)height);
        Entry(258, 3, (uint)samples, (uint)bitsOffset);
        Entry(259, 3, 1, 1);
        Entry(262, 3, 1, 2);
        Entry(273, 4, 1, (uint)dataOffset);
        Entry(277, 3, 1, (uint)samples);
        Entry(278, 4, 1, (uint)height);
        Entry(279, 4, 1, (uint)dataLength);
        Entry(282, 5, 1, (uint)xresOffset);
        Entry(283, 5, 1, (uint)(xresOffset + 8));
        Entry(296, 3, 1, 2);
        bw.Write(0u);
        for (int i = 0; i < samples; i++) bw.Write((ushort)8);
        void Rational(uint num, uint den) { bw.Write(num); bw.Write(den); }
        Rational((uint)Math.Round(document.Dpi * 100), 100);
        Rational((uint)Math.Round(document.Dpi * 100), 100);
        for (int i = 0; i < flat.Pixels.Length; i++)
        {
            var c = flat.Pixels[i];
            bw.Write(c.R); bw.Write(c.G); bw.Write(c.B);
            if (alpha) bw.Write(c.A);
        }
        bw.Flush();
    }
}
