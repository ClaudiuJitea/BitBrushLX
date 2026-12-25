using System.Buffers.Binary;
using BitBrush.Core;

namespace BitBrush.IO;

/// <summary>What to do on saving with the information a camera put into the photo.</summary>
public enum PhotoInfoMode
{
    Keep,
    KeepWithoutLocation,
    Remove,
}

/// <summary>
/// The parts of an image file besides its pixels: the resolution, and the photo information (EXIF: date, camera,
/// exposure, place). A document carries the latter in its metadata, so it also survives in a .bblx file.
/// </summary>
public static class PhotoInfo
{
    private const string Key = "Exif";
    private static readonly byte[] ExifHeader = "Exif\0\0"u8.ToArray();
    private const double InchesPerMeter = 1 / 0.0254;

    public static bool Has(Document document) => document.Metadata.ContainsKey(Key);

    /// <summary>Whether the photo information says where the photo was taken.</summary>
    public static bool HasLocation(Document document) => Get(document) is { } exif && ExifBlock.TryOpen(exif) is { } block && block.Find(0, ExifBlock.Gps) >= 0;

    /// <summary>What reading past the end of damaged data, or from a nonsensical place in it, leads to.</summary>
    private static bool IsDamage(Exception ex) => ex is IndexOutOfRangeException or ArgumentException or OverflowException;

    private static byte[]? Get(Document document)
    {
        if (!document.Metadata.TryGetValue(Key, out var text)) return null;
        try { return Convert.FromBase64String(text); }
        catch (FormatException) { return null; }
    }

    /// <summary>The photo information as it is to be written for the picture as it is now, or null when there is none.</summary>
    internal static byte[]? ForSaving(Document document, SaveOptions options)
    {
        if (options.PhotoInfo == PhotoInfoMode.Remove || Get(document) is not { } exif) return null;
        try { return ExifBlock.TryOpen(exif)?.Updated(document.Width, document.Height, document.Dpi, options.PhotoInfo == PhotoInfoMode.Keep); }
        catch (Exception ex) when (IsDamage(ex)) { return null; } // better none than a place that could not be taken out
    }

    /// <summary>Read the resolution and the photo information of a JPEG, PNG or WebP file into the document.</summary>
    internal static void Read(byte[] file, Document document)
    {
        double? dpi = null;
        byte[]? exif = null;
        try
        {
            if (file.Length > 4 && file[0] == 0xFF && file[1] == 0xD8) ReadJpeg(file, ref dpi, ref exif);
            else if (file.Length > 8 && file[0] == 0x89 && file[1] == 'P') ReadPng(file, ref dpi, ref exif);
            else if (file.Length > 12 && file.AsSpan(0, 4).SequenceEqual("RIFF"u8)) ReadWebP(file, ref exif);
        }
        catch (Exception ex) when (IsDamage(ex))
        {
            // A damaged header: the picture itself could be read, and that is what counts.
        }
        if (exif is not null && ExifBlock.TryOpen(exif) is { } block)
        {
            document.Metadata[Key] = Convert.ToBase64String(exif);
            try { dpi ??= block.Dpi(); }
            catch (Exception ex) when (IsDamage(ex)) { }
        }
        if (dpi is >= 1 and <= 100_000) document.Dpi = dpi.Value;
    }

    private static void ReadJpeg(byte[] b, ref double? dpi, ref byte[]? exif)
    {
        for (int i = 2; i + 4 <= b.Length && b[i] == 0xFF;)
        {
            int marker = b[i + 1];
            if (marker is 0xDA or 0xD9) break; // the picture starts
            if (marker == 0xFF) { i++; continue; }
            int length = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(i + 2));
            var data = b.AsSpan(i + 4, length - 2);
            if (marker == 0xE0 && data.Length >= 12 && data.StartsWith("JFIF\0"u8))
            {
                int x = BinaryPrimitives.ReadUInt16BigEndian(data[8..]);
                if (data[7] == 1 && x > 1) dpi = x;
                else if (data[7] == 2 && x > 0) dpi = Math.Round(x * 2.54, 2);
            }
            else if (marker == 0xE1 && data.StartsWith(ExifHeader)) exif ??= data[ExifHeader.Length..].ToArray();
            i += 2 + length;
        }
    }

    private static void ReadPng(byte[] b, ref double? dpi, ref byte[]? exif)
    {
        for (int i = 8; i + 12 <= b.Length;)
        {
            int length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(i)));
            var type = b.AsSpan(i + 4, 4);
            if (type.SequenceEqual("pHYs"u8) && length >= 9 && b[i + 16] == 1) dpi = FromPerMeter(BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(i + 8)));
            else if (type.SequenceEqual("eXIf"u8)) exif = b.AsSpan(i + 8, length).ToArray();
            i = checked(i + 12 + length);
        }
    }

    private static void ReadWebP(byte[] b, ref byte[]? exif)
    {
        for (int i = 12; i + 8 <= b.Length;)
        {
            int length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i + 4)));
            if (b.AsSpan(i, 4).SequenceEqual("EXIF"u8))
            {
                var data = b.AsSpan(i + 8, length);
                exif = (data.StartsWith(ExifHeader) ? data[ExifHeader.Length..] : data).ToArray();
            }
            i = checked(i + 8 + length + (length & 1));
        }
    }

    /// <summary>Pixels per metre are whole numbers, so 300 DPI is stored as 299.9994: read back the number that was meant.</summary>
    internal static double FromPerMeter(double perMeter)
    {
        double exact = perMeter / InchesPerMeter;
        return Math.Round(Math.Round(exact) * InchesPerMeter) == Math.Round(perMeter) ? Math.Round(exact) : Math.Round(exact, 2);
    }

    internal static int PerMeter(double dpi) => (int)Math.Round(dpi * InchesPerMeter);

    /// <summary>Put the resolution and the photo information into a finished JPEG file.</summary>
    internal static byte[] IntoJpeg(byte[] jpeg, double dpi, byte[]? exif)
    {
        using var result = new MemoryStream(jpeg.Length + (exif?.Length ?? 0) + 64);
        result.Write(jpeg, 0, 2);
        ushort density = (ushort)Math.Clamp(Math.Round(dpi), 1, 65535);
        result.Write([0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 1, (byte)(density >> 8), (byte)density, (byte)(density >> 8), (byte)density, 0, 0]);
        if (exif is not null && exif.Length + ExifHeader.Length + 2 <= 65535) // what fits into one segment, which is all there may be
        {
            int length = exif.Length + ExifHeader.Length + 2;
            result.Write([0xFF, 0xE1, (byte)(length >> 8), (byte)length]);
            result.Write(ExifHeader);
            result.Write(exif);
        }
        int rest = 2;
        // The encoder's own header with a resolution of its own.
        while (rest + 4 <= jpeg.Length && jpeg[rest] == 0xFF && jpeg[rest + 1] == 0xE0) rest += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(rest + 2));
        result.Write(jpeg, rest, jpeg.Length - rest);
        return result.ToArray();
    }

    /// <summary>Put the photo information into a finished WebP file, which needs its extended form for that.</summary>
    internal static byte[] IntoWebP(byte[] webp, int width, int height, bool alpha, byte[]? exif)
    {
        if (exif is null || webp.Length < 20) return webp;
        const byte HasExif = 0x08, HasAlpha = 0x10;
        using var result = new MemoryStream(webp.Length + exif.Length + 64);
        result.Write(webp, 0, 12);
        void Size24(int value) => result.Write([(byte)value, (byte)(value >> 8), (byte)(value >> 16)]);
        if (webp.AsSpan(12, 4).SequenceEqual("VP8X"u8))
        {
            result.Write(webp, 12, 8);
            result.WriteByte((byte)(webp[20] | HasExif));
            result.Write(webp, 21, webp.Length - 21);
        }
        else
        {
            result.Write("VP8X"u8);
            result.Write([10, 0, 0, 0, (byte)(HasExif | (alpha ? HasAlpha : 0)), 0, 0, 0]);
            Size24(width - 1);
            Size24(height - 1);
            result.Write(webp, 12, webp.Length - 12);
        }
        if ((result.Length & 1) == 1) result.WriteByte(0);
        result.Write("EXIF"u8);
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)exif.Length);
        result.Write(size);
        result.Write(exif);
        if ((exif.Length & 1) == 1) result.WriteByte(0);
        var file = result.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(file.Length - 8));
        return file;
    }
}

/// <summary>The EXIF data itself: a small TIFF file of numbered entries, some of which lead to further lists of entries.</summary>
internal sealed class ExifBlock
{
    public const int Gps = 0x8825;
    private const int Orientation = 0x0112, XResolution = 0x011A, YResolution = 0x011B, ResolutionUnit = 0x0128, ExifList = 0x8769;
    private const int PixelWidth = 0xA002, PixelHeight = 0xA003, ThumbnailOffset = 0x0201, ThumbnailLength = 0x0202;

    private readonly byte[] _b;
    private readonly bool _little;

    private ExifBlock(byte[] bytes, bool little)
    {
        _b = bytes;
        _little = little;
    }

    public static ExifBlock? TryOpen(byte[] bytes)
    {
        if (bytes.Length < 14) return null;
        bool little = bytes[0] == 'I' && bytes[1] == 'I';
        if (!little && !(bytes[0] == 'M' && bytes[1] == 'M')) return null;
        var block = new ExifBlock(bytes, little);
        return block.U16(2) == 42 && block.IsList(block.First) ? block : null;
    }

    private int U16(int at) => _little ? BinaryPrimitives.ReadUInt16LittleEndian(_b.AsSpan(at)) : BinaryPrimitives.ReadUInt16BigEndian(_b.AsSpan(at));
    private uint U32(int at) => _little ? BinaryPrimitives.ReadUInt32LittleEndian(_b.AsSpan(at)) : BinaryPrimitives.ReadUInt32BigEndian(_b.AsSpan(at));

    private void Set16(int at, int value)
    {
        if (_little) BinaryPrimitives.WriteUInt16LittleEndian(_b.AsSpan(at), (ushort)value);
        else BinaryPrimitives.WriteUInt16BigEndian(_b.AsSpan(at), (ushort)value);
    }

    private void Set32(int at, uint value)
    {
        if (_little) BinaryPrimitives.WriteUInt32LittleEndian(_b.AsSpan(at), value);
        else BinaryPrimitives.WriteUInt32BigEndian(_b.AsSpan(at), value);
    }

    private long First => U32(4);

    private bool IsList(long at) => at >= 8 && at + 6 <= _b.Length && at + 2 + U16((int)at) * 12L + 4 <= _b.Length;

    /// <summary>Position of an entry in the list at <paramref name="list"/> (0 for the first list), or -1.</summary>
    public int Find(int list, int tag)
    {
        if (list == 0) list = (int)First;
        for (int i = 0, n = U16(list); i < n; i++)
            if (U16(list + 2 + i * 12) == tag) return list + 2 + i * 12;
        return -1;
    }

    private int SubList(int tag) => Find(0, tag) is var e and >= 0 && IsList(U32(e + 8)) ? (int)U32(e + 8) : -1;

    public double? Dpi()
    {
        int x = Find(0, XResolution);
        if (x < 0 || U32(x + 8) + 8L > _b.Length) return null;
        double value = U32((int)U32(x + 8)) / (double)Math.Max(1, U32((int)U32(x + 8) + 4));
        int unit = Find(0, ResolutionUnit) is var u and >= 0 ? U16(u + 8) : 2;
        return unit switch { 2 => Math.Round(value, 2), 3 => Math.Round(value * 2.54, 2), _ => null };
    }

    /// <summary>
    /// A copy that is true for the picture as it is saved: upright, in its present size and resolution, and without the
    /// small preview, which would still show the unedited photo.
    /// </summary>
    public byte[] Updated(int width, int height, double dpi, bool keepLocation)
    {
        var copy = new ExifBlock((byte[])_b.Clone(), _little);
        copy.Update(width, height, dpi);
        if (!keepLocation) copy.RemoveLocation();
        return copy.WithoutThumbnail();
    }

    private void Update(int width, int height, double dpi)
    {
        if (Find(0, Orientation) is var o and >= 0) Set16(o + 8, 1);
        if (Find(0, ResolutionUnit) is var u and >= 0) Set16(u + 8, 2);
        foreach (int tag in new[] { XResolution, YResolution })
        {
            int e = Find(0, tag);
            if (e < 0 || U32(e + 8) + 8L > _b.Length) continue;
            Set32((int)U32(e + 8), (uint)Math.Round(dpi * 100));
            Set32((int)U32(e + 8) + 4, 100);
        }
        if (SubList(ExifList) is var exif and >= 0)
        {
            foreach (var (tag, value) in new[] { (PixelWidth, width), (PixelHeight, height) })
            {
                int e = Find(exif, tag);
                if (e < 0) continue;
                Set16(e + 2, 4); // as a 32-bit number, which always fits
                Set32(e + 4, 1);
                Set32(e + 8, (uint)value);
            }
        }
    }

    private static int SizeOf(int type) => type switch { 3 or 8 => 2, 4 or 9 or 11 => 4, 5 or 10 or 12 => 8, _ => 1 };

    private void RemoveLocation()
    {
        int entry = Find(0, Gps);
        if (entry < 0) return;
        int gps = SubList(Gps);
        if (gps < 0) throw new ArgumentException("The list with the place is damaged.");
        for (int i = 0, n = U16(gps); i < n; i++)
        {
            int e = gps + 2 + i * 12;
            long bytes = SizeOf(U16(e + 2)) * (long)U32(e + 4);
            if (bytes > 4) Array.Clear(_b, checked((int)U32(e + 8)), checked((int)bytes));
        }
        Array.Clear(_b, gps, 2 + U16(gps) * 12 + 4);
        // Close the gap in the list; the pointer to the next list follows the last entry.
        int list = (int)First, count = U16(list), end = list + 2 + count * 12 + 4;
        Array.Copy(_b, entry + 12, _b, entry, end - entry - 12);
        Array.Clear(_b, end - 12, 12);
        Set16(list, count - 1);
    }

    private byte[] WithoutThumbnail()
    {
        int list = (int)First, next = list + 2 + U16(list) * 12;
        long second = U32(next);
        Set32(next, 0);
        if (!IsList(second)) return _b;
        int offset = Find((int)second, ThumbnailOffset), length = Find((int)second, ThumbnailLength);
        if (offset < 0 || length < 0) return _b;
        long from = U32(offset + 8), size = U32(length + 8);
        if (from < 8 || from + size > _b.Length) return _b;
        Array.Clear(_b, (int)from, (int)size);
        // It usually comes last, and then need not be written at all.
        return from + size >= _b.Length - 4 ? _b[..(int)from] : _b;
    }
}
