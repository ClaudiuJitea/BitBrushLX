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

public enum MoveHandleAction
{
    Resize,
    Skew,
    Distort,
    Perspective,
}

/// <summary>Options shared by the tool bar. Defaults follow the specified option enums where recorded.</summary>
public sealed class ToolOptions
{
    public double BrushWidth { get; set; } = 10;
    public int BrushHardness { get; set; } = 80;
    /// <summary>How much paintbrush and eraser strokes are steadied, 0 (follow the pointer exactly) to 100.</summary>
    public int BrushSmoothing { get; set; }
    public bool Antialiasing { get; set; } = true;
    /// <summary>Id of the <see cref="Tools.BrushTip"/> that paintbrush and eraser use.</summary>
    public string BrushTip { get; set; } = Tools.BrushTip.Round;
    /// <summary>Turn of the brush tip in degrees clockwise; without effect on the round one.</summary>
    public int BrushAngle { get; set; }
    /// <summary>Distance between two prints of the tip in percent of its size, or 0 for what suits the tip.</summary>
    public int BrushSpacing { get; set; }
    /// <summary>Paint every stroke of paintbrush, pencil and eraser several times, mirrored or turned about the middle of the image.</summary>
    public SymmetryMode Symmetry { get; set; }
    public int SymmetrySegments { get; set; } = 6;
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
    /// <summary>Width and height of a fixed selection: a proportion or a size in pixels, by <see cref="SelectionDrawMode"/>.</summary>
    public double SelectionRatioWidth { get; set; } = 16;
    public double SelectionRatioHeight { get; set; } = 9;
    public int SelectionFixedWidth { get; set; } = 256;
    public int SelectionFixedHeight { get; set; } = 256;
    public GradientType GradientType { get; set; } = GradientType.LinearClamped;
    public GradientRepeatType GradientRepeat { get; set; } = GradientRepeatType.NoRepeat;
    public bool GradientAlphaOnly { get; set; }
    /// <summary>Opacity of gradients, separate from the paint tools' <see cref="Opacity"/>.</summary>
    public byte GradientOpacity { get; set; } = 255;
    /// <summary>Keep the clone source at a fixed distance across strokes instead of restarting it at each one.</summary>
    public bool CloneAligned { get; set; } = true;
    /// <summary>Clone from what is visible instead of from the active layer only.</summary>
    public bool CloneSampleAllLayers { get; set; }
    /// <summary>Go back to the previous tool after a color has been picked.</summary>
    public bool PickerReturnsToPrevious { get; set; }
    public BrushFillType BrushFillType { get; set; } = BrushFillType.Solid;
    public ShapeDrawType ShapeDrawType { get; set; } = ShapeDrawType.Outline;
    public double ShapeCornerRadius { get; set; } = 10;
    public string ShapeKind { get; set; } = "Rectangle";
    public double PenWidth { get; set; } = 2;
    public string DashStyle { get; set; } = "Solid";
    /// <summary>Blend mode of shapes and lines, separate from the paint tools' <see cref="BlendMode"/>.</summary>
    public LayerBlendMode ShapeBlendMode { get; set; } = LayerBlendMode.Normal;
    /// <summary>Opacity of shapes and lines, separate from the paint tools' <see cref="Opacity"/>.</summary>
    public byte ShapeOpacity { get; set; } = 255;
    public string StartCap { get; set; } = "Flat";
    public string EndCap { get; set; } = "Flat";
    /// <summary>Size of decorative line caps (arrowheads, circle, diamond, bar), in percent of their default.</summary>
    public double CapSize { get; set; } = 100;
    public string TextContent { get; set; } = string.Empty;
    /// <summary>Put every text on a layer of its own, where it can be edited again later.</summary>
    public bool TextOwnLayer { get; set; } = true;
    public string FontFamily { get; set; } = "Sans";
    public double FontSize { get; set; } = 36;
    public bool FontBold { get; set; }
    public bool FontItalic { get; set; }
    public bool FontUnderline { get; set; }
    public string TextAlignment { get; set; } = "Left";
    public TextRenderingMode TextRendering { get; set; } = TextRenderingMode.Smooth;
    public MoveToolInterpolationMode MoveInterpolation { get; set; } = MoveToolInterpolationMode.HighQualityCubic;
    /// <summary>What dragging a handle of the Move tool does; Ctrl always distorts.</summary>
    public MoveHandleAction MoveHandles { get; set; }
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
    /// <summary>A color was sampled: the color, whether it goes to the secondary well, and whether the drag has ended.</summary>
    public Action<ColorBgra, bool, bool>? ColorPicked { get; init; }
    /// <summary>A tool added a layer or made another one active.</summary>
    public Action? LayersChanged { get; init; }
    /// <summary>What to align to at the moment, or null for nothing.</summary>
    public Func<SnapLines?>? SnapLines { get; init; }
    /// <summary>Finds a brush tip by its id; null for the round one and for ids that no longer exist.</summary>
    public Func<string, BrushTip?>? FindBrushTip { get; init; }
    public Func<TextRenderRequest, Surface>? TextRasterizer { get; init; }
    public Func<TextRenderRequest, int, TextMetrics>? TextMeasurer { get; init; }

    public Layer ActiveLayer => Document.EditTarget;
    public SelectionMask Selection => Document.Selection;

    public void InvalidateAll() => Invalidate?.Invoke(RectI.Bounds(Document.Width, Document.Height));

    /// <summary>Sample the active layer or the merged composite, matching PixelSampleMode.</summary>
    public ColorBgra Sample(int x, int y, bool allLayers)
    {
        int n = (int)Options.Sampling;
        int half = n / 2;
        double b = 0, g = 0, r = 0, a = 0;
        int count = 0;
        var plan = allLayers ? LayerPlan.Of(Document) : null;
        for (int dy = -half; dy <= half; dy++)
        {
            for (int dx = -half; dx <= half; dx++)
            {
                int sx = Math.Clamp(x + dx, 0, Document.Width - 1);
                int sy = Math.Clamp(y + dy, 0, Document.Height - 1);
                ColorBgra c;
                if (plan is not null) c = Compositor.PixelAt(plan, sx, sy, Document.Width);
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

    public ColorBgra SampleMerged(int x, int y) => Compositor.PixelAt(LayerPlan.Of(Document), x, y, Document.Width);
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

    /// <summary>The pointer, moved onto a guide or another line to align to when it is near one.</summary>
    protected static PointerInput Snapped(ToolContext context, PointerInput pointer)
    {
        if (context.SnapLines?.Invoke() is not { } lines) return pointer;
        var (x, y) = lines.Point(pointer.X, pointer.Y);
        return pointer with { X = x, Y = y };
    }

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
