using System.Text;
using BitBrush.Core;

namespace BitBrush.IO;

/// <summary>
/// DDS reader/writer: uncompressed BGRA/BGR and BC1/BC2/BC3 block decoding; writes uncompressed BGRA32.
/// </summary>
public sealed class DdsFileType : IFileType
{
    public string Id => "dds";
    public string Name => "DirectDraw Surface (DDS)";
    public IReadOnlyList<string> Extensions => new[] { ".dds" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var b = ms.ToArray();
        if (b.Length < 128 || b[0] != 'D' || b[1] != 'D' || b[2] != 'S' || b[3] != ' ') throw new InvalidDataException("Not a DDS file.");
        int height = BitConverter.ToInt32(b, 12);
        int width = BitConverter.ToInt32(b, 16);
        int mipCount = Math.Max(1, BitConverter.ToInt32(b, 28));
        string fourCC = Encoding.ASCII.GetString(b, 84, 4);
        int rgbBitCount = BitConverter.ToInt32(b, 88);
        uint rMask = BitConverter.ToUInt32(b, 92), gMask = BitConverter.ToUInt32(b, 96);
        uint bMask = BitConverter.ToUInt32(b, 100), aMask = BitConverter.ToUInt32(b, 104);
        var surface = new Surface(width, height);
        int offset = 128;
        if (fourCC is "DXT1" or "DXT2" or "DXT3" or "DXT4" or "DXT5")
        {
            bool dxt1 = fourCC is "DXT1" or "DXT2";
            bool explicitAlpha = fourCC is "DXT2" or "DXT4";
            int blockBytes = dxt1 ? 8 : 16;
            for (int by = 0; by < height; by += 4)
            {
                for (int bx = 0; bx < width; bx += 4)
                {
                    if (offset + blockBytes > b.Length) break;
                    DecodeBlock(b, offset, bx, by, width, height, surface, dxt1, explicitAlpha);
                    offset += blockBytes;
                }
            }
        }
        else
        {
            int bpp = rgbBitCount / 8;
            if (bpp is not (3 or 4)) throw new NotSupportedException($"DDS bit count {rgbBitCount} is not supported.");
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int o = offset + (y * width + x) * bpp;
                    if (o + bpp > b.Length) break;
                    uint v = bpp == 4 ? BitConverter.ToUInt32(b, o) : (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16));
                    surface[x, y] = new ColorBgra(Extract(v, bMask), Extract(v, gMask), Extract(v, rMask),
                        aMask == 0 ? (byte)255 : Extract(v, aMask));
                }
            }
        }
        var doc = new Document(width, height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        return new LoadResult { Document = doc, FileTypeName = Name };
    }

    private static byte Extract(uint v, uint mask)
    {
        if (mask == 0) return 255;
        int shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
        uint max = mask >> shift;
        uint value = (v & mask) >> shift;
        return (byte)(value * 255 / max);
    }

    private static void DecodeBlock(byte[] b, int o, int bx, int by, int width, int height, Surface surface, bool dxt1, bool explicitAlpha)
    {
        ushort c0 = BitConverter.ToUInt16(b, o);
        ushort c1 = BitConverter.ToUInt16(b, o + 2);
        var colors = new ColorBgra[4];
        colors[0] = From565(c0); colors[1] = From565(c1);
        if (c0 > c1 || !dxt1)
        {
            colors[2] = ColorBgra.Lerp(colors[0], colors[1], 2.0 / 3.0);
            colors[3] = ColorBgra.Lerp(colors[0], colors[1], 1.0 / 3.0);
        }
        else
        {
            colors[2] = new ColorBgra(ByteMath.FastScale((byte)((colors[0].B + colors[1].B) / 2), 255), ByteMath.FastScale((byte)((colors[0].G + colors[1].G) / 2), 255), ByteMath.FastScale((byte)((colors[0].R + colors[1].R) / 2), 255), 255);
            colors[3] = new ColorBgra(0, 0, 0, 0);
        }
        uint indices = dxt1 ? BitConverter.ToUInt32(b, o + 4) : BitConverter.ToUInt32(b, o + 8);
        var alphas = new byte[16];
        if (!dxt1)
        {
            for (int i = 0; i < 16; i++)
            {
                if (explicitAlpha) alphas[i] = (byte)((b[o + i / 2] >> ((i & 1) * 4) & 0xF) * 17);
                else
                {
                    int a0 = b[o], a1 = b[o + 1];
                    var table = new int[8];
                    table[0] = a0; table[1] = a1;
                    if (a0 > a1)
                    {
                        for (int k = 1; k < 7; k++) table[k + 1] = ((7 - k) * a0 + k * a1) / 7;
                    }
                    else
                    {
                        for (int k = 1; k < 5; k++) table[k + 1] = ((5 - k) * a0 + k * a1) / 5;
                        table[6] = 0; table[7] = 255;
                    }
                    ulong bits = (ulong)BitConverter.ToUInt32(b, o + 2) | ((ulong)BitConverter.ToUInt16(b, o + 6) << 32);
                    alphas[i] = (byte)table[(bits >> (i * 3)) & 7];
                }
            }
        }
        for (int i = 0; i < 16; i++)
        {
            int x = bx + (i & 3), y = by + (i >> 2);
            if ((uint)x >= (uint)width || (uint)y >= (uint)height) continue;
            var c = colors[(indices >> (i * 2)) & 3];
            surface[x, y] = !dxt1 ? c.WithAlpha(alphas[i]) : c;
        }
    }

    private static ColorBgra From565(ushort v)
    {
        byte r = (byte)((v >> 11) * 255 / 31);
        byte g = (byte)(((v >> 5) & 0x3F) * 255 / 63);
        byte bl = (byte)((v & 0x1F) * 255 / 31);
        return new ColorBgra(bl, g, r, 255);
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        using var bw = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        bw.Write(Encoding.ASCII.GetBytes("DDS "));
        bw.Write(124);
        bw.Write(0x1 | 0x2 | 0x4 | 0x1000);
        bw.Write(flat.Height);
        bw.Write(flat.Width);
        bw.Write(flat.Width * 4);
        bw.Write(0);
        bw.Write(1);
        for (int i = 0; i < 11; i++) bw.Write(0);
        bw.Write(32);
        bw.Write(0x1 | 0x40);
        bw.Write(Encoding.ASCII.GetBytes("    "));
        bw.Write(32);
        bw.Write(0x00FF0000u);
        bw.Write(0x0000FF00u);
        bw.Write(0x000000FFu);
        bw.Write(0xFF000000u);
        bw.Write(0x1000u);
        bw.Write(0u); bw.Write(0u); bw.Write(0u); bw.Write(0u);
        for (int i = 0; i < flat.Pixels.Length; i++) bw.Write(flat.Pixels[i].ToUInt32());
        bw.Flush();
    }
}
