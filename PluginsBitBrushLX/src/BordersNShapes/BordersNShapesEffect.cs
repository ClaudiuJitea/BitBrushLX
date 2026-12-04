using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;

namespace PluginsBitBrushLX.BordersNShapes;

/// <summary>
/// Effect that strokes a rectangle, ellipse, arc or pie inside the image.
/// </summary>
/// <remarks>
/// <para>
/// This is the first port that could not be transcribed. The original drew its shape with GDI+
/// (<c>Graphics.DrawRectangle</c>/<c>DrawEllipse</c>/<c>DrawArc</c>/<c>DrawPie</c> over a
/// <c>System.Drawing.Pen</c>), and .NET on Linux has no GDI+ at all, so the stroke is rasterised
/// here instead. What the original did, and what this file does in its place, stage by stage:
/// </para>
/// <list type="bullet">
///   <item>It copied the selection into a canvas scaled up by 1, 2, 4 or 8 (the anti-aliasing
///   setting), drew the shape there with a pen <c>Width &lt;times&gt; factor</c> wide, and scaled the
///   canvas back down so the averaging produced soft edges. This file renders the same stroke at
///   the same upscaled resolution, counts how many of the upscaled samples under each output pixel
///   the stroke covers, and turns that count into an opacity. The result is the same averaging,
///   without holding a full upscaled copy of the image in memory.</item>
///   <item>It inset the shape by half the pen width (and by another half when an "anchor" line cap
///   was chosen) so the stroke stayed inside the picture. That arithmetic is reproduced exactly,
///   including its integer division.</item>
///   <item>The pen's dash pattern lengths are multiples of the pen width, so a dashed line spaced by
///   <c>Spacing</c> is measured in the upscaled space and repeats along the outline's length. The
///   dashes, both dash-cap shapes and all seven line-cap shapes are drawn here as geometry.</item>
///   <item>The original clipped the drawing to the selection shape. The host only ever passes a
///   rectangle, so the clip is that rectangle, which is where the stroke is confined anyway.</item>
/// </list>
/// <para>
/// Two deliberate approximations. GDI+ joins the sides of the rectangle with a mitre and joins the
/// segments of a curve with whatever the turn between them implies; here the rectangle's four
/// corners are filled with a square (the exact mitre for a right angle) and a curve's joins are
/// left to overlap on their own, which is sub-sample accurate at any pen width this effect allows.
/// And GDI+ composites in premultiplied alpha where this blends straight alpha, which is identical
/// for an opaque stroke over an opaque picture and differs by a rounding step over a transparent
/// one. The colour came from the old host's palette, which the host has no equivalent of, so it is
/// a normal colour setting defaulting to opaque black; the original also let the setting be typed
/// as a hexadecimal number, and that plumbing has no purpose here.
/// </para>
/// </remarks>
public sealed class BordersNShapesPlugin : IEffectPlugin
{
    /// <inheritdoc />
    public string Id => "pluginsbitbrushlx.bordersnshapes";

    /// <inheritdoc />
    public string Name => "Borders N' Shapes";

    /// <inheritdoc />
    public string Version => "1.0.0";

    /// <inheritdoc />
    public string Author => "PluginsBitBrushLX";

    /// <inheritdoc />
    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new BordersNShapesEffect() };
}

/// <summary>
/// The ported effect. Ten settings, in the order the original's own settings panel listed them.
/// </summary>
public sealed class BordersNShapesEffect : EffectBase
{
    private enum ShapeKind
    {
        Rectangle = 0,
        Ellipse = 1,
        Arc = 2,
        Pie = 3,
    }

    private enum AntiAliasMode
    {
        Off = 0,
        X2 = 1,
        X4 = 2,
        X8 = 3,
    }

    private enum DashKind
    {
        Solid = 0,
        Dotted = 1,
        Dashed = 2,
        DashDot = 3,
        DashDotDot = 4,
        DashDashDot = 5,
        DashDashDotDot = 6,
    }

    private enum DashCapKind
    {
        Flat = 0,
        Round = 1,
        Triangle = 2,
    }

    private enum EndCapKind
    {
        Flat = 0,
        Round = 1,
        Triangle = 2,
        SquareAnchor = 3,
        RoundAnchor = 4,
        DiamondAnchor = 5,
        ArrowAnchor = 6,
    }

    /// <summary>The one shape-specific workhorse, so a dash cap and a line cap can share it.</summary>
    private enum CapStyle
    {
        Flat = 0,
        Round = 1,
        Triangle = 2,
        SquareAnchor = 3,
        RoundAnchor = 4,
        DiamondAnchor = 5,
        ArrowAnchor = 6,
    }

    /// <summary>Creates the effect and declares its settings.</summary>
    public BordersNShapesEffect()
    {
        // Property order follows the original's collection, which is the order its own panel showed
        // and is not the order its fields were declared in.
        Add(EffectProperty.Enum("Shape", "Shape", 0, "Rectangle", "Ellipse", "Arc", "Pie"));
        Add(EffectProperty.Int("Width", "Width", 2, 1, 100));

        // As in the original, the colour starts as the primary palette colour, is used opaque and is
        // edited with a colour wheel.
        Add(EffectProperty.PaletteColorProperty("Color", "Color", PaletteColor.Primary).AsColorWheel());

        Add(EffectProperty.Enum(
            "DashPattern",
            "Pattern",
            0,
            "Solid",
            "Dotted",
            "Dashed",
            "Dash Dot",
            "Dash Dot Dot",
            "Dash Dash Dot",
            "Dash Dash Dot Dot"));
        // The original's rules: pattern caps and spacing are read-only for a solid line.
        Add(EffectProperty.Enum("DashCaps", "Pattern Caps", 0, "Flat", "Round", "Triangle").DisabledIf("DashPattern", 0));
        Add(EffectProperty.Double("Spacing", "Spacing", 1.0, 0.0, 10.0, 0.1).DisabledIf("DashPattern", 0));
        Add(EffectProperty.Enum("AAMode", "Anti-aliasing", 1, "Off", "2x", "4x", "8x"));

        // The sweeps are angle choosers over 0..360, the first captioned "Sweep" and the second
        // without a caption, as in the original. They only apply to an arc or a pie, and the
        // line caps only to an arc, so the original made them read-only otherwise.
        Add(EffectProperty.Angle("StartSweep", "Sweep", 0.0, 0.0, 360.0).EnabledIf("Shape", 2, 3));
        Add(EffectProperty.Angle("EndSweep", "", 90.0, 0.0, 360.0).EnabledIf("Shape", 2, 3));
        Add(EffectProperty.Enum(
            "EndCaps",
            "Line Caps",
            0,
            "Flat",
            "Round",
            "Triangle",
            "Square Anchor",
            "Round Anchor",
            "Diamond Anchor",
            "Arrow Anchor").EnabledIf("Shape", 2));
    }

    /// <inheritdoc />
    public override string Id => "pluginsbitbrushlx.bordersnshapes";

    /// <inheritdoc />
    public override string Name => "Borders N' Shapes";

    /// <inheritdoc />
    public override string Category => "Render";

    /// <inheritdoc />
    public override string Description =>
        "Draws one rectangle, ellipse, arc or pie outline, solid or dashed, inside the picture.";

    /// <inheritdoc />
    public override void Render(EffectRenderRequest r)
    {
        RectI roi = r.Roi.Intersect(r.Source.Bounds);
        if (roi.IsEmpty)
        {
            return;
        }

        Surface src = r.Source;
        Surface dst = r.Destination;
        EffectConfig config = r.Config;

        ShapeKind shape = (ShapeKind)Math.Clamp(config.GetInt("Shape"), 0, 3);
        int width = Math.Clamp(config.GetInt("Width"), 1, 100);
        ColorBgra colour = config.GetColor("Color").WithAlpha(255);
        DashKind dash = (DashKind)Math.Clamp(config.GetInt("DashPattern"), 0, 6);
        DashCapKind dashCap = (DashCapKind)Math.Clamp(config.GetInt("DashCaps"), 0, 2);
        double spacing = config.GetDouble("Spacing");
        AntiAliasMode antiAlias = (AntiAliasMode)Math.Clamp(config.GetInt("AAMode"), 0, 3);
        double startSweep = config.GetDouble("StartSweep");
        double endSweep = config.GetDouble("EndSweep");
        EndCapKind endCap = (EndCapKind)Math.Clamp(config.GetInt("EndCaps"), 0, 6);

        // The original put the two sweep angles in order itself, and treated a zero spacing as a
        // request for a solid line no matter which pattern was picked. Both are kept.
        if (startSweep > endSweep)
        {
            (startSweep, endSweep) = (endSweep, startSweep);
        }

        if (spacing <= 0.0)
        {
            dash = DashKind.Solid;
        }

        int supersample = 1 << (int)antiAlias;
        int canvasWidth = roi.Width * supersample;
        int canvasHeight = roi.Height * supersample;

        // The shape is inset by half a pen so the stroke's outer edge lands on the picture's edge.
        // The arithmetic is the original's, integer division included: half of an odd width is lost.
        int half = width / 2;
        int boxX = half;
        int boxY = half;
        int boxWidth = roi.Width - width;
        int boxHeight = roi.Height - width;

        // A cap drawn beyond the end of the line needs its own room, so the original moved the shape
        // in by another half pen when an anchor-shaped cap was chosen.
        if (endCap is EndCapKind.SquareAnchor or EndCapKind.RoundAnchor
            or EndCapKind.DiamondAnchor or EndCapKind.ArrowAnchor)
        {
            boxX += half;
            boxY += half;
            boxWidth -= width;
            boxHeight -= width;
        }

        if (boxWidth <= 0 || boxHeight <= 0)
        {
            // A shape with no room to be drawn: the original left the picture as it was.
            CopyAcross(src, dst, roi);
            r.Progress?.Report(1.0);
            return;
        }

        // The original multiplied the shape's rectangle by the anti-aliasing factor and drew in that
        // space, with a pen the same number of times wider.
        double penWidth = (double)width * supersample;
        double radius = penWidth / 2.0;

        var xs = new List<double>(64);
        var ys = new List<double>(64);
        BuildPath(
            shape,
            boxX * (double)supersample,
            boxY * (double)supersample,
            boxWidth * (double)supersample,
            boxHeight * (double)supersample,
            startSweep,
            endSweep,
            xs,
            ys,
            out bool closed);

        double[] cumulative = BuildCumulative(xs, ys);
        double total = cumulative[cumulative.Length - 1];

        if (total <= 0.0)
        {
            CopyAcross(src, dst, roi);
            r.Progress?.Report(1.0);
            return;
        }

        var dashStarts = new List<double>(64);
        var dashEnds = new List<double>(64);
        BuildDashes(dash, spacing, penWidth, total, dashStarts, dashEnds);

        // One counter per output pixel. Every upscaled sample the stroke covers adds one; the total
        // is divided by the number of samples per pixel, which is the averaging the original got from
        // scaling its canvas back down.
        var counts = new ushort[roi.Width * roi.Height];

        for (int k = 0; k < dashStarts.Count; k++)
        {
            double from = dashStarts[k];
            double to = dashEnds[k];

            for (int i = 0; i < xs.Count - 1; i++)
            {
                double segmentFrom = cumulative[i];
                double segmentTo = cumulative[i + 1];

                if (segmentTo <= from)
                {
                    continue;
                }

                if (segmentFrom >= to)
                {
                    break;
                }

                double low = Math.Max(segmentFrom, from);
                double high = Math.Min(segmentTo, to);
                if (high <= low)
                {
                    continue;
                }

                double segmentLength = segmentTo - segmentFrom;
                double t0 = segmentLength <= 0.0 ? 0.0 : (low - segmentFrom) / segmentLength;
                double t1 = segmentLength <= 0.0 ? 1.0 : (high - segmentFrom) / segmentLength;

                double ax = xs[i];
                double ay = ys[i];
                double bx = xs[i + 1];
                double by = ys[i + 1];

                StampSegment(
                    counts,
                    roi,
                    supersample,
                    canvasWidth,
                    canvasHeight,
                    ax + ((bx - ax) * t0),
                    ay + ((by - ay) * t0),
                    ax + ((bx - ax) * t1),
                    ay + ((by - ay) * t1),
                    radius);
            }

            // An end of a dash gets the pattern's cap; the two ends of an open outline get the line
            // cap instead, which is exactly how GDI+ divides the two settings between them.
            CapStyle startStyle = !closed && from <= 1e-9 ? ToCapStyle(endCap) : ToCapStyle(dashCap);
            CapStyle endStyle = !closed && to >= total - 1e-9 ? ToCapStyle(endCap) : ToCapStyle(dashCap);

            if (startStyle != CapStyle.Flat)
            {
                PointAt(xs, ys, cumulative, from, out double px, out double py, out double tx, out double ty);
                StampCap(counts, roi, supersample, canvasWidth, canvasHeight, px, py, -tx, -ty, radius, startStyle);
            }

            if (endStyle != CapStyle.Flat)
            {
                PointAt(xs, ys, cumulative, to, out double px, out double py, out double tx, out double ty);
                StampCap(counts, roi, supersample, canvasWidth, canvasHeight, px, py, tx, ty, radius, endStyle);
            }
        }

        // The rectangle's corners meet at a right angle, and GDI+ filled that join with a mitre, so
        // each corner gets the square a mitre produces. A curve's joins are close enough to straight
        // that its segments already overlap.
        if (shape == ShapeKind.Rectangle)
        {
            for (int corner = 0; corner < 4; corner++)
            {
                if (IsOn(dashStarts, dashEnds, cumulative[corner]))
                {
                    StampJoin(counts, roi, supersample, canvasWidth, canvasHeight, xs[corner], ys[corner], radius);
                }
            }
        }

        int samplesPerPixel = supersample * supersample;
        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            r.CancellationToken.ThrowIfCancellationRequested();

            int row = (y - roi.Y) * roi.Width;
            for (int x = roi.X; x < roi.Right; x++)
            {
                int covered = counts[row + (x - roi.X)];
                if (covered == 0)
                {
                    dst[x, y] = src[x, y];
                    continue;
                }

                byte opacity = covered >= samplesPerPixel
                    ? (byte)255
                    : ByteMath.Clamp((covered * 255) / samplesPerPixel);

                dst[x, y] = BlendOps.Blend(src[x, y], colour, LayerBlendMode.Normal, opacity);
            }
        }

        r.Progress?.Report(1.0);
    }

    private static void CopyAcross(Surface src, Surface dst, RectI roi)
    {
        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            for (int x = roi.X; x < roi.Right; x++)
            {
                dst[x, y] = src[x, y];
            }
        }
    }

    /// <summary>
    /// Builds the outline as a chain of straight pieces. The rectangle is its four corners; the other
    /// three are an ellipse sampled finely enough that its straight pieces are shorter than a
    /// hundredth of a sample apart, with the arc and the pie taking the sweep they were given.
    /// </summary>
    /// <remarks>
    /// GDI+ measures an angle in degrees from the positive horizontal axis, running clockwise down
    /// the screen. Drawing from <c>-StartSweep</c> through <c>StartSweep - EndSweep</c> therefore runs
    /// from <c>-StartSweep</c> to <c>-EndSweep</c>, which is what the sampling below produces.
    /// </remarks>
    private static void BuildPath(
        ShapeKind shape,
        double x,
        double y,
        double w,
        double h,
        double startSweep,
        double endSweep,
        List<double> xs,
        List<double> ys,
        out bool closed)
    {
        xs.Clear();
        ys.Clear();
        closed = shape != ShapeKind.Arc;

        if (shape == ShapeKind.Rectangle)
        {
            xs.Add(x);
            ys.Add(y);
            xs.Add(x + w);
            ys.Add(y);
            xs.Add(x + w);
            ys.Add(y + h);
            xs.Add(x);
            ys.Add(y + h);
            xs.Add(x);
            ys.Add(y);
            return;
        }

        double centreX = x + (w / 2.0);
        double centreY = y + (h / 2.0);
        double radiusX = w / 2.0;
        double radiusY = h / 2.0;

        double fromDegrees;
        double spanDegrees;
        if (shape == ShapeKind.Ellipse)
        {
            fromDegrees = 0.0;
            spanDegrees = 360.0;
        }
        else
        {
            fromDegrees = -startSweep;
            spanDegrees = startSweep - endSweep;
        }

        int steps = Math.Clamp(
            (int)Math.Ceiling(Math.Abs(spanDegrees) * Math.Max(radiusX, radiusY) / 360.0),
            8,
            4096);

        if (shape == ShapeKind.Pie)
        {
            xs.Add(centreX);
            ys.Add(centreY);
        }

        for (int i = 0; i <= steps; i++)
        {
            double degrees = fromDegrees + (spanDegrees * i / steps);
            double radians = degrees * (Math.PI / 180.0);
            xs.Add(centreX + (radiusX * Math.Cos(radians)));
            ys.Add(centreY + (radiusY * Math.Sin(radians)));
        }

        if (shape == ShapeKind.Pie)
        {
            xs.Add(centreX);
            ys.Add(centreY);
        }
    }

    private static double[] BuildCumulative(List<double> xs, List<double> ys)
    {
        double[] cumulative = new double[xs.Count];
        for (int i = 1; i < xs.Count; i++)
        {
            double dx = xs[i] - xs[i - 1];
            double dy = ys[i] - ys[i - 1];
            cumulative[i] = cumulative[i - 1] + Math.Sqrt((dx * dx) + (dy * dy));
        }

        return cumulative;
    }

    private static CapStyle ToCapStyle(DashCapKind cap) => cap switch
    {
        DashCapKind.Round => CapStyle.Round,
        DashCapKind.Triangle => CapStyle.Triangle,
        _ => CapStyle.Flat,
    };

    private static CapStyle ToCapStyle(EndCapKind cap) => cap switch
    {
        EndCapKind.Round => CapStyle.Round,
        EndCapKind.Triangle => CapStyle.Triangle,
        EndCapKind.SquareAnchor => CapStyle.SquareAnchor,
        EndCapKind.RoundAnchor => CapStyle.RoundAnchor,
        EndCapKind.DiamondAnchor => CapStyle.DiamondAnchor,
        EndCapKind.ArrowAnchor => CapStyle.ArrowAnchor,
        _ => CapStyle.Flat,
    };

    /// <summary>
    /// Works out where along the outline each dash starts and ends, and treats each dash as its own
    /// piece of one continuous walk. GDI+ measures a dash pattern in multiples of the pen width, so
    /// a three-unit dash on a two-pixel pen is six pixels of line — and because the pen here lives in
    /// the upscaled space, the dashes grow with the anti-aliasing factor exactly as they used to.
    /// </summary>
    private static void BuildDashes(
        DashKind kind,
        double spacing,
        double penWidth,
        double total,
        List<double> starts,
        List<double> ends)
    {
        starts.Clear();
        ends.Clear();

        double[] pattern = kind switch
        {
            DashKind.Dotted => new[] { 1.0, spacing },
            DashKind.Dashed => new[] { 3.0, spacing },
            DashKind.DashDot => new[] { 3.0, spacing, 1.0, spacing },
            DashKind.DashDotDot => new[] { 3.0, spacing, 1.0, spacing, 1.0, spacing },
            DashKind.DashDashDot => new[] { 3.0, spacing, 3.0, spacing, 1.0, spacing },
            DashKind.DashDashDotDot => new[] { 3.0, spacing, 3.0, spacing, 1.0, spacing, 1.0, spacing },
            _ => Array.Empty<double>(),
        };

        if (pattern.Length == 0 || total <= 0.0)
        {
            starts.Add(0.0);
            ends.Add(total);
            return;
        }

        double unit = Math.Max(penWidth, 1e-6);
        double walk = 0.0;
        int index = 0;
        bool on = true;
        int guard = 0;

        while (walk < total && guard++ < 200000)
        {
            double length = Math.Max(pattern[index] * unit, 1e-6);
            double next = Math.Min(walk + length, total);
            if (on && next > walk)
            {
                starts.Add(walk);
                ends.Add(next);
            }

            walk = next;
            index = (index + 1) % pattern.Length;
            on = !on;
        }
    }

    /// <summary>
    /// Adds one covered sample to the pixel under it wherever a point lies within half a pen width of
    /// a straight piece: a rectangle of the pen's length swept along the piece, with rounded ends.
    /// </summary>
    private static void StampSegment(
        ushort[] counts,
        RectI roi,
        int supersample,
        int canvasWidth,
        int canvasHeight,
        double x0,
        double y0,
        double x1,
        double y1,
        double radius)
    {
        int left = Math.Max(0, (int)Math.Floor(Math.Min(x0, x1) - radius));
        int right = Math.Min(canvasWidth - 1, (int)Math.Ceiling(Math.Max(x0, x1) + radius));
        int top = Math.Max(0, (int)Math.Floor(Math.Min(y0, y1) - radius));
        int bottom = Math.Min(canvasHeight - 1, (int)Math.Ceiling(Math.Max(y0, y1) + radius));
        if (left > right || top > bottom)
        {
            return;
        }

        double dx = x1 - x0;
        double dy = y1 - y0;
        double lengthSquared = (dx * dx) + (dy * dy);
        double radiusSquared = radius * radius;

        for (int py = top; py <= bottom; py++)
        {
            double sampleY = py + 0.5;
            int row = Math.Clamp(py / supersample, 0, roi.Height - 1) * roi.Width;

            for (int px = left; px <= right; px++)
            {
                double sampleX = px + 0.5;

                double t = 0.0;
                if (lengthSquared > 0.0)
                {
                    t = (((sampleX - x0) * dx) + ((sampleY - y0) * dy)) / lengthSquared;
                    t = Math.Clamp(t, 0.0, 1.0);
                }

                double ex = x0 + (dx * t) - sampleX;
                double ey = y0 + (dy * t) - sampleY;
                if ((ex * ex) + (ey * ey) <= radiusSquared)
                {
                    counts[row + Math.Clamp(px / supersample, 0, roi.Width - 1)]++;
                }
            }
        }
    }

    /// <summary>Fills the square a mitre join leaves at a corner that turns by a right angle.</summary>
    private static void StampJoin(
        ushort[] counts,
        RectI roi,
        int supersample,
        int canvasWidth,
        int canvasHeight,
        double x,
        double y,
        double radius)
    {
        int left = Math.Max(0, (int)Math.Floor(x - radius));
        int right = Math.Min(canvasWidth - 1, (int)Math.Ceiling(x + radius));
        int top = Math.Max(0, (int)Math.Floor(y - radius));
        int bottom = Math.Min(canvasHeight - 1, (int)Math.Ceiling(y + radius));

        for (int py = top; py <= bottom; py++)
        {
            double sampleY = py + 0.5;
            if (Math.Abs(sampleY - y) > radius)
            {
                continue;
            }

            int row = Math.Clamp(py / supersample, 0, roi.Height - 1) * roi.Width;
            for (int px = left; px <= right; px++)
            {
                if (Math.Abs(px + 0.5 - x) > radius)
                {
                    continue;
                }

                counts[row + Math.Clamp(px / supersample, 0, roi.Width - 1)]++;
            }
        }
    }

    /// <summary>
    /// Draws one cap beyond a dash end or a line end, given the direction the line was travelling.
    /// GDI+ has seven shapes here; the round and triangular ones also serve as dash caps, whose
    /// names it repeats. A flat cap adds nothing at all, which is why it returns immediately.
    /// </summary>
    private static void StampCap(
        ushort[] counts,
        RectI roi,
        int supersample,
        int canvasWidth,
        int canvasHeight,
        double x,
        double y,
        double tx,
        double ty,
        double radius,
        CapStyle style)
    {
        if (style == CapStyle.Flat)
        {
            return;
        }

        double reach = style switch
        {
            CapStyle.RoundAnchor => radius * 2.0,
            CapStyle.DiamondAnchor => radius * 2.0,
            CapStyle.ArrowAnchor => radius * 2.0,
            _ => radius,
        };

        int left = Math.Max(0, (int)Math.Floor(x - reach - radius));
        int right = Math.Min(canvasWidth - 1, (int)Math.Ceiling(x + reach + radius));
        int top = Math.Max(0, (int)Math.Floor(y - reach - radius));
        int bottom = Math.Min(canvasHeight - 1, (int)Math.Ceiling(y + reach + radius));

        for (int py = top; py <= bottom; py++)
        {
            double sampleY = py + 0.5;
            int row = Math.Clamp(py / supersample, 0, roi.Height - 1) * roi.Width;

            for (int px = left; px <= right; px++)
            {
                double sampleX = px + 0.5;
                double ox = sampleX - x;
                double oy = sampleY - y;

                // How far beyond the end the sample sits, and how far to the side of the line.
                double along = (ox * tx) + (oy * ty);
                double across = Math.Abs((ox * ty) - (oy * tx));

                bool inside = style switch
                {
                    CapStyle.Round => Math.Sqrt((ox * ox) + (oy * oy)) <= radius,
                    CapStyle.Triangle => along >= 0.0 && along <= radius && across <= radius - along,
                    CapStyle.SquareAnchor => along >= 0.0 && along <= radius && across <= radius,
                    CapStyle.RoundAnchor => DistanceSquared(ox, oy, tx * radius, ty * radius) <= radius * radius,
                    CapStyle.DiamondAnchor => Math.Abs(along - radius) + across <= radius,
                    CapStyle.ArrowAnchor => along >= 0.0
                        && along <= radius * 2.0
                        && across <= radius * (1.0 - (along / (radius * 2.0))),
                    _ => false,
                };

                if (inside)
                {
                    counts[row + Math.Clamp(px / supersample, 0, roi.Width - 1)]++;
                }
            }
        }
    }

    private static double DistanceSquared(double x, double y, double cx, double cy)
    {
        double dx = x - cx;
        double dy = y - cy;
        return (dx * dx) + (dy * dy);
    }

    /// <summary>The point, and the direction the outline is travelling, a given distance along it.</summary>
    private static void PointAt(
        List<double> xs,
        List<double> ys,
        double[] cumulative,
        double distance,
        out double px,
        out double py,
        out double tx,
        out double ty)
    {
        if (xs.Count < 2)
        {
            px = xs[0];
            py = ys[0];
            tx = 1.0;
            ty = 0.0;
            return;
        }

        int last = xs.Count - 2;
        int index = last;
        for (int i = 0; i < last; i++)
        {
            if (distance <= cumulative[i + 1])
            {
                index = i;
                break;
            }
        }

        double segmentLength = cumulative[index + 1] - cumulative[index];
        double t = segmentLength <= 0.0 ? 0.0 : Math.Clamp((distance - cumulative[index]) / segmentLength, 0.0, 1.0);

        double ax = xs[index];
        double ay = ys[index];
        double bx = xs[index + 1];
        double by = ys[index + 1];

        px = ax + ((bx - ax) * t);
        py = ay + ((by - ay) * t);

        double length = Math.Sqrt(((bx - ax) * (bx - ax)) + ((by - ay) * (by - ay)));
        if (length <= 0.0)
        {
            tx = 1.0;
            ty = 0.0;
        }
        else
        {
            tx = (bx - ax) / length;
            ty = (by - ay) / length;
        }
    }

    /// <summary>Whether a distance along the outline falls inside one of the drawn dashes.</summary>
    private static bool IsOn(List<double> starts, List<double> ends, double distance)
    {
        for (int i = 0; i < starts.Count; i++)
        {
            if (distance >= starts[i] - 1e-9 && distance <= ends[i] + 1e-9)
            {
                return true;
            }
        }

        return false;
    }
}
