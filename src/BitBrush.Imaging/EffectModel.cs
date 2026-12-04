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
    /// <summary>A file path chosen with a Browse button. <see cref="EffectProperty.Spec"/> may hold a <see cref="EffectFileSpec"/>.</summary>
    File,
    /// <summary>A multi-stop colour gradient (<see cref="EffectGradient"/>). Spec may hold an <see cref="EffectGradientSpec"/>.</summary>
    Gradient,
    /// <summary>A set of transfer curves (<see cref="EffectCurveSet"/>). Spec must hold an <see cref="EffectCurveSetSpec"/>.</summary>
    CurveSet,
    /// <summary>A push button. The value is an int that the host increments on every click.</summary>
    Action,
    /// <summary>A document layer, shown as a live list of the open document's layer names.</summary>
    Layer,
}

/// <summary>Palette colour a property takes its initial value from when a config is created.</summary>
public enum PaletteColor
{
    None,
    Primary,
    Secondary,
}

/// <summary>
/// Application state effects may read: the current palette colours. The host keeps these up to date; effect
/// configs created by <see cref="EffectConfig"/> use them for properties declared with a <see cref="PaletteColor"/>.
/// </summary>
public static class EffectEnvironment
{
    public static ColorBgra PrimaryColor { get; set; } = ColorBgra.Black;
    public static ColorBgra SecondaryColor { get; set; } = ColorBgra.White;

    public static ColorBgra Get(PaletteColor which) => which switch
    {
        PaletteColor.Primary => PrimaryColor,
        PaletteColor.Secondary => SecondaryColor,
        _ => ColorBgra.Black,
    };
}

/// <summary>File-type filter for a <see cref="EffectPropertyType.File"/> property.</summary>
public sealed record EffectFileSpec(string Description, IReadOnlyList<string> Patterns, bool AllowClipboard = false);

public readonly record struct EffectGradientStop(double Position, ColorBgra Color);

/// <summary>Immutable multi-stop gradient. Stops are kept sorted by position (0–1).</summary>
public sealed class EffectGradient
{
    public EffectGradient(IEnumerable<EffectGradientStop> stops)
    {
        Stops = stops.OrderBy(s => s.Position).ToArray();
    }

    public IReadOnlyList<EffectGradientStop> Stops { get; }

    public EffectGradient With(IEnumerable<EffectGradientStop> stops) => new(stops);

    public static EffectGradient BlackToWhite { get; } = new(new[] { new EffectGradientStop(0, ColorBgra.Black), new EffectGradientStop(1, ColorBgra.White) });

    /// <summary>
    /// Colour at <paramref name="position"/>, as pyrochild's Gradient.GetColor computes it: the nearest stops at
    /// or below and at or above the position, mixed in linear light (sRGB gamma-correct), alpha mixed linearly.
    /// </summary>
    public ColorBgra GetColor(double position)
    {
        if (Stops.Count == 0) return ColorBgra.Transparent;
        int lo = 0, hi = Stops.Count - 1;
        for (int i = 0; i < Stops.Count; i++)
        {
            if (Stops[i].Position <= position && Stops[i].Position >= Stops[lo].Position) lo = i;
            if (Stops[i].Position >= position && Stops[i].Position <= Stops[hi].Position) hi = i;
        }
        if (Stops[lo].Position == Stops[hi].Position) return Stops[lo].Color;
        return GammaBlend(Stops[lo].Color, Stops[hi].Color, (position - Stops[lo].Position) / (Stops[hi].Position - Stops[lo].Position));
    }

    /// <summary>pyrochild's ColorBgraBlender.Blend(ca, cb, double): colour channels mixed in linear light.</summary>
    public static ColorBgra GammaBlend(ColorBgra ca, ColorBgra cb, double blend)
    {
        double inv = 1.0 - blend;
        double r = SrgbToLinear[ca.R] * inv + SrgbToLinear[cb.R] * blend;
        double g = SrgbToLinear[ca.G] * inv + SrgbToLinear[cb.G] * blend;
        double b = SrgbToLinear[ca.B] * inv + SrgbToLinear[cb.B] * blend;
        double a = ca.A * inv + cb.A * blend;
        return new ColorBgra((byte)(0.5 + 255.0 * ToSrgbClamped(b)), (byte)(0.5 + 255.0 * ToSrgbClamped(g)), (byte)(0.5 + 255.0 * ToSrgbClamped(r)), (byte)(0.5 + a));
    }

    private static readonly double[] SrgbToLinear = Enumerable.Range(0, 256).Select(i =>
    {
        double v = i / 255.0;
        return v <= 0.04045 ? v * 0.07739938080495357 : Math.Pow((v + 0.055) * 0.9478672985781991, 2.4);
    }).ToArray();

    private static double ToSrgbClamped(double linear)
    {
        if (linear < 0) return 0;
        if (linear > 1) return 1;
        return linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 5.0 / 12.0) - 0.055;
    }
}

public sealed record EffectNamedGradient(string Name, EffectGradient Gradient);

/// <summary>Presets offered by the gradient editor.</summary>
public sealed record EffectGradientSpec(IReadOnlyList<EffectNamedGradient> Presets);

public readonly record struct CurvePoint(int X, int Y);

/// <summary>
/// The state of a curves editor: which channel mode is active, how curves are drawn, the advanced-mode
/// input/output channels and one sorted point list per channel of the active mode.
/// </summary>
public sealed class EffectCurveSet
{
    public EffectCurveSet(int mode, int drawMode, int inputChannel, int outputChannel, IEnumerable<IEnumerable<CurvePoint>> curves)
    {
        Mode = mode;
        DrawMode = drawMode;
        InputChannel = inputChannel;
        OutputChannel = outputChannel;
        Curves = curves.Select(c => (IReadOnlyList<CurvePoint>)c.OrderBy(p => p.X).ToArray()).ToArray();
    }

    public int Mode { get; }
    public int DrawMode { get; }
    public int InputChannel { get; }
    public int OutputChannel { get; }
    public IReadOnlyList<IReadOnlyList<CurvePoint>> Curves { get; }

    public static IReadOnlyList<CurvePoint> Identity(int entries = 256) => new[] { new CurvePoint(0, 0), new CurvePoint(entries - 1, entries - 1) };
}

public sealed record EffectCurveChannel(string Name, ColorBgra Color);

/// <summary>One channel mode of a curves editor, e.g. RGB with three curves. Advanced modes edit one curve that maps a chosen input channel to a chosen output channel.</summary>
public sealed record EffectCurveMode(string Name, IReadOnlyList<EffectCurveChannel> Channels, bool Advanced = false);

public sealed record EffectNamedCurveSet(string Name, EffectCurveSet Curves);

/// <summary>Describes a <see cref="EffectPropertyType.CurveSet"/> editor.</summary>
public sealed record EffectCurveSetSpec(
    IReadOnlyList<EffectCurveMode> Modes,
    IReadOnlyList<string> DrawModes,
    IReadOnlyList<string> AdvancedChannels,
    IReadOnlyList<EffectNamedCurveSet> Presets,
    int Entries = 256);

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

    /// <summary>When set, a Color property starts as that palette colour, and an Int property as its alpha.</summary>
    public PaletteColor Palette { get; init; }

    /// <summary>
    /// For a Point property, what its coordinates mean: a fraction of the image (0..1, the default), a
    /// centred position (-1..1, the image centre at 0,0), or a value that is not a place on the image.
    /// The dialog offers a click-to-place picker for the first two.
    /// </summary>
    public PointSpace PointSpace { get; init; }

    /// <summary>Extra editor description for File, Gradient and CurveSet properties.</summary>
    public object? Spec { get; init; }

    /// <summary>
    /// When set, the control is enabled only while the rule holds (like Paint.NET's read-only-bound rules):
    /// for example a line colour that only matters while "Lines" is ticked. The value is still used.
    /// </summary>
    public EffectRule? EnabledWhen { get; init; }

    /// <summary>For a Color property, edit it with an inline colour wheel rather than a swatch button.</summary>
    public bool ColorWheel { get; init; }

    /// <summary>For a String property, edit it in a multi-line text box where Enter starts a new line.</summary>
    public bool Multiline { get; init; }

    /// <summary>This property, enabled only while <paramref name="property"/> has one of <paramref name="values"/>.</summary>
    public EffectProperty EnabledIf(string property, params object[] values) => new EffectProperty(this) { EnabledWhen = new EffectRule(property, values) };

    /// <summary>This property, disabled while <paramref name="property"/> has one of <paramref name="values"/>.</summary>
    public EffectProperty DisabledIf(string property, params object[] values) => new EffectProperty(this) { EnabledWhen = new EffectRule(property, values, Negate: true) };

    /// <summary>This Color property, edited with an inline colour wheel.</summary>
    public EffectProperty AsColorWheel() => new EffectProperty(this) { ColorWheel = true };

    private EffectProperty(EffectProperty other) : this(other.Name, other.DisplayName, other.Type, other.DefaultValue,
        other.Min, other.Max, other.Step, other.Choices, other.Units)
    {
        Palette = other.Palette;
        PointSpace = other.PointSpace;
        Spec = other.Spec;
        EnabledWhen = other.EnabledWhen;
        ColorWheel = other.ColorWheel;
        Multiline = other.Multiline;
    }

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
        => Point(name, display, x, y, PointSpace.Normalized);
    // A separate overload rather than an optional parameter, so plugins built against the four-argument form still load.
    public static EffectProperty Point(string name, string display, double x, double y, PointSpace space)
        => new(name, display, EffectPropertyType.Point, new PointD(x, y)) { PointSpace = space };
    public static EffectProperty Text(string name, string display, string def = "")
        => new(name, display, EffectPropertyType.String, def);
    /// <summary>Text that can span several lines; the value uses "\n" between lines.</summary>
    public static EffectProperty MultilineText(string name, string display, string def = "")
        => new(name, display, EffectPropertyType.String, def) { Multiline = true };
    /// <summary>A colour that starts as the current primary or secondary palette colour.</summary>
    public static EffectProperty PaletteColorProperty(string name, string display, PaletteColor palette)
        => new(name, display, EffectPropertyType.Color, palette == PaletteColor.Secondary ? ColorBgra.White : ColorBgra.Black) { Palette = palette };
    /// <summary>An 0–255 alpha value that starts as the alpha of the primary or secondary palette colour.</summary>
    public static EffectProperty PaletteAlpha(string name, string display, PaletteColor palette)
        => new(name, display, EffectPropertyType.Int, 255, 0, 255, 1) { Palette = palette };
    /// <summary>A 0–1 alpha fraction that starts as the alpha of the primary or secondary palette colour.</summary>
    public static EffectProperty PaletteAlphaFraction(string name, string display, PaletteColor palette)
        => new(name, display, EffectPropertyType.Double, 1.0, 0, 1, 0.01) { Palette = palette };
    public static EffectProperty File(string name, string display, EffectFileSpec spec)
        => new(name, display, EffectPropertyType.File, string.Empty) { Spec = spec };
    public static EffectProperty Gradient(string name, string display, EffectGradient def, EffectGradientSpec? spec = null)
        => new(name, display, EffectPropertyType.Gradient, def) { Spec = spec };
    public static EffectProperty CurveSet(string name, string display, EffectCurveSet def, EffectCurveSetSpec spec)
        => new(name, display, EffectPropertyType.CurveSet, def) { Spec = spec };
    /// <summary>A push button; the config value counts clicks, so an effect can re-roll on every press.</summary>
    public static EffectProperty Action(string name, string display)
        => new(name, display, EffectPropertyType.Action, 0, 0, int.MaxValue, 1);

    /// <summary>A file path with a themed Browse button and no file-type filter.</summary>
    public static EffectProperty File(string name, string display, string def = "")
        => new(name, display, EffectPropertyType.File, def);

    /// <summary>A document layer, shown as a live list of the open document's layer names.</summary>
    public static EffectProperty Layer(string name, string display, int defaultIndex = 0)
        => new(name, display, EffectPropertyType.Layer, defaultIndex, 0, 0, 1);
}

public readonly record struct PointD(double X, double Y);

/// <summary>
/// A condition on another property's value: true while it equals one of <see cref="Values"/> (or, with
/// <see cref="Negate"/>, while it equals none of them). Enum values compare by index, so pass ints.
/// </summary>
public sealed record EffectRule(string Property, IReadOnlyList<object> Values, bool Negate = false)
{
    public bool Holds(EffectConfig config)
    {
        if (!config.TryGet(Property, out var value)) return true;
        bool match = Values.Any(v => Equals(Normalize(v), Normalize(value)));
        return match != Negate;
    }

    // Ints, doubles and booleans compare by value whatever their boxed type.
    private static object Normalize(object v) => v switch
    {
        bool b => b,
        int or long or short or byte or double or float or decimal => Convert.ToDouble(v),
        _ => v,
    };
}

/// <summary>Coordinate space of a Point property; see <see cref="EffectProperty.PointSpace"/>.</summary>
public enum PointSpace
{
    /// <summary>0..1 across the image.</summary>
    Normalized,
    /// <summary>-1..1 across the image, 0,0 at its centre.</summary>
    Centered,
    /// <summary>Not a position on the image: edited as plain numbers.</summary>
    Free,
}

/// <summary>One document layer exposed to an effect: its pixels and the properties that affect compositing.</summary>
public sealed class EffectLayerSource
{
    public required string Name { get; init; }
    public required Surface Surface { get; init; }
    public bool Visible { get; init; } = true;
    public byte Opacity { get; init; } = 255;
    public LayerBlendMode BlendMode { get; init; } = LayerBlendMode.Normal;
}

/// <summary>
/// Optional document context for effects that need more than the active layer: other layers as masks,
/// the selection, a clipboard image or an image file. Effects that need the clipboard implement
/// <see cref="IClipboardAwareEffect"/> so the host reads it on the UI thread before rendering.
/// </summary>
public sealed class EffectContext
{
    public static EffectContext Empty { get; } = new();

    public IReadOnlyList<EffectLayerSource> Layers { get; init; } = Array.Empty<EffectLayerSource>();
    public int ActiveLayerIndex { get; init; } = -1;
    public SelectionMask? Selection { get; init; }
    public Surface? Clipboard { get; init; }
    public Func<string, Surface?>? LoadImage { get; init; }
}

/// <summary>Marks an effect that reads <see cref="EffectContext.Clipboard"/>.</summary>
public interface IClipboardAwareEffect
{
}

/// <summary>
/// Marks an effect that draws relative to the selection edge, such as an outline on or outside it. The host
/// still passes the selection in <see cref="EffectContext.Selection"/>, but renders the whole layer and does
/// not clip the result to the selection, so pixels outside it can change.
/// </summary>
public interface IDrawsOutsideSelection
{
}

public sealed class EffectConfig
{
    private readonly Dictionary<string, object> _values = new(StringComparer.OrdinalIgnoreCase);

    public EffectConfig(IEnumerable<EffectProperty> properties)
    {
        foreach (var p in properties) _values[p.Name] = InitialValue(p);
    }

    /// <summary>The value a new config gives <paramref name="p"/>: its default, or the palette colour it follows.</summary>
    public static object InitialValue(EffectProperty p)
    {
        if (p.Palette == PaletteColor.None) return p.DefaultValue;
        var color = EffectEnvironment.Get(p.Palette);
        return p.Type switch
        {
            EffectPropertyType.Int => (int)color.A,
            EffectPropertyType.Double => color.A / 255.0,
            _ => color,
        };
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
    public EffectGradient GetGradient(string name) => (EffectGradient)this[name];
    public EffectCurveSet GetCurveSet(string name) => (EffectCurveSet)this[name];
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
    public EffectContext Context { get; init; } = EffectContext.Empty;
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
