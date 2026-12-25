using System.Globalization;
using System.Reflection;
using BitBrush.Tools;

namespace BitBrush.App.Services;

/// <summary>Remembers the options of all tools between sessions, under the names of the <see cref="ToolOptions"/> properties.</summary>
public static class ToolOptionsStore
{
    // What a new session must not start with: the last text, and modes that make the first drag do something unexpected.
    private static readonly HashSet<string> Forgotten = new()
    {
        nameof(ToolOptions.TextContent), nameof(ToolOptions.SelectionMode), nameof(ToolOptions.SelectionDrawMode),
        nameof(ToolOptions.MoveHandles), nameof(ToolOptions.Symmetry),
    };

    private static readonly PropertyInfo[] Remembered = typeof(ToolOptions).GetProperties()
        .Where(p => p.CanWrite && !Forgotten.Contains(p.Name)).ToArray();

    public static void Save(ToolOptions options, IDictionary<string, string> store)
    {
        foreach (var property in Remembered)
            store[property.Name] = Convert.ToString(property.GetValue(options), CultureInfo.InvariantCulture) ?? "";
    }

    /// <summary>Values that are missing, or make no sense any more, leave the option at its default.</summary>
    public static void Load(ToolOptions options, IReadOnlyDictionary<string, string> store)
    {
        foreach (var property in Remembered)
        {
            if (store.TryGetValue(property.Name, out var text) && Parse(property.PropertyType, text) is { } value) property.SetValue(options, value);
        }
        var defaults = new ToolOptions();
        options.BrushWidth = Within(options.BrushWidth, 1, 1000, defaults.BrushWidth);
        options.BrushHardness = Math.Clamp(options.BrushHardness, 0, 100);
        options.BrushSmoothing = Math.Clamp(options.BrushSmoothing, 0, 100);
        options.BrushAngle = Math.Clamp(options.BrushAngle, -360, 360);
        options.BrushSpacing = Math.Clamp(options.BrushSpacing, 0, 500);
        options.SymmetrySegments = Math.Clamp(options.SymmetrySegments, 2, 32);
        options.PencilSize = Math.Clamp(options.PencilSize, 1, PencilTool.MaxSize);
        options.Tolerance = Math.Clamp(options.Tolerance, 0, 100);
        options.Opacity = Math.Max((byte)1, options.Opacity);
        options.ShapeOpacity = Math.Max((byte)1, options.ShapeOpacity);
        options.GradientOpacity = Math.Max((byte)1, options.GradientOpacity);
        options.PenWidth = Within(options.PenWidth, 0.5, 1000, defaults.PenWidth);
        options.ShapeCornerRadius = Within(options.ShapeCornerRadius, 0, 1000, defaults.ShapeCornerRadius);
        options.CapSize = Within(options.CapSize, 10, 1000, defaults.CapSize);
        options.FontSize = Within(options.FontSize, 4, 500, defaults.FontSize);
        options.SelectionRatioWidth = Within(options.SelectionRatioWidth, 0.1, 1000, defaults.SelectionRatioWidth);
        options.SelectionRatioHeight = Within(options.SelectionRatioHeight, 0.1, 1000, defaults.SelectionRatioHeight);
        options.SelectionFixedWidth = Math.Max(1, options.SelectionFixedWidth);
        options.SelectionFixedHeight = Math.Max(1, options.SelectionFixedHeight);
    }

    private static double Within(double value, double min, double max, double fallback) => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static object? Parse(Type type, string text)
    {
        if (type == typeof(string)) return text;
        if (type == typeof(bool)) return bool.TryParse(text, out bool b) ? b : null;
        if (type == typeof(int)) return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) ? i : null;
        if (type == typeof(byte)) return byte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte n) ? n : null;
        if (type == typeof(double)) return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null;
        return type.IsEnum && Enum.TryParse(type, text, out var value) && Enum.IsDefined(type, value!) ? value : null;
    }
}
