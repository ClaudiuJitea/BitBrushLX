// Random Shape Fill (port) — BitBrushLX plugin
//
// Original: "RandomShapeFill.dll" by pyrochild (a Paint.NET effect), reverse-engineered
// from the shipped Windows binary with ilspycmd.
//
// What the original does: it scatters a chosen number of small shapes (circles, squares,
// stars, hearts, a yin-yang symbol and so on) over the picture. Each shape gets a random
// colour picked in one of nine colour schemes (RGB, HSL, HSV, CMYK, greys, the two
// Paint.NET colour swatches, either of those two, or none), a random opacity, a random
// size and a random position, plus a random rotation unless "Keep Straight" is ticked.
// One number, the seed, makes the whole scatter repeatable.
//
// What the port does instead: the shapes are drawn by a small rasteriser written into this
// file (the code that decides pixel by pixel what colour to paint) because the original
// used Windows-only drawing routines. Every shape is turned into a list of straight-edged
// outlines, rotated, then filled and outlined with the same arithmetic the original used.
// The order in which the original asked for its random numbers is reproduced exactly,
// because that order is what the seed actually controls - change it by one and every
// later shape comes out different. The fifteen settings and their defaults are the
// original's own, in the original's own order.
//
// Deviations from the original (all deliberate):
//  * Deviation: GDI+ drawing is replaced by a scanline rasteriser in this file. The
//    original used System.Drawing (Graphics, SolidBrush, Pen, GraphicsPath, Region),
//    none of which exists on Linux and none of which this app's plugins may use.
//  * Deviation: rotation is applied to the shape's corner points before filling,
//    instead of being applied as a transform on the drawing surface. The result is
//    the same shape in the same place; it only avoids taking a sine and cosine for
//    every sampled pixel.
//  * Deviation: every arc and ellipse (Circles, Pies, Hearts, YinAndYang) is flattened
//    into short straight segments, a few degrees each. At ordinary sizes the difference
//    is under a pixel; very large shapes may show a faint facet.
//  * Deviation: anti-aliasing is approximated. The original asked GDI+ for full
//    anti-aliasing, which averages a 4x4 grid of samples per pixel with gamma
//    correction. The port averages 4 vertical sub-samples and computes the horizontal
//    coverage exactly, which is close but not identical, and the outline thickness is
//    measured as a distance from the shape's edge.
//  * Deviation: GDI+ fills a polygon by the "alternate" rule unless told otherwise,
//    which means a self-crossing shape gets a hole in the middle. That behaviour is
//    reproduced here, so SquareConfetti and TriangleConfetti can look like a bow tie
//    at large random offsets exactly as they did originally. StarsOfDavid is the one
//    shape that asked for the other rule ("winding"), and it keeps it.
//  * Deviation: the original clipped drawing to the selection's exact outline. The port
//    clips to the selection's bounding rectangle, which is all the host supplies.
//  * Deviation: colours are blended with ordinary source-over alpha and rounded to the
//    nearest byte. GDI+ blends premultiplied alpha, so a half-transparent shape over a
//    mid-tone background can differ by one step of a colour channel.
//  * Deviation: the original's colour maths truncates when turning a fraction into a
//    byte ((int) cast); the port keeps that truncation in FromHsl and ClampToByte, but
//    the final alpha blend rounds, because the host's own blending rounds.
//  * Deviation: the original mixed the user's seed with the current clock
//    (instanceSeed = DateTime.Now.Ticks), so its seed was never truly repeatable. The
//    port uses the seed verbatim, which is what the original intended.
//  * Deviation: the original kept its Minimum/Maximum pairs from crossing (four
//    "soft mutually bound" rules) and greyed out Outline Width when the outline colour
//    was None. The host has no such rules, so the four are dropped and a crossed pair
//    is swapped when drawing instead - nothing a user can type can stall or crash it.
//  * Deviation: "Fill" and "Outline" were derived booleans in the original, recomputed
//    once per render. The port does the same, as plain locals.
//  * Deviation: HSV to RGB was a Paint.NET library call, which the port cannot make.
//    It is re-implemented with the standard formula and truncates like the original.
//  * Deviation: the original had a "case else: throw" in two switches and an empty
//    "catch" around the whole render. Neither could ever run (the one value that would
//    reach them is remapped first), so neither is reproduced; an unknown setting falls
//    back to a sensible shape or colour scheme instead.
//  * Deviation: cancellation is checked once per shape, so a large count can be
//    stopped. The original had no cancellation at all (its "timeout" constant was
//    never read).
//  * Deviation: at extreme settings (1000 shapes of 500 pixels with a wide outline)
//    the port is slower than the original was, because the outline is measured by
//    distance to each edge rather than stroked by GDI+.

using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;

namespace BitBrush.Plugins.Ports.RandomShapeFill;

public sealed class RandomShapeFillPlugin : IEffectPlugin
{
    public string Id => "ports.randomshapefill";
    public string Name => "Random Shape Fill";
    public string Version => "1.1.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new RandomShapeFillEffect() };
}

public sealed class RandomShapeFillEffect : EffectBase
{
    // The original's own shape list, in the original's declaration order. The numbers
    // matter: index 1 is what the "all shapes" pick returns first, index 4 is the
    // pseudo-shape that gets replaced by 2 or 3, and so on.
    private enum ShapeNames
    {
        All,
        Circles,
        SquareConfetti,
        TriangleConfetti,
        Confetti,
        FourPointStars,
        FivePointStars,
        SixPointStars,
        Stars,
        StarsOfDavid,
        Crosses,
        YinAndYang,
        Hearts,
        Pies,
        Triangles,
        Squares,
        Pentagons,
        Hexagons,
        Octagons,
        Polygons,
        PlusSigns,
    }

    // Likewise in declaration order, which is also the order they are offered in.
    private enum ColorMode
    {
        Rgb,
        Hsl,
        Cmyk,
        Hsv,
        Grayscale,
        Primary,
        Secondary,
        PrimaryAndSecondary,
        None,
    }

    private static readonly string[] ShapeChoices =
    {
        "All", "Circles", "SquareConfetti", "TriangleConfetti", "Confetti",
        "FourPointStars", "FivePointStars", "SixPointStars", "Stars", "StarsOfDavid",
        "Crosses", "YinAndYang", "Hearts", "Pies", "Triangles", "Squares",
        "Pentagons", "Hexagons", "Octagons", "Polygons", "PlusSigns",
    };

    private static readonly string[] ColorChoices =
    {
        "RGB", "HSL (HSB)", "CMYK", "HSV", "Grayscale",
        "Primary", "Secondary", "Primary and Secondary", "None",
    };

    public RandomShapeFillEffect()
    {
        // The original's collection order, its labels, its defaults and its ranges.
        Add(EffectProperty.Enum("Shape", "Shape", 0, ShapeChoices));
        Add(EffectProperty.Bool("Straight", "Keep Straight", false));
        Add(EffectProperty.Int("Number", "Number", 250, 1, 1000));
        Add(EffectProperty.Int("SizeMax", "Maximum Size", 50, 1, 500));
        Add(EffectProperty.Int("SizeMin", "Minimum Size", 25, 1, 500));
        Add(EffectProperty.Bool("Border", "Keep Inside", false));
        Add(EffectProperty.Enum("FillColorMode", "Fill Color", 0, ColorChoices));
        Add(EffectProperty.Enum("OutlineColorMode", "Outline Color", 0, ColorChoices));
        Add(EffectProperty.Int("OutlineWidth", "Outline Width", 1, 1, 25));
        Add(EffectProperty.Int("OutlineAlphaMin", "Minimum Outline Opacity", 255, 0, 255));
        Add(EffectProperty.Int("OutlineAlphaMax", "Maximum Outline Opacity", 255, 0, 255));
        Add(EffectProperty.Int("FillAlphaMax", "Maximum Fill Opacity", 255, 0, 255));
        Add(EffectProperty.Int("FillAlphaMin", "Minimum Fill Opacity", 127, 0, 255));
        Add(EffectProperty.Bool("AA", "Anti-alias", true));
        Add(EffectProperty.Action("Seed", "Randomize"));
    }

    public override string Id => "port.randomshapefill";
    public override string Name => "Random Shape Fill";
    public override string Category => "Render";
    public override string Description =>
        "Scatters a chosen number of small shapes - circles, squares, stars, hearts, a " +
        "yin-yang and more - each with its own random colour, opacity, size, position and " +
        "rotation. The Seed makes the scatter repeatable.";

    public override void Render(EffectRenderRequest r)
    {
        // The original copied the source over the destination in full, with no clipping,
        // and then clipped only its drawing. Same here.
        CopySource(r);

        RectI roi = r.Roi.Intersect(r.Source.Bounds);
        if (roi.IsEmpty)
        {
            return;
        }

        ShapeNames shapeSetting = AsShape(r.Config.GetInt("Shape"));
        bool straight = r.Config.GetBool("Straight");
        int number = r.Config.GetInt("Number");
        int sizeMax = r.Config.GetInt("SizeMax");
        int sizeMin = r.Config.GetInt("SizeMin");
        bool keepInside = r.Config.GetBool("Border");
        ColorMode fillMode = AsColorMode(r.Config.GetInt("FillColorMode"));
        ColorMode outlineMode = AsColorMode(r.Config.GetInt("OutlineColorMode"));
        int outlineWidth = r.Config.GetInt("OutlineWidth");
        int outlineAlphaMin = r.Config.GetInt("OutlineAlphaMin");
        int outlineAlphaMax = r.Config.GetInt("OutlineAlphaMax");
        int fillAlphaMax = r.Config.GetInt("FillAlphaMax");
        int fillAlphaMin = r.Config.GetInt("FillAlphaMin");
        bool antiAlias = r.Config.GetBool("AA");
        int seed = r.Config.GetInt("Seed");
        // The "Primary" / "Secondary" colour modes use the palette, as the original did.
        ColorBgra primary = EffectEnvironment.PrimaryColor;
        ColorBgra secondary = EffectEnvironment.SecondaryColor;

        // The host has no rules keeping a minimum below its maximum; swap if crossed.
        if (sizeMin > sizeMax)
        {
            (sizeMin, sizeMax) = (sizeMax, sizeMin);
        }

        if (fillAlphaMin > fillAlphaMax)
        {
            (fillAlphaMin, fillAlphaMax) = (fillAlphaMax, fillAlphaMin);
        }

        if (outlineAlphaMin > outlineAlphaMax)
        {
            (outlineAlphaMin, outlineAlphaMax) = (outlineAlphaMax, outlineAlphaMin);
        }

        if (number < 0)
        {
            number = 0;
        }

        // Derived once, as the original did, from the two colour schemes.
        bool fill = fillMode != ColorMode.None;
        bool outline = outlineMode != ColorMode.None;
        if (!fill && !outline)
        {
            return;
        }

        int subRows = antiAlias ? 4 : 1;
        var random = new Random(seed);

        for (int i = 0; i < number; i++)
        {
            r.CancellationToken.ThrowIfCancellationRequested();

            // Every colour scheme spends exactly four numbers, used or not, so the
            // sequence stays aligned whichever scheme is chosen.
            ColorBgra fillColor = NextColor(fillMode, random, primary, secondary);
            ColorBgra outlineColor = NextColor(outlineMode, random, primary, secondary);

            int fillAlpha = random.Next(fillAlphaMin, fillAlphaMax + 1);
            int outlineAlpha = random.Next(outlineAlphaMin, outlineAlphaMax + 1);

            ShapeNames shape = shapeSetting;
            if (shapeSetting == ShapeNames.All)
            {
                // The original wrote Enum.GetNames(typeof(ShapeNames)).Length here,
                // which is 21, so the range is 1..20. Written as 21 on purpose.
                shape = (ShapeNames)random.Next(1, 21);
            }

            if (shape == ShapeNames.Confetti)
            {
                shape = random.Next(2) == 0 ? ShapeNames.SquareConfetti : ShapeNames.TriangleConfetti;
            }

            // The original stores MaxSize = SizeMax + 1 and then calls Next(MinSize, MaxSize + 1), so a shape can
            // be one pixel larger than the "Maximum Size" setting.
            int width = random.Next(sizeMin, sizeMax + 2);
            int height = random.Next(sizeMin, sizeMax + 2);

            // Only the two confetti shapes may be non-square.
            if (shape != ShapeNames.SquareConfetti && shape != ShapeNames.TriangleConfetti)
            {
                height = width;
            }

            int x;
            int y;
            if (keepInside)
            {
                x = random.Next(Math.Abs(roi.Width - width)) + roi.X;
                y = random.Next(Math.Abs(roi.Height - height)) + roi.Y;
            }
            else
            {
                x = random.Next(Math.Abs(roi.Width + (2 * width))) + roi.X - width;
                y = random.Next(Math.Abs(roi.Height + (2 * height))) + roi.Y - height;
            }

            // Drawn whether or not it is used, as the original did.
            double angle = random.NextDouble() * 360.0;

            var drawing = new Drawing();
            BuildShape(drawing, shape, x, y, width, height, random);

            // The pivot is the shape's own centre, with the halves truncated to whole
            // pixels exactly as the original's integer division truncated them.
            double pivotX = x + (width / 2);
            double pivotY = y + (height / 2);

            Paint(r.Destination, roi, drawing, pivotX, pivotY, straight ? 0.0 : angle,
                fill, fillColor, fillAlpha,
                outline, outlineColor, outlineAlpha,
                outlineWidth, antiAlias, subRows);
        }

        r.Progress?.Report(1.0);
    }

    // ---------------------------------------------------------------- shape building

    private static void BuildShape(
        Drawing d, ShapeNames shape, int px, int py, int w, int h, Random random)
    {
        switch (shape)
        {
            case ShapeNames.Circles:
                d.FillPolys.Add(EllipseOutline(px, py, w, h));
                break;

            case ShapeNames.Pies:
            {
                // Start angle is always zero; only the sweep is random. One number,
                // shared by the fill and the outline.
                double sweep = random.NextDouble() * 360.0;
                d.FillPolys.Add(PieOutline(px, py, w, h, 0.0, sweep));
                break;
            }

            case ShapeNames.SquareConfetti:
            {
                // Each corner slides along its own edge by the same random amount,
                // measured from the width even for the vertical slides.
                double slide = random.NextDouble() * w;
                d.FillPolys.Add(new[]
                {
                    new P(px + slide, py),
                    new P(px + w, py + slide),
                    new P(px + w - slide, py + h),
                    new P(px, py + h - slide),
                });
                break;
            }

            case ShapeNames.Squares:
                d.FillPolys.Add(new[]
                {
                    new P(px, py),
                    new P(px + w, py),
                    new P(px + w, py + h),
                    new P(px, py + h),
                });
                break;

            case ShapeNames.TriangleConfetti:
            {
                double slide = random.NextDouble() * w;
                var quad = new[]
                {
                    new P(px + slide, py),
                    new P(px + w, py + slide),
                    new P(px + w - slide, py + h),
                    new P(px, py + h - slide),
                };

                d.FillPolys.Add(new[]
                {
                    new P((quad[0].X + quad[1].X) / 2.0, (quad[0].Y + quad[1].Y) / 2.0),
                    quad[2],
                    quad[3],
                });
                break;
            }

            case ShapeNames.Triangles:
                d.FillPolys.Add(RegularOutline(px, py, w, h, 3, 0.0));
                break;

            case ShapeNames.Polygons:
            {
                // This number is drawn inside the shape body, after the rotation.
                int sides = random.Next(4) + 3;
                d.FillPolys.Add(RegularOutline(px, py, w, h, sides, 0.0));
                break;
            }

            case ShapeNames.Pentagons:
                d.FillPolys.Add(RegularOutline(px, py, w, h, 5, 0.0));
                break;

            case ShapeNames.Hexagons:
                d.FillPolys.Add(RegularOutline(px, py, w, h, 6, 0.0));
                break;

            case ShapeNames.Octagons:
                d.FillPolys.Add(RegularOutline(px, py, w, h, 8, Math.PI / 8.0));
                break;

            case ShapeNames.FivePointStars:
                d.FillPolys.Add(StarOutline(px, py, w, h, 5, 3.5));
                break;

            case ShapeNames.FourPointStars:
                d.FillPolys.Add(StarOutline(px, py, w, h, 4, 8.0));
                break;

            case ShapeNames.SixPointStars:
                d.FillPolys.Add(StarOutline(px, py, w, h, 6, 4.5));
                break;

            case ShapeNames.Stars:
            {
                // The inner-radius divisor is drawn first, the point count second.
                double divisor = (random.NextDouble() * 5.0) + 5.0;
                int points = random.Next(4) + 4;
                d.FillPolys.Add(StarOutline(px, py, w, h, points, divisor));
                break;
            }

            case ShapeNames.StarsOfDavid:
            {
                double rx = (double)w / 2.0;
                double ry = (double)h / 2.0;
                double cx = px + (w / 2);
                double cy = py + (h / 2);
                double step = Math.PI * 2.0 / 3.0;

                var up = new P[3];
                var down = new P[3];
                for (int l = 0; l < 3; l++)
                {
                    double a = step * l;
                    double b = a + Math.PI;
                    up[l] = new P(cx - (rx * Math.Sin(a)), cy - (ry * Math.Cos(a)));
                    down[l] = new P(cx - (rx * Math.Sin(b)), cy - (ry * Math.Cos(b)));
                }

                d.FillPolys.Add(up);
                d.FillPolys.Add(down);

                // The only shape that asked GDI+ for the winding rule; without it the
                // middle of the star would come out as a hole.
                d.Winding = true;
                break;
            }

            case ShapeNames.Crosses:
            {
                // Twelve corners. Every vertical offset is measured from the width,
                // not the height, and the stem reaches seven fifths of the width down.
                float fifth = w / 5f;
                d.FillPolys.Add(new[]
                {
                    new P(px + (fifth * 2), py),
                    new P(px + (fifth * 3), py),
                    new P(px + (fifth * 3), py + (fifth * 2)),
                    new P(px + w, py + (fifth * 2)),
                    new P(px + w, py + (fifth * 3)),
                    new P(px + (fifth * 3), py + (fifth * 3)),
                    new P(px + (fifth * 3), py + (fifth * 7)),
                    new P(px + (fifth * 2), py + (fifth * 7)),
                    new P(px + (fifth * 2), py + (fifth * 3)),
                    new P(px, py + (fifth * 3)),
                    new P(px, py + (fifth * 2)),
                    new P(px + (fifth * 2), py + (fifth * 2)),
                });
                break;
            }

            case ShapeNames.PlusSigns:
            {
                // The same twelve corners as Crosses, except the two stem ends stop at
                // one width down instead of seven fifths.
                float fifth = w / 5f;
                d.FillPolys.Add(new[]
                {
                    new P(px + (fifth * 2), py),
                    new P(px + (fifth * 3), py),
                    new P(px + (fifth * 3), py + (fifth * 2)),
                    new P(px + w, py + (fifth * 2)),
                    new P(px + w, py + (fifth * 3)),
                    new P(px + (fifth * 3), py + (fifth * 3)),
                    new P(px + (fifth * 3), py + w),
                    new P(px + (fifth * 2), py + w),
                    new P(px + (fifth * 2), py + (fifth * 3)),
                    new P(px, py + (fifth * 3)),
                    new P(px, py + (fifth * 2)),
                    new P(px + (fifth * 2), py + (fifth * 2)),
                });
                break;
            }

            case ShapeNames.Hearts:
            {
                // Two lobes of half the shape's size, then a straight line down to the
                // point at the bottom. Left lobe from 135 degrees round to 360, right
                // lobe from 180 round to 405; each arc starts with a straight line from
                // wherever the last one ended, which the vertex list gives for free.
                double rx = (double)w / 4.0;
                double ry = (double)h / 4.0;

                var pts = new List<P>(40);
                AddArc(pts, px + rx, py + ry, rx, ry, 135.0, 225.0);
                AddArc(pts, px + ((double)w / 2.0) + rx, py + ry, rx, ry, 180.0, 225.0);
                pts.Add(new P(px + ((double)w / 2.0), py + h));

                d.FillPolys.Add(pts.ToArray());
                break;
            }

            case ShapeNames.YinAndYang:
            {
                double W = w;
                double H = h;

                // The whole disc, including both dots, in one path.
                var main = new List<P>(140);
                AddArcRect(main, px, py, W, H, -90.0, 180.0);
                AddArcRect(main, px + (W / 4.0), py + (W / 2.0), W / 2.0, h / 2.0, 90.0, 180.0);
                AddArcRect(main, px + (W / 4.0), py, W / 2.0, H / 2.0, 90.0, -180.0);
                AddArcRect(main, px, py, W, H, -90.0, -180.0);
                AddArcRect(main, px, py, W, H, 90.0, 180.0);
                d.FillPolys.Add(main.ToArray());

                // Both dots are circles sized from the width only, and sit at left
                // plus five twelfths of the width.
                double dotLeft = px + ((double)w / 12.0 * 5.0);
                double dotSize = (double)w / 6.0;
                d.FillPolys.Add(EllipseOutline(dotLeft, py + ((double)w / 3.0 * 2.0), dotSize, dotSize));
                d.FillPolys.Add(EllipseOutline(dotLeft, py + ((double)w / 6.0), dotSize, dotSize));

                // The white half: the same three arcs, only the lower dot, and never
                // closed. It is drawn first and the fill colour is then laid over it.
                var white = new List<P>(140);
                AddArcRect(white, px + (W / 4.0), py + (W / 2.0), W / 2.0, h / 2.0, 90.0, 180.0);
                AddArcRect(white, px + (W / 4.0), py, W / 2.0, H / 2.0, 90.0, -180.0);
                AddArcRect(white, px, py, W, H, -90.0, -180.0);
                d.WhitePolys.Add(white.ToArray());
                d.WhitePolys.Add(EllipseOutline(dotLeft, py + ((double)w / 3.0 * 2.0), dotSize, dotSize));
                break;
            }

            default:
                // Unreachable in the original, which threw here. A shape it does not
                // know about simply draws nothing rather than failing.
                break;
        }
    }

    private static P[] RegularOutline(int px, int py, int w, int h, int sides, double phase)
    {
        double rx = (double)w / 2.0;
        double ry = (double)h / 2.0;

        // The original's centre used whole-pixel halves while the radii did not.
        double cx = px + (w / 2);
        double cy = py + (h / 2);

        double step = Math.PI * 2.0 / sides;
        var pts = new P[sides];
        for (int i = 0; i < sides; i++)
        {
            double a = phase + (step * i);
            pts[i] = new P(cx - (rx * Math.Sin(a)), cy - (ry * Math.Cos(a)));
        }

        return pts;
    }

    private static P[] StarOutline(int px, int py, int w, int h, int points, double divisor)
    {
        double outerX = (double)w / 2.0;
        double outerY = (double)h / 2.0;
        double innerX = (double)w / divisor;
        double innerY = (double)h / divisor;
        double cx = px + (w / 2);
        double cy = py + (h / 2);

        // Half a turn divided by the point count, stepped twice per point, gives a
        // full turn with alternating outer and inner corners.
        double step = Math.PI / points;
        var pts = new P[points * 2];
        for (int k = 0; k < points * 2; k++)
        {
            double a = step * k;
            pts[k] = new P(cx - (outerX * Math.Sin(a)), cy - (outerY * Math.Cos(a)));
            (outerX, innerX) = (innerX, outerX);
            (outerY, innerY) = (innerY, outerY);
        }

        return pts;
    }

    private static P[] EllipseOutline(double left, double top, double width, double height)
    {
        double cx = left + (width / 2.0);
        double cy = top + (height / 2.0);
        double rx = width / 2.0;
        double ry = height / 2.0;
        int segments = Math.Clamp((int)Math.Ceiling(Math.Max(rx, ry) * 2.0), 24, 720);

        var pts = new P[segments];
        for (int i = 0; i < segments; i++)
        {
            double a = Math.PI * 2.0 * i / segments;
            pts[i] = new P(cx + (rx * Math.Cos(a)), cy + (ry * Math.Sin(a)));
        }

        return pts;
    }

    private static P[] PieOutline(
        double left, double top, double width, double height, double startDeg, double sweepDeg)
    {
        double cx = left + (width / 2.0);
        double cy = top + (height / 2.0);
        double rx = width / 2.0;
        double ry = height / 2.0;
        int segments = Math.Clamp((int)Math.Ceiling(Math.Abs(sweepDeg) / 3.0), 8, 720);

        var pts = new List<P>(segments + 2) { new P(cx, cy) };
        for (int i = 0; i <= segments; i++)
        {
            double a = (startDeg + (sweepDeg * i / segments)) * Math.PI / 180.0;
            pts.Add(new P(cx + (rx * Math.Cos(a)), cy + (ry * Math.Sin(a))));
        }

        return pts.ToArray();
    }

    private static void AddArcRect(
        List<P> into, double left, double top, double width, double height,
        double startDeg, double sweepDeg)
    {
        AddArc(into, left + (width / 2.0), top + (height / 2.0), width / 2.0, height / 2.0, startDeg, sweepDeg);
    }

    private static void AddArc(
        List<P> into, double cx, double cy, double rx, double ry, double startDeg, double sweepDeg)
    {
        int segments = Math.Clamp((int)Math.Ceiling(Math.Abs(sweepDeg) / 3.0), 6, 720);
        for (int i = 0; i <= segments; i++)
        {
            double a = (startDeg + (sweepDeg * i / segments)) * Math.PI / 180.0;
            into.Add(new P(cx + (rx * Math.Cos(a)), cy + (ry * Math.Sin(a))));
        }
    }

    // ------------------------------------------------------------------- the raster

    private static void Paint(
        Surface destination, RectI roi, Drawing d,
        double pivotX, double pivotY, double angleDeg,
        bool fill, ColorBgra fillColor, int fillAlpha,
        bool outline, ColorBgra outlineColor, int outlineAlpha,
        int outlineWidth, bool antiAlias, int subRows)
    {
        double cos = 1.0;
        double sin = 0.0;
        if (angleDeg != 0.0)
        {
            double rad = angleDeg * Math.PI / 180.0;
            cos = Math.Cos(rad);
            sin = Math.Sin(rad);
        }

        P[][] fillPolys = Rotate(d.FillPolys, pivotX, pivotY, cos, sin);
        P[][] whitePolys = d.WhitePolys.Count > 0
            ? Rotate(d.WhitePolys, pivotX, pivotY, cos, sin)
            : Array.Empty<P[]>();

        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;
        bool any = false;

        Extend(fillPolys, ref minX, ref minY, ref maxX, ref maxY, ref any);
        Extend(whitePolys, ref minX, ref minY, ref maxX, ref maxY, ref any);
        if (!any)
        {
            return;
        }

        double margin = outline ? (outlineWidth / 2.0) + 1.0 : 0.0;
        int bx0 = Math.Max(roi.X, (int)Math.Floor(minX - margin));
        int by0 = Math.Max(roi.Y, (int)Math.Floor(minY - margin));
        int bx1 = Math.Min(roi.Right, (int)Math.Ceiling(maxX + margin) + 1);
        int by1 = Math.Min(roi.Bottom, (int)Math.Ceiling(maxY + margin) + 1);

        int bw = bx1 - bx0;
        int bh = by1 - by0;
        if (bw <= 0 || bh <= 0)
        {
            return;
        }

        bool evenOdd = !d.Winding;

        if (fill)
        {
            if (whitePolys.Length > 0)
            {
                var whiteCover = new float[bw * bh];
                Accumulate(whitePolys, evenOdd, bx0, by0, bw, bh, subRows, whiteCover);
                Composite(destination, bx0, by0, bw, bh, whiteCover, ColorBgra.White, fillAlpha);
            }

            var cover = new float[bw * bh];
            Accumulate(fillPolys, evenOdd, bx0, by0, bw, bh, subRows, cover);
            Composite(destination, bx0, by0, bw, bh, cover, fillColor, fillAlpha);
        }

        if (outline)
        {
            var cover = new float[bw * bh];
            AccumulateOutline(fillPolys, bx0, by0, bw, bh, outlineWidth / 2.0, antiAlias, cover);
            Composite(destination, bx0, by0, bw, bh, cover, outlineColor, outlineAlpha);
        }
    }

    private static P[][] Rotate(List<P[]> polys, double cx, double cy, double cos, double sin)
    {
        var result = new P[polys.Count][];
        for (int i = 0; i < polys.Count; i++)
        {
            P[] src = polys[i];
            var copy = new P[src.Length];
            for (int k = 0; k < src.Length; k++)
            {
                double dx = src[k].X - cx;
                double dy = src[k].Y - cy;
                copy[k] = new P(cx + (cos * dx) - (sin * dy), cy + (sin * dx) + (cos * dy));
            }

            result[i] = copy;
        }

        return result;
    }

    private static void Extend(
        P[][] polys, ref double minX, ref double minY, ref double maxX, ref double maxY, ref bool any)
    {
        for (int i = 0; i < polys.Length; i++)
        {
            P[] poly = polys[i];
            for (int k = 0; k < poly.Length; k++)
            {
                any = true;
                if (poly[k].X < minX)
                {
                    minX = poly[k].X;
                }

                if (poly[k].Y < minY)
                {
                    minY = poly[k].Y;
                }

                if (poly[k].X > maxX)
                {
                    maxX = poly[k].X;
                }

                if (poly[k].Y > maxY)
                {
                    maxY = poly[k].Y;
                }
            }
        }
    }

    private static void Accumulate(
        P[][] polys, bool evenOdd, int x0, int y0, int bw, int bh, int subRows, float[] cover)
    {
        var crossings = new List<Crossing>(32);
        double weight = 1.0 / subRows;

        for (int row = 0; row < bh; row++)
        {
            for (int s = 0; s < subRows; s++)
            {
                double sy = y0 + row + ((s + 0.5) / subRows);
                crossings.Clear();

                for (int pi = 0; pi < polys.Length; pi++)
                {
                    P[] poly = polys[pi];
                    int m = poly.Length;
                    if (m < 3)
                    {
                        continue;
                    }

                    for (int i = 0, j = m - 1; i < m; j = i++)
                    {
                        double yi = poly[i].Y;
                        double yj = poly[j].Y;
                        if (yi == yj)
                        {
                            continue;
                        }

                        if ((yi <= sy && yj > sy) || (yj <= sy && yi > sy))
                        {
                            double xi = poly[i].X;
                            double xj = poly[j].X;
                            double t = (sy - yi) / (yj - yi);
                            crossings.Add(new Crossing(xi + (t * (xj - xi)), yi > yj ? 1 : -1));
                        }
                    }
                }

                if (crossings.Count < 2)
                {
                    continue;
                }

                crossings.Sort(static (a, b) => a.X.CompareTo(b.X));

                if (evenOdd)
                {
                    for (int k = 0; k + 1 < crossings.Count; k += 2)
                    {
                        AddSpan(cover, row, bw, x0, crossings[k].X, crossings[k + 1].X, weight);
                    }
                }
                else
                {
                    int winding = 0;
                    double start = 0.0;
                    for (int k = 0; k < crossings.Count; k++)
                    {
                        if (winding == 0)
                        {
                            start = crossings[k].X;
                        }

                        winding += crossings[k].Direction;
                        if (winding == 0)
                        {
                            AddSpan(cover, row, bw, x0, start, crossings[k].X, weight);
                        }
                    }
                }
            }
        }
    }

    private static void AddSpan(
        float[] cover, int row, int bw, double x0, double from, double to, double weight)
    {
        if (to <= from)
        {
            return;
        }

        double a = from - x0;
        double b = to - x0;
        if (b <= 0.0 || a >= bw)
        {
            return;
        }

        if (a < 0.0)
        {
            a = 0.0;
        }

        if (b > bw)
        {
            b = bw;
        }

        int first = (int)Math.Floor(a);
        int last = (int)Math.Ceiling(b) - 1;
        if (first < 0)
        {
            first = 0;
        }

        if (last > bw - 1)
        {
            last = bw - 1;
        }

        int baseIndex = row * bw;
        for (int c = first; c <= last; c++)
        {
            double left = Math.Max(a, c);
            double right = Math.Min(b, c + 1);
            if (right > left)
            {
                cover[baseIndex + c] += (float)((right - left) * weight);
            }
        }
    }

    private static void AccumulateOutline(
        P[][] polys, int x0, int y0, int bw, int bh,
        double halfWidth, bool antiAlias, float[] cover)
    {
        for (int pi = 0; pi < polys.Length; pi++)
        {
            P[] poly = polys[pi];
            int m = poly.Length;
            if (m < 3)
            {
                continue;
            }

            for (int i = 0, j = m - 1; i < m; j = i++)
            {
                P a = poly[j];
                P b = poly[i];

                int sx0 = Math.Max(0, (int)Math.Floor(Math.Min(a.X, b.X) - halfWidth - 1.0) - x0);
                int sx1 = Math.Min(bw - 1, (int)Math.Ceiling(Math.Max(a.X, b.X) + halfWidth + 1.0) - x0);
                int sy0 = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, b.Y) - halfWidth - 1.0) - y0);
                int sy1 = Math.Min(bh - 1, (int)Math.Ceiling(Math.Max(a.Y, b.Y) + halfWidth + 1.0) - y0);

                for (int yy = sy0; yy <= sy1; yy++)
                {
                    double py = y0 + yy + 0.5;
                    int rowIndex = yy * bw;
                    for (int xx = sx0; xx <= sx1; xx++)
                    {
                        double dist = DistanceToSegment(a, b, x0 + xx + 0.5, py);
                        float c = antiAlias
                            ? (float)Math.Clamp(halfWidth + 0.5 - dist, 0.0, 1.0)
                            : (dist <= halfWidth ? 1f : 0f);
                        if (c > cover[rowIndex + xx])
                        {
                            cover[rowIndex + xx] = c;
                        }
                    }
                }
            }
        }
    }

    private static double DistanceToSegment(P a, P b, double px, double py)
    {
        double vx = b.X - a.X;
        double vy = b.Y - a.Y;
        double wx = px - a.X;
        double wy = py - a.Y;
        double lengthSquared = (vx * vx) + (vy * vy);

        double t = lengthSquared <= 0.0 ? 0.0 : ((wx * vx) + (wy * vy)) / lengthSquared;
        if (t < 0.0)
        {
            t = 0.0;
        }
        else if (t > 1.0)
        {
            t = 1.0;
        }

        double dx = wx - (t * vx);
        double dy = wy - (t * vy);
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static void Composite(
        Surface destination, int x0, int y0, int bw, int bh, float[] cover, ColorBgra color, int alpha)
    {
        if (alpha <= 0)
        {
            return;
        }

        int stride = destination.Width;
        ColorBgra[] pixels = destination.Pixels;
        double baseAlpha = alpha / 255.0;

        for (int row = 0; row < bh; row++)
        {
            int rowIndex = row * bw;
            int pixelIndex = ((y0 + row) * stride) + x0;
            for (int col = 0; col < bw; col++)
            {
                float c = cover[rowIndex + col];
                if (c <= 0f)
                {
                    continue;
                }

                if (c > 1f)
                {
                    c = 1f;
                }

                int index = pixelIndex + col;
                pixels[index] = BlendOver(pixels[index], color, baseAlpha * c);
            }
        }
    }

    private static ColorBgra BlendOver(ColorBgra under, ColorBgra over, double sourceAlpha)
    {
        if (sourceAlpha <= 0.0)
        {
            return under;
        }

        if (sourceAlpha >= 1.0)
        {
            return over;
        }

        double destAlpha = under.A / 255.0;
        double outAlpha = sourceAlpha + (destAlpha * (1.0 - sourceAlpha));
        if (outAlpha <= 0.0)
        {
            return ColorBgra.Transparent;
        }

        double keep = destAlpha * (1.0 - sourceAlpha);

        byte b = ByteOf(((over.B * sourceAlpha) + (under.B * keep)) / outAlpha);
        byte g = ByteOf(((over.G * sourceAlpha) + (under.G * keep)) / outAlpha);
        byte r = ByteOf(((over.R * sourceAlpha) + (under.R * keep)) / outAlpha);
        byte a = ByteOf(outAlpha * 255.0);

        return new ColorBgra(b, g, r, a);
    }

    private static byte ByteOf(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);

    // -------------------------------------------------------------------- the colours

    private static ColorBgra NextColor(ColorMode mode, Random random, ColorBgra primary, ColorBgra secondary)
    {
        // Every branch below spends exactly four random numbers. The unused ones are
        // deliberate: the original kept the count constant so that changing a colour
        // scheme would not shift every later random choice.
        switch (mode)
        {
            case ColorMode.Rgb:
            {
                int red = random.Next(256);
                int green = random.Next(256);
                int blue = random.Next(256);
                random.Next();
                return new ColorBgra((byte)blue, (byte)green, (byte)red, 255);
            }

            case ColorMode.Hsv:
            {
                int hue = random.Next(360);
                int saturation = random.Next(101);
                int value = random.Next(101);
                random.Next();
                return FromHsv(hue, saturation, value);
            }

            case ColorMode.Hsl:
            {
                int hue = random.Next(360);
                int saturation = random.Next(101);
                int lightness = random.Next(101);
                random.Next();
                return FromHsl(hue, saturation / 100f, lightness / 100f);
            }

            case ColorMode.Grayscale:
            {
                byte level = (byte)random.Next(256);
                random.Next();
                random.Next();
                random.Next();
                return new ColorBgra(level, level, level, 255);
            }

            case ColorMode.Cmyk:
            {
                // The base value is not clamped; only the three sums are. A bigger sum
                // therefore means less of that colour, not more.
                int key = random.Next(256);
                byte cyan = ClampToByte(random.Next(256) + key);
                byte magenta = ClampToByte(random.Next(256) + key);
                byte yellow = ClampToByte(random.Next(256) + key);
                return new ColorBgra(
                    ClampToByte(255 - yellow), ClampToByte(255 - magenta), ClampToByte(255 - cyan), 255);
            }

            case ColorMode.Primary:
                random.Next();
                random.Next();
                random.Next();
                random.Next();
                return primary.WithAlpha(255);

            case ColorMode.Secondary:
                random.Next();
                random.Next();
                random.Next();
                random.Next();
                return secondary.WithAlpha(255);

            case ColorMode.PrimaryAndSecondary:
            {
                bool usePrimary = random.Next(2) == 1;
                random.Next();
                random.Next();
                random.Next();
                return usePrimary ? primary.WithAlpha(255) : secondary.WithAlpha(255);
            }

            case ColorMode.None:
                random.Next();
                random.Next();
                random.Next();
                random.Next();
                return ColorBgra.Black;

            default:
                // The original threw here; unreachable, so it falls back to black.
                random.Next();
                random.Next();
                random.Next();
                random.Next();
                return ColorBgra.Black;
        }
    }

    private static byte ClampToByte(int value)
    {
        if (value > 255)
        {
            return 255;
        }

        if (value < 0)
        {
            return 0;
        }

        return (byte)value;
    }

    private static ColorBgra FromHsl(float hueDegrees, float saturation, float lightness)
    {
        hueDegrees /= 360f;

        double r = 0.0;
        double g = 0.0;
        double b = 0.0;

        if (lightness == 0f)
        {
            r = g = b = 0.0;
        }
        else if (saturation == 0f)
        {
            r = g = b = lightness;
        }
        else
        {
            double upper = lightness <= 0.5
                ? lightness * (1.0 + saturation)
                : lightness + saturation - (lightness * saturation);
            double lower = (2.0 * lightness) - upper;

            // Hue shifted left, centre and right for red, green and blue. The wrap is a
            // single test each way, which is right for a hue already inside one turn.
            double[] channels = { hueDegrees + (1.0 / 3.0), hueDegrees, hueDegrees - (1.0 / 3.0) };
            var result = new double[3];

            for (int i = 0; i < 3; i++)
            {
                if (channels[i] < 0.0)
                {
                    channels[i]++;
                }

                if (channels[i] > 1.0)
                {
                    channels[i]--;
                }

                if (6.0 * channels[i] < 1.0)
                {
                    result[i] = lower + ((upper - lower) * channels[i] * 6.0);
                }
                else if (2.0 * channels[i] < 1.0)
                {
                    result[i] = upper;
                }
                else if (3.0 * channels[i] < 2.0)
                {
                    result[i] = lower + ((upper - lower) * ((2.0 / 3.0) - channels[i]) * 6.0);
                }
                else
                {
                    result[i] = lower;
                }
            }

            r = result[0];
            g = result[1];
            b = result[2];
        }

        // Truncated, as the original's cast truncated.
        return new ColorBgra((byte)(255.0 * b), (byte)(255.0 * g), (byte)(255.0 * r), 255);
    }

    private static ColorBgra FromHsv(int hue, int saturation, int value)
    {
        double s = saturation / 100.0;
        double v = value / 100.0;

        double h = (hue % 360) / 60.0;
        int sector = (int)Math.Floor(h);
        double f = h - sector;

        double p = v * (1.0 - s);
        double q = v * (1.0 - (s * f));
        double t = v * (1.0 - (s * (1.0 - f)));

        double r;
        double g;
        double b;
        switch (sector)
        {
            case 0: r = v; g = t; b = p; break;
            case 1: r = q; g = v; b = p; break;
            case 2: r = p; g = v; b = t; break;
            case 3: r = p; g = q; b = v; break;
            case 4: r = t; g = p; b = v; break;
            default: r = v; g = p; b = q; break;
        }

        return new ColorBgra((byte)(255.0 * b), (byte)(255.0 * g), (byte)(255.0 * r), 255);
    }

    // -------------------------------------------------------------------- small types

    private static ShapeNames AsShape(int index) =>
        index >= 0 && index < ShapeChoices.Length ? (ShapeNames)index : ShapeNames.All;

    private static ColorMode AsColorMode(int index) =>
        index >= 0 && index < ColorChoices.Length ? (ColorMode)index : ColorMode.Rgb;

    private readonly struct P
    {
        public P(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double X { get; }
        public double Y { get; }
    }

    private readonly struct Crossing
    {
        public Crossing(double x, int direction)
        {
            X = x;
            Direction = direction;
        }

        public double X { get; }
        public int Direction { get; }
    }

    private sealed class Drawing
    {
        public List<P[]> FillPolys { get; } = new();

        public List<P[]> WhitePolys { get; } = new();

        public bool Winding { get; set; }
    }
}
