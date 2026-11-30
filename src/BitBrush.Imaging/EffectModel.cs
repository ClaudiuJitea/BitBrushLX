using System.Collections.Concurrent;
using BitBrush.Core;

namespace BitBrush.Imaging;

public enum EffectPropertyType
{
    Int,
    Double,
    Bool,
    Enum,
    Color,
    Angle,
    Point,
    String,
}

/// <summary>
/// Typed effect property schema. Supported property kinds (Int32Property, DoubleProperty, BooleanProperty,
/// ColorProperty, EnumProperty, AngleProperty), including the AngleProperty degree convention.
/// </summary>
public sealed class EffectProperty
{
    public EffectProperty(string name, string displayName, EffectPropertyType type, object defaultValue,
        double min = 0, double max = 1, double step = 0.01, string[]? choices = null, string? units = null)
    {
        Name = name;
        DisplayName = displayName;
        Type = type;
        DefaultValue = defaultValue;
        Min = min;
        Max = max;
        Step = step;
        Choices = choices;
        Units = units;
    }

    public string Name { get; }
    public string DisplayName { get; }
    public EffectPropertyType Type { get; }
    public object DefaultValue { get; }
    public double Min { get; }
    public double Max { get; }
    public double Step { get; }
    public string[]? Choices { get; }
    public string? Units { get; }

    public static EffectProperty Int(string name, string display, int def, int min, int max, string? units = null)
        => new(name, display, EffectPropertyType.Int, def, min, max, 1, null, units);
    public static EffectProperty Double(string name, string display, double def, double min, double max, double step = 0.01, string? units = null)
        => new(name, display, EffectPropertyType.Double, def, min, max, step, null, units);
    public static EffectProperty Bool(string name, string display, bool def)
        => new(name, display, EffectPropertyType.Bool, def);
    public static EffectProperty Enum(string name, string display, int def, params string[] choices)
        => new(name, display, EffectPropertyType.Enum, def, 0, choices.Length - 1, 1, choices);
    public static EffectProperty Color(string name, string display, ColorBgra def)
        => new(name, display, EffectPropertyType.Color, def);
    public static EffectProperty Angle(string name, string display, double def, double min = -180, double max = 180)
        => new(name, display, EffectPropertyType.Angle, def, min, max, 1);
    public static EffectProperty Point(string name, string display, double x, double y)
        => new(name, display, EffectPropertyType.Point, new PointD(x, y));
    public static EffectProperty Text(string name, string display, string def = "")
        => new(name, display, EffectPropertyType.String, def);
}

public readonly record struct PointD(double X, double Y);

public sealed class EffectConfig
{
    private readonly Dictionary<string, object> _values = new(StringComparer.OrdinalIgnoreCase);

    public EffectConfig(IEnumerable<EffectProperty> properties)
    {
        foreach (var p in properties) _values[p.Name] = p.DefaultValue;
    }

    public EffectConfig(EffectConfig other)
    {
        foreach (var kv in other._values) _values[kv.Key] = kv.Value;
    }

    public object this[string name]
    {
        get => _values.TryGetValue(name, out var v) ? v : throw new KeyNotFoundException(name);
        set => _values[name] = value;
    }

    public bool TryGet(string name, out object value) => _values.TryGetValue(name, out value!);

    public int GetInt(string name) => Convert.ToInt32(this[name]);
    public double GetDouble(string name) => Convert.ToDouble(this[name]);
    public bool GetBool(string name) => Convert.ToBoolean(this[name]);
    public ColorBgra GetColor(string name) => (ColorBgra)this[name];
    public string GetString(string name) => Convert.ToString(this[name]) ?? string.Empty;
    public PointD GetPoint(string name) => (PointD)this[name];
    public T GetEnum<T>(string name) where T : struct, Enum
    {
        var v = this[name];
        return v is T t ? t : (T)Enum.ToObject(typeof(T), Convert.ToInt32(v));
    }
}

public sealed class EffectRenderRequest
{
    public required Surface Source { get; init; }
    public required Surface Destination { get; init; }
    public required EffectConfig Config { get; init; }
    public RectI Roi { get; init; }
    public CancellationToken CancellationToken { get; init; }
    public IProgress<double>? Progress { get; init; }
}

/// <summary>
/// Effect contract: one input surface, one output surface, typed config. Renders the requested ROI only,
/// reports progress and observes cancellation.
/// </summary>
public interface IEffect
{
    string Id { get; }
    string Name { get; }
    string Category { get; }
    string Description { get; }
    bool IsAdjustment { get; }
    IReadOnlyList<EffectProperty> Properties { get; }
    void Render(EffectRenderRequest request);
}

public abstract class EffectBase : IEffect
{
    private readonly List<EffectProperty> _properties = new();

    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Category { get; }
    public virtual string Description => string.Empty;
    public virtual bool IsAdjustment => false;
    public IReadOnlyList<EffectProperty> Properties => _properties;

    public abstract void Render(EffectRenderRequest request);

    protected EffectProperty Add(EffectProperty property)
    {
        _properties.Add(property);
        return property;
    }

    protected static void CopySource(EffectRenderRequest r)
    {
        if (!ReferenceEquals(r.Source, r.Destination)) r.Destination.CopyFrom(r.Source);
    }

    /// <summary>Apply a per-pixel function in parallel with cancellation and progress.</summary>
    protected static void MapPixels(EffectRenderRequest r, Func<ColorBgra, int, int, ColorBgra> map)
    {
        var roi = r.Roi.Intersect(r.Source.Bounds);
        if (roi.IsEmpty) return;
        int done = 0;
        var src = r.Source;
        var dst = r.Destination;
        int total = Math.Max(1, roi.Height);
        Parallel.For(roi.Y, roi.Bottom, new ParallelOptions { CancellationToken = r.CancellationToken }, y =>
        {
            int row = y * src.Width;
            for (int x = roi.X; x < roi.Right; x++)
            {
                dst.Pixels[row + x] = map(src.Pixels[row + x], x, y);
            }
            int d = Interlocked.Increment(ref done);
            if ((d & 7) == 0) r.Progress?.Report(d / (double)total);
        });
        r.Progress?.Report(1);
    }

    protected static void MapPixelsPremultiplied(EffectRenderRequest r, Func<double, double, double, double, int, int, (double B, double G, double R, double A)> map)
    {
        var roi = r.Roi.Intersect(r.Source.Bounds);
        if (roi.IsEmpty) return;
        int done = 0;
        var src = r.Source;
        var dst = r.Destination;
        int total = Math.Max(1, roi.Height);
        Parallel.For(roi.Y, roi.Bottom, new ParallelOptions { CancellationToken = r.CancellationToken }, y =>
        {
            int row = y * src.Width;
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = src.Pixels[row + x];
                double a = c.A / 255.0;
                var (b, g, rr, aa) = map(c.B * a, c.G * a, c.R * a, a, x, y);
                dst.Pixels[row + x] = aa <= 0
                    ? ColorBgra.Transparent
                    : ColorBgra.FromNormalized(rr / aa, g / aa, b / aa, (byte)Math.Clamp(Math.Round(aa * 255), 0, 255));
            }
            int d = Interlocked.Increment(ref done);
            if ((d & 7) == 0) r.Progress?.Report(d / (double)total);
        });
        r.Progress?.Report(1);
    }
}
