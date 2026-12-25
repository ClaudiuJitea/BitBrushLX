using System.Globalization;
using System.Text;
using BitBrush.Core;

namespace BitBrush.IO;

/// <summary>Colour palettes as text: GIMP and Inkscape (.gpl), Paint.NET (.txt) and plain lists of hex colours (.hex).</summary>
public static class PaletteFile
{
    /// <summary>More than this is not a palette to pick from, and would make the panel unusable.</summary>
    public const int MaxColors = 1024;

    public static List<ColorBgra> Load(string path) => Parse(File.ReadAllText(path));

    /// <summary>The colours in the text, whichever of the formats it is. Throws <see cref="FormatException"/> when there are none.</summary>
    public static List<ColorBgra> Parse(string text)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).ToList();
        bool gimp = lines.Count > 0 && lines[0].TrimStart('\uFEFF').StartsWith("GIMP Palette", StringComparison.OrdinalIgnoreCase);
        var colors = new List<ColorBgra>();
        foreach (var line in lines)
        {
            var color = gimp ? ParseGimp(line) : ParseHex(line);
            if (color is { } c) colors.Add(c);
            if (colors.Count == MaxColors) break;
        }
        if (colors.Count == 0) throw new FormatException("No colors were found in this file.");
        return colors;
    }

    public static void Save(string path, IReadOnlyList<ColorBgra> colors)
    {
        string text = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".gpl" => FormatGimp(colors, Path.GetFileNameWithoutExtension(path)),
            ".hex" => string.Concat(colors.Select(c => $"{c.R:X2}{c.G:X2}{c.B:X2}\n")),
            _ => "; Paint.NET palette, saved by BitBrushLX. One color per line: AARRGGBB\n" + string.Concat(colors.Select(c => $"{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}\n")),
        };
        AtomicFile.Write(path, stream => stream.Write(new UTF8Encoding(false).GetBytes(text)));
    }

    private static string FormatGimp(IReadOnlyList<ColorBgra> colors, string name)
    {
        var text = new StringBuilder("GIMP Palette\n").Append("Name: ").Append(name).Append("\nColumns: 0\n#\n");
        foreach (var c in colors) text.Append(CultureInfo.InvariantCulture, $"{c.R,3} {c.G,3} {c.B,3}\t#{c.R:X2}{c.G:X2}{c.B:X2}\n");
        return text.ToString();
    }

    /// <summary>"R G B name"; the header lines and comments do not start with three numbers.</summary>
    private static ColorBgra? ParseGimp(string line)
    {
        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return null;
        return byte.TryParse(parts[0], out byte r) && byte.TryParse(parts[1], out byte g) && byte.TryParse(parts[2], out byte b) ? new ColorBgra(b, g, r, 255) : null;
    }

    /// <summary>RRGGBB or AARRGGBB, with or without #; what follows a semicolon is a comment.</summary>
    private static ColorBgra? ParseHex(string line)
    {
        int comment = line.IndexOf(';');
        if (comment >= 0) line = line[..comment];
        line = line.Trim().TrimStart('\uFEFF').TrimStart('#');
        if (line.Length is not (6 or 8) || !uint.TryParse(line, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint v)) return null;
        return new ColorBgra((byte)v, (byte)(v >> 8), (byte)(v >> 16), line.Length == 6 ? (byte)255 : (byte)(v >> 24));
    }
}
