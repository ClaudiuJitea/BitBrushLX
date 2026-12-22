using BitBrush.Core;
using BitBrush.History;

namespace BitBrush.Tools;

public enum PointerButton
{
    None,
    Left,
    Right,
    Middle,
}

/// <summary>UI-agnostic pointer sample. Pressure is 0..1 (1 for mice).</summary>
public readonly record struct PointerInput(
    double X,
    double Y,
    PointerButton Button,
    bool Shift = false,
    bool Ctrl = false,
    bool Alt = false,
    double Pressure = 1.0,
    double WheelDelta = 0);

public enum PencilTip
{
    Square,
    Round,
}

/// <summary>Options shared by the tool bar. Defaults follow the specified option enums where recorded.</summary>
public sealed class ToolOptions
{
    public double BrushWidth { get; set; } = 10;
    public int BrushHardness { get; set; } = 80;
    public bool Antialiasing { get; set; } = true;
    /// <summary>Pencil size in whole pixels, separate from <see cref="BrushWidth"/>.</summary>
    public int PencilSize { get; set; } = 1;
    public PencilTip PencilTip { get; set; } = PencilTip.Square;
    /// <summary>Drop the surplus corner pixels of freehand 1 px pencil strokes.</summary>
    public bool PencilPixelPerfect { get; set; } = true;
    /// <summary>Pencil strokes that start on the drawing color paint with the other color.</summary>
    public bool PencilAutoErase { get; set; }
    public LayerBlendMode BlendMode { get; set; } = LayerBlendMode.Normal;
    public byte Opacity { get; set; } = 255;
    public int Tolerance { get; set; } = 25;
    public FloodMode FloodMode { get; set; } = FloodMode.Local;
    public PixelSampleMode Sampling { get; set; } = PixelSampleMode.PointSample;
    public ToleranceAlphaMode ToleranceAlphaMode { get; set; } = ToleranceAlphaMode.Premultiplied;
    public SelectionCombineMode SelectionMode { get; set; } = SelectionCombineMode.Replace;
    public SelectionRenderingQuality SelectionQuality { get; set; } = SelectionRenderingQuality.HighQualityAntialiased;
    public SelectionDrawMode SelectionDrawMode { get; set; } = SelectionDrawMode.Normal;
    public GradientType GradientType { get; set; } = GradientType.LinearClamped;
    public GradientRepeatType GradientRepeat { get; set; } = GradientRepeatType.NoRepeat;
    public bool GradientAlphaOnly { get; set; }
    public BrushFillType BrushFillType { get; set; } = BrushFillType.Solid;
    public ShapeDrawType ShapeDrawType { get; set; } = ShapeDrawType.Outline;
    public double ShapeCornerRadius { get; set; } = 10;
    public string ShapeKind { get; set; } = "Rectangle";
    public double PenWidth { get; set; } = 2;
    public string DashStyle { get; set; } = "Solid";
    public string StartCap { get; set; } = "Flat";
    public string EndCap { get; set; } = "Flat";
    /// <summary>Size of decorative line caps (arrowheads, circle, diamond, bar), in percent of their default.</summary>
    public double CapSize { get; set; } = 100;
    public string TextContent { get; set; } = string.Empty;
    public string FontFamily { get; set; } = "Sans";
    public double FontSize { get; set; } = 36;
    public bool FontBold { get; set; }
    public bool FontItalic { get; set; }
    public bool FontUnderline { get; set; }
    public string TextAlignment { get; set; } = "Left";
    public TextRenderingMode TextRendering { get; set; } = TextRenderingMode.Smooth;
    public MoveToolInterpolationMode MoveInterpolation { get; set; } = MoveToolInterpolationMode.HighQualityCubic;
    public RecolorToolSamplingMode RecolorSampling { get; set; } = RecolorToolSamplingMode.Once;
    public bool SampleAllLayers { get; set; } = true;
}

public readonly record struct TextRenderRequest(
    string Text,
    string FontFamily,
    double FontSize,
    bool Bold,
    bool Italic,
    bool Underline,
    string Alignment,
    TextRenderingMode Rendering,
    ColorBgra Color);

public readonly record struct TextMetrics(
    int Width,
    int Height,
    double CaretX,
    double CaretTop,
    double CaretBottom);

/// <summary>
/// Everything a tool may touch. Deliberately free of any UI framework type.
/// </summary>
public sealed class ToolContext
{
    public required Document Document { get; init; }
    public required ToolOptions Options { get; init; }
    public required HistoryStack History { get; init; }
    public ColorBgra PrimaryColor { get; set; } = ColorBgra.Black;
    public ColorBgra SecondaryColor { get; set; } = ColorBgra.White;
    public double ViewZoom { get; set; } = 1.0;
    public Action<RectI>? Invalidate { get; init; }
    public Action<string>? ReportStatus { get; init; }
    public Action<double, double, int>? RequestZoom { get; init; }
    public Action<RectI>? Changed { get; init; }
    public Func<TextRenderRequest, Surface>? TextRasterizer { get; init; }
    public Func<TextRenderRequest, int, TextMetrics>? TextMeasurer { get; init; }

    public Layer ActiveLayer => Document.ActiveLayer;
    public SelectionMask Selection => Document.Selection;

    public void InvalidateAll() => Invalidate?.Invoke(RectI.Bounds(Document.Width, Document.Height));

    /// <summary>Sample the active layer or the merged composite, matching PixelSampleMode.</summary>
    public ColorBgra Sample(int x, int y, bool allLayers)
    {
        int n = (int)Options.Sampling;
        int half = n / 2;
        double b = 0, g = 0, r = 0, a = 0;
        int count = 0;
        for (int dy = -half; dy <= half; dy++)
        {
            for (int dx = -half; dx <= half; dx++)
            {
                int sx = Math.Clamp(x + dx, 0, Document.Width - 1);
                int sy = Math.Clamp(y + dy, 0, Document.Height - 1);
                ColorBgra c;
                if (allLayers) c = SampleMerged(sx, sy);
                else c = ActiveLayer.Surface[sx, sy];
                double aa = c.A / 255.0;
                b += c.B * aa; g += c.G * aa; r += c.R * aa; a += aa;
                count++;
            }
        }
        if (count == 0 || a == 0) return ColorBgra.Transparent;
        return new ColorBgra(
            (byte)Math.Clamp((int)Math.Round(b / a), 0, 255),
            (byte)Math.Clamp((int)Math.Round(g / a), 0, 255),
            (byte)Math.Clamp((int)Math.Round(r / a), 0, 255),
            (byte)Math.Clamp((int)Math.Round(a / count * 255), 0, 255));
    }

    public ColorBgra SampleMerged(int x, int y)
    {
        var acc = ColorBgra.Transparent;
        foreach (var layer in Document.Layers)
        {
            if (!layer.Visible) continue;
            acc = BlendOps.Blend(acc, layer.Surface[x, y], layer.BlendMode, layer.Opacity);
        }
        return acc;
    }
}

/// <summary>Transacted tool lifecycle (begin, continuous edit, commit, cancel).</summary>
public interface ITool
{
    string Id { get; }
    string Name { get; }
    string Shortcut { get; }
    string HelpText { get; }
    bool IsActive { get; }

    /// <summary>
    /// True for tools that re-render their whole preview from the latest pointer position (shapes, gradient,
    /// move). The host may then drop intermediate pointer moves and deliver only the newest one per frame.
    /// Stroke tools that stamp along the path keep every sample.
    /// </summary>
    bool CoalescesMoves { get; }
    void Begin(ToolContext context, PointerInput pointer);
    void Move(ToolContext context, PointerInput pointer);
    void End(ToolContext context, PointerInput pointer);
    void Cancel(ToolContext context);
    void DrawOverlay(ToolOverlay overlay);
}

/// <summary>Optional overlay primitives produced by tools and rendered by the canvas.</summary>
public sealed class ToolOverlay
{
    public List<(double X1, double Y1, double X2, double Y2)> Lines { get; } = new();
    public List<(double X, double Y, double R)> Circles { get; } = new();
    public List<(double Cx, double Cy, double Rx, double Ry)> Ellipses { get; } = new();
    public List<(double X1, double Y1, double X2, double Y2)> Rectangles { get; } = new();
    public List<(double X, double Y)> Points { get; } = new();
    /// <summary>Outline segments drawn in the box style (dashed for text), which unlike <see cref="Lines"/> never blink with the caret.</summary>
    public List<(double X1, double Y1, double X2, double Y2)> BoxLines { get; } = new();
    public string? Hint { get; set; }

    public void Clear()
    {
        Lines.Clear(); Circles.Clear(); Ellipses.Clear(); Rectangles.Clear(); Points.Clear(); BoxLines.Clear(); Hint = null;
    }
}

public abstract class ToolBase : ITool
{
    protected ToolContext? Context;
    protected PointerInput Start;
    protected PointerInput Last;
    protected bool Active;

    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Shortcut { get; }
    public virtual string HelpText => string.Empty;
    public bool IsActive => Active;
    public virtual bool CoalescesMoves => false;

    public virtual void Begin(ToolContext context, PointerInput pointer)
    {
        Context = context;
        Start = Last = pointer;
        Active = true;
    }

    public virtual void Move(ToolContext context, PointerInput pointer)
    {
        Last = pointer;
    }

    public virtual void End(ToolContext context, PointerInput pointer)
    {
        Active = false;
    }

    public virtual void Cancel(ToolContext context) => Active = false;

    public virtual void DrawOverlay(ToolOverlay overlay) { }
}
