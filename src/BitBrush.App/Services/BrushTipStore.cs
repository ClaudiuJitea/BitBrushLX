using BitBrush.Core;
using BitBrush.IO;
using BitBrush.Tools;

namespace BitBrush.App.Services;

/// <summary>The brush tips to choose from: those that come with the app, and the user's own, each a PNG file in one folder.</summary>
public sealed class BrushTipStore(string folder)
{
    private const string Prefix = "own:";
    private List<BrushTip>? _own;

    private List<BrushTip> Own => _own ??= Load();

    /// <summary>All tips except the round one, which is no picture.</summary>
    public IEnumerable<BrushTip> All => BrushTip.BuiltIn.Concat(Own);

    public BrushTip? Find(string id) => All.FirstOrDefault(t => t.Id == id);

    public static bool IsOwn(string id) => id.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Make a tip from a picture and keep it. Null when nothing in the picture would paint.</summary>
    public BrushTip? Add(string name, Surface picture)
    {
        name = string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : ' ')).Trim();
        if (name.Length > 40) name = name[..40].Trim();
        if (name.Length == 0) name = "Brush tip";
        string free = name;
        for (int i = 2; Own.Any(t => string.Equals(t.Name, free, StringComparison.OrdinalIgnoreCase)); i++) free = $"{name} {i}";
        if (BrushTip.FromImage(Prefix + free, free, picture) is not { } tip) return null;
        Directory.CreateDirectory(folder);
        using (var image = tip.ToSurface(ColorBgra.Black)) AtomicFile.Write(PathOf(free), stream => PngCodec.Write(stream, image));
        Own.Add(tip);
        return tip;
    }

    public void Delete(string id)
    {
        if (!IsOwn(id) || Find(id) is not { } tip) return;
        File.Delete(PathOf(tip.Name));
        Own.Remove(tip);
    }

    private string PathOf(string name) => Path.Combine(folder, name + ".png");

    private List<BrushTip> Load()
    {
        var tips = new List<BrushTip>();
        if (!Directory.Exists(folder)) return tips;
        foreach (string file in Directory.GetFiles(folder, "*.png").Order(StringComparer.CurrentCultureIgnoreCase))
        {
            try
            {
                using var stream = File.OpenRead(file);
                using var image = new PngFileType().Read(stream).Document;
                string name = Path.GetFileNameWithoutExtension(file);
                if (BrushTip.FromImage(Prefix + name, name, image.Layers[0].Surface) is { } tip) tips.Add(tip);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // Not a picture, or not readable: the other tips are still there.
            }
        }
        return tips;
    }
}
