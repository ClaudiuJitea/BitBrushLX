using BitBrush.Core;

namespace BitBrush.IO;

/// <summary>
/// TGA reader/writer: uncompressed and RLE true-colour (24/32bpp) plus 8-bit greyscale.
/// </summary>
public sealed class TgaFileType : IFileType
{
    public string Id => "tga";
    public string Name => "Truevision TGA";
    public IReadOnlyList<string> Extensions => new[] { ".tga", ".targa" };
    public bool CanRead => true;
    public bool CanWrite => true;

    public LoadResult Read(Stream stream, string? fileName = null)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var b = ms.ToArray();
        if (b.Length < 18) throw new InvalidDataException("Not a TGA file.");
        int idLength = b[0];
        int colorMapType = b[1];
        int imageType = b[2];
        int width = b[12] | (b[13] << 8);
        int height = b[14] | (b[15] << 8);
        int bpp = b[16];
        int descriptor = b[17];
        if (colorMapType != 0) throw new NotSupportedException("Colour-mapped TGA files are not supported.");
        bool rle = imageType is 10 or 11;
        bool gray = imageType is 3 or 11;
        int bytesPerPixel = bpp / 8;
        if (!gray && bytesPerPixel is not (3 or 4)) throw new NotSupportedException($"TGA bpp {bpp} is not supported.");
        var surface = new Surface(width, height);
        int offset = 18 + idLength;
        var pixels = new ColorBgra[width * height];
        int index = 0;
        while (index < pixels.Length && offset < b.Length)
        {
            int run = 1;
            bool repeated = false;
            if (rle)
            {
                int packet = b[offset++];
                repeated = (packet & 0x80) != 0;
                run = (packet & 0x7F) + 1;
            }
            if (repeated)
            {
                var color = ReadPixel(b, offset, bytesPerPixel, gray);
                offset += bytesPerPixel;
                for (int i = 0; i < run && index < pixels.Length; i++) pixels[index++] = color;
            }
            else
            {
                for (int i = 0; i < run && index < pixels.Length; i++)
                {
                    pixels[index++] = ReadPixel(b, offset, bytesPerPixel, gray);
                    offset += bytesPerPixel;
                }
            }
            if (!rle) run = 1;
        }
        bool topDown = (descriptor & 0x20) != 0;
        for (int y = 0; y < height; y++)
        {
            int sy = topDown ? y : height - 1 - y;
            for (int x = 0; x < width; x++) surface[x, sy] = pixels[y * width + x];
        }
        var doc = new Document(width, height, fileName is null ? null : Path.GetFileNameWithoutExtension(fileName));
        doc.Layers[0].ReplaceSurface(surface);
        return new LoadResult { Document = doc, FileTypeName = Name };
    }

    private static ColorBgra ReadPixel(byte[] b, int o, int bpp, bool gray)
    {
        if (gray) return new ColorBgra(b[o], b[o], b[o], 255);
        byte bl = b[o], g = b[o + 1], r = b[o + 2];
        byte a = bpp == 4 ? b[o + 3] : (byte)255;
        return new ColorBgra(bl, g, r, a);
    }

    public void Write(Stream stream, Document document, SaveOptions options)
    {
        using var flat = document.Flatten();
        bool alpha = options.BitDepth == SaveBitDepth.ThirtyTwo;
        int bpp = alpha ? 32 : 24;
        using var bw = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        bw.Write((byte)0); bw.Write((byte)0);
        bw.Write((byte)2);
        for (int i = 0; i < 5; i++) bw.Write((byte)0);
        bw.Write((ushort)0); bw.Write((ushort)0);
        bw.Write((ushort)flat.Width); bw.Write((ushort)flat.Height);
        bw.Write((byte)bpp);
        bw.Write((byte)(alpha ? 0x28 : 0x20));
        for (int y = 0; y < flat.Height; y++)
        {
            for (int x = 0; x < flat.Width; x++)
            {
                var c = flat[x, y];
                bw.Write(c.B); bw.Write(c.G); bw.Write(c.R);
                if (alpha) bw.Write(c.A);
            }
        }
        bw.Flush();
    }
}
