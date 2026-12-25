using System.Text.Json;
using BitBrush.Core;

namespace BitBrush.App.Services;

public sealed class WindowPlacement
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 820;
    public bool Maximized { get; set; }
}

/// <summary>
/// Persistent user settings. Linux paths are XDG-style; a <c>BitBrushLX.portable</c> sentinel next to the
/// executable switches to a portable layout. Recorded as a design decision (ADR-0006).
/// </summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "Dark";
    public List<string> RecentFiles { get; set; } = new();
    public List<string> Palette { get; set; } = new();
    public List<string> RecentColors { get; set; } = new();
    public Dictionary<string, string> ToolDefaults { get; set; } = new();
    public bool ShowPixelGrid { get; set; }
    public bool ShowRulers { get; set; } = true;
    public bool ShowGuides { get; set; } = true;
    public bool SnapToGuides { get; set; } = true;
    /// <summary>Align to the edges and the middle of the image as well.</summary>
    public bool SnapToImage { get; set; }
    public bool AutosaveRecovery { get; set; } = true;
    public int AutosaveSeconds { get; set; } = 60;
    public double CheckerboardBrightness { get; set; } = 0.55;
    public string Units { get; set; } = "Pixel";
    public string? LastDirectory { get; set; }
    public string DefaultResampling { get; set; } = "AdaptiveBestQuality";
    public WindowPlacement Window { get; set; } = new();
    /// <summary>Check GitHub for a newer release on startup, at most once a day.</summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Ids of plugins the user switched off in Help > Plugins.</summary>
    public List<string> DisabledPlugins { get; set; } = new();
    public DateTime? LastUpdateCheckUtc { get; set; }
    /// <summary>A release the user chose to skip; the startup check stays quiet about it (a manual check does not).</summary>
    public string? SkippedUpdateVersion { get; set; }

    /// <summary>Where a document that fits in the window rests: "TopLeft" (pinned to the corner) or "Centered".</summary>
    public string CanvasPosition { get; set; } = "TopLeft";
    // Starting values for File > New.
    public int NewImageWidth { get; set; } = 800;
    public int NewImageHeight { get; set; } = 600;
    public double NewImageDpi { get; set; } = 96;
    /// <summary>"White", "Transparent", "Primary color" or "Secondary color".</summary>
    public string NewImageBackground { get; set; } = "White";
}

public sealed class SettingsService
{
    public SettingsService()
    {
        bool portable = File.Exists(Path.Combine(AppContext.BaseDirectory, "BitBrushLX.portable"));
        ConfigDirectory = portable
            ? Path.Combine(AppContext.BaseDirectory, "config")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BitBrushLX");
        CacheDirectory = portable
            ? Path.Combine(AppContext.BaseDirectory, "cache")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BitBrushLX");
        // A portable copy keeps its plugins with it, like its settings.
        _pluginRoot = portable
            ? Path.Combine(AppContext.BaseDirectory, "config", "Plugins")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BitBrushLX");
        if (string.IsNullOrWhiteSpace(CacheDirectory)) CacheDirectory = Path.Combine(Path.GetTempPath(), "BitBrushLX");
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(CacheDirectory);
    }

    private readonly string _pluginRoot;

    public string ConfigDirectory { get; }
    public string CacheDirectory { get; }
    public string SettingsPath => Path.Combine(ConfigDirectory, "settings.json");
    public string RecoveryDirectory => Path.Combine(CacheDirectory, "recovery");
    public string HistoryDirectory => Path.Combine(CacheDirectory, "history");

    /// <summary>
    /// Delete undo data left behind by sessions that ended in a crash. Only folders this app names (a GUID) that have
    /// not been written to for a week, so a session that is still running keeps its own.
    /// </summary>
    public void DeleteOldHistory()
    {
        try
        {
            if (!Directory.Exists(HistoryDirectory)) return;
            foreach (var folder in new DirectoryInfo(HistoryDirectory).GetDirectories())
            {
                if (!Guid.TryParseExact(folder.Name, "N", out _) || folder.LinkTarget is not null) continue;
                if (DateTime.UtcNow - folder.LastWriteTimeUtc < TimeSpan.FromDays(7)) continue;
                try { folder.Delete(recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Only housekeeping; try again next time.
        }
    }
    public string PluginEffectDirectory => Path.Combine(_pluginRoot, "Effects");
    public string PluginFileTypeDirectory => Path.Combine(_pluginRoot, "FileTypes");

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch (Exception)
        {
            // Corrupt settings must not block startup; fall back to defaults.
        }
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(ConfigDirectory);
            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch (IOException)
        {
        }
    }

    public void AddRecent(string path)
    {
        var settings = App.Settings;
        settings.RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.Ordinal));
        settings.RecentFiles.Insert(0, path);
        if (settings.RecentFiles.Count > 12) settings.RecentFiles.RemoveRange(12, settings.RecentFiles.Count - 12);
        settings.LastDirectory = Path.GetDirectoryName(path);
        Save(settings);
    }
}

public static class SettingsMapper
{
    public static readonly string[] BackgroundLabels = { "White", "Transparent", "Primary color", "Secondary color" };

    public static int BackgroundIndex(string? value) => Math.Max(0, Array.FindIndex(BackgroundLabels, l => string.Equals(l, value?.Trim(), StringComparison.OrdinalIgnoreCase)));

    public static bool IsTopLeft(string? canvasPosition) => !string.Equals(canvasPosition?.Trim(), "Centered", StringComparison.OrdinalIgnoreCase);

    public static MeasurementUnit ParseUnit(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "inch" or "inches" => MeasurementUnit.Inch,
        "centimeter" or "centimeters" or "cm" => MeasurementUnit.Centimeter,
        _ => MeasurementUnit.Pixel,
    };

    public static string UnitLabel(MeasurementUnit unit) => unit switch
    {
        MeasurementUnit.Inch => "Inches",
        MeasurementUnit.Centimeter => "Centimeters",
        _ => "Pixels",
    };

    public static ResamplingAlgorithm ParseResampling(string? value) => value?.Trim() switch
    {
        "Nearest Neighbor" or "NearestNeighbor" => ResamplingAlgorithm.NearestNeighbor,
        "Bilinear" => ResamplingAlgorithm.Bilinear,
        "Bicubic" => ResamplingAlgorithm.Bicubic,
        "Bicubic (Smooth)" or "CubicSmooth" => ResamplingAlgorithm.CubicSmooth,
        "Fant" => ResamplingAlgorithm.Fant,
        "Lanczos" or "Lanczos3" => ResamplingAlgorithm.Lanczos3,
        "Supersampling" or "SuperSampling" => ResamplingAlgorithm.SuperSampling,
        "Adaptive (Fast)" or "AdaptiveFast" => ResamplingAlgorithm.AdaptiveFast,
        _ => ResamplingAlgorithm.AdaptiveBestQuality,
    };

    /// <summary>
    /// The filters worth choosing between, best first. The enum has more names than filters: supersampling is what
    /// "adaptive" does when shrinking, and the fast variants are bilinear.
    /// </summary>
    public static readonly IReadOnlyList<(string Label, ResamplingAlgorithm Algorithm)> ResamplingChoices = new[]
    {
        ("Adaptive (High Quality)", ResamplingAlgorithm.AdaptiveBestQuality),
        ("Lanczos", ResamplingAlgorithm.Lanczos3),
        ("Bicubic", ResamplingAlgorithm.Bicubic),
        ("Bicubic (Smooth)", ResamplingAlgorithm.CubicSmooth),
        ("Fant", ResamplingAlgorithm.Fant),
        ("Bilinear", ResamplingAlgorithm.Bilinear),
        ("Nearest Neighbor", ResamplingAlgorithm.NearestNeighbor),
    };

    public static int ResamplingIndex(ResamplingAlgorithm algorithm)
    {
        if (algorithm == ResamplingAlgorithm.AdaptiveFast) algorithm = ResamplingAlgorithm.Bilinear;
        for (int i = 0; i < ResamplingChoices.Count; i++)
            if (ResamplingChoices[i].Algorithm == algorithm) return i;
        return 0;
    }
}
