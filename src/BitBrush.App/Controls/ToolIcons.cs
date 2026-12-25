using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace BitBrush.App.Controls;

/// <summary>
/// Handcrafted 24x24 vector icon factory for tools, panel headers, and toolbar actions.
/// Shapes use style classes (icon-stroke, icon-fill, icon-accent, icon-accent-stroke, icon-soft)
/// so they adapt automatically to Dark/Light themes and active button states.
/// </summary>
public static class ToolIcons
{
    // Design system: 24-unit grid with a 2-unit margin; tools use one 1.75 stroke weight, round caps and joins;
    // the neutral line work carries the shape, one accent element marks what the tool acts with, and the soft fill
    // is used only to suggest an area (selections, lenses). Geometry is original to this project.
    private const double T = 1.75;

    public static Control CreateToolIcon(string id, double size = 19)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        var c = canvas.Children;
        switch (id)
        {
            case "rect-select":
                c.Add(SoftRect(4, 5, 16, 14, 1));
                c.Add(DashedRect(4, 5, 16, 14, 1, T));
                c.Add(AccentStrokePath("M 4 8.5 V 5 H 7.5 M 16.5 5 H 20 V 8.5 M 20 15.5 V 19 H 16.5 M 7.5 19 H 4 V 15.5", 2.0));
                break;

            case "ellipse-select":
                c.Add(SoftEllipse(12, 12, 8.5, 7));
                c.Add(DashedEllipse(12, 12, 8.5, 7, T));
                // Accent arcs lie exactly on the ellipse (t = 200°..240° and 20°..60°).
                c.Add(AccentStrokePath("M 4.01 9.61 A 8.5 7 0 0 1 7.75 5.94 M 19.99 14.39 A 8.5 7 0 0 1 16.25 18.06", 2.0));
                break;

            case "lasso-select":
                // A freehand loop with a dent along the top, deliberately lopsided so it can't be mistaken for Ellipse
                // Select, tied off in an accent knot with the rope's tail curling away below.
                c.Add(SoftPath("M 4.6 9.4 C 4.6 5.6 8.8 3.6 12.6 4.6 C 14.6 5.1 15.8 3.6 18.4 4.5 C 21.3 5.5 21.3 9.6 18.6 11.6 C 16.4 13.3 13 12.8 10.8 13.8 C 9.4 14.4 8.6 15.2 7.6 15.1 C 5.4 14.8 4.6 12 4.6 9.4 Z"));
                c.Add(DashedPath("M 4.6 9.4 C 4.6 5.6 8.8 3.6 12.6 4.6 C 14.6 5.1 15.8 3.6 18.4 4.5 C 21.3 5.5 21.3 9.6 18.6 11.6 C 16.4 13.3 13 12.8 10.8 13.8 C 9.4 14.4 8.6 15.2 7.6 15.1 C 5.4 14.8 4.6 12 4.6 9.4 Z", T));
                c.Add(AccentStrokePath("M 7.5 15.5 C 5.6 16.6 4.2 18.2 5 19.7 C 5.8 21.1 8.2 20.4 9.8 21.3", 2.0));
                c.Add(AccentDot(7.7, 15.2, 1.8));
                break;

            case "magic-wand":
                c.Add(StrokePath("M 4 20 L 14 10", 2.0));
                c.Add(AccentStrokePath("M 12.6 11.4 L 15.4 8.6", 2.8));
                c.Add(AccentPath("M 18 2.2 Q 18.45 5.05 21.3 5.5 Q 18.45 5.95 18 8.8 Q 17.55 5.95 14.7 5.5 Q 17.55 5.05 18 2.2 Z"));
                c.Add(FillPath("M 9 3 Q 9.3 4.7 11 5 Q 9.3 5.3 9 7 Q 8.7 5.3 7 5 Q 8.7 4.7 9 3 Z"));
                c.Add(FillPath("M 19.5 12 Q 19.8 13.7 21.5 14 Q 19.8 14.3 19.5 16 Q 19.2 14.3 17.5 14 Q 19.2 13.7 19.5 12 Z"));
                break;

            case "move-pixels":
                c.Add(StrokePath("M 12 3 V 21 M 3 12 H 21 M 9 6 L 12 3 L 15 6 M 9 18 L 12 21 L 15 18 M 6 9 L 3 12 L 6 15 M 18 9 L 21 12 L 18 15", T));
                c.Add(AccentDot(12, 12, 2.6));
                break;

            case "move-selection":
                c.Add(DashedPath("M 13.5 8 V 5 A 1.5 1.5 0 0 0 12 3.5 H 5 A 1.5 1.5 0 0 0 3.5 5 V 12 A 1.5 1.5 0 0 0 5 13.5 H 8", T));
                c.Add(AccentPath("M 10 10 L 20.5 14 L 16.1 15.6 L 14.5 20 Z"));
                c.Add(StrokePath("M 10 10 L 20.5 14 L 16.1 15.6 L 14.5 20 Z", 1.4));
                break;

            case "paintbrush":
                // A shorter round brush up in the top-right corner, and the wet accent stroke it has just laid down
                // as a wave along the bottom. The stroke is what tells it apart from the eyedropper's similar diagonal.
                c.Add(FillPath("M 19.94 1.94 A 1.5 1.5 0 0 1 22.06 4.06 C 20.51 5.61 20.08 7.17 18.39 8.3 L 15.7 5.61 C 16.83 3.92 18.39 3.49 19.94 1.94 Z"));
                c.Add(FillPath("M 14.78 5.68 L 18.32 9.22 L 16.26 11.98 L 12.02 7.74 Z"));
                c.Add(AccentPath("M 11.53 8.23 L 15.77 12.47 C 14.5 14.88 11.67 16.01 8.35 16.08 C 8.77 13.96 8.84 9.79 11.53 8.23 Z"));
                c.Add(AccentStrokePath("M 3.5 19.8 C 6 17.6 8.4 17.8 10.6 19.4 C 12.8 21 15.6 21.2 20.5 18.6", 2.0));
                break;

            case "pencil":
                c.Add(AccentPath("M 4.7 16.3 L 7.7 19.3 L 3.5 20.5 Z"));
                c.Add(StrokePath("M 4.5 15.5 L 16.1 3.9 A 1.9 1.9 0 0 1 18.8 3.9 L 20.1 5.2 A 1.9 1.9 0 0 1 20.1 7.9 L 8.5 19.5 L 3.5 20.5 Z M 14.1 5.9 L 18.1 9.9", T));
                break;

            case "eraser":
                c.Add(AccentPath("M 8.8 8.7 L 4.1 13.4 A 1.7 1.7 0 0 0 4.1 15.8 L 8.3 20 H 10.5 L 15.3 15.2 Z"));
                c.Add(StrokePath("M 8.3 20 L 4.1 15.8 A 1.7 1.7 0 0 1 4.1 13.4 L 13.4 4.1 A 1.7 1.7 0 0 1 15.8 4.1 L 19.9 8.2 A 1.7 1.7 0 0 1 19.9 10.6 L 10.5 20 Z M 8.8 8.7 L 15.3 15.2 M 10.5 20 H 20.5", T));
                break;

            case "paint-bucket":
                c.Add(AccentPath("M 3.6 12.2 H 17 L 11.1 18.1 A 2 2 0 0 1 8.3 18.1 L 3.9 13.7 A 1.1 1.1 0 0 1 3.6 12.2 Z"));
                c.Add(StrokePath("M 10 3.8 L 18 11.8 L 11.1 18.7 A 2 2 0 0 1 8.3 18.7 L 3.3 13.7 A 2 2 0 0 1 3.3 10.9 Z M 6.5 2.5 L 10.8 6.8", T));
                c.Add(AccentPath("M 20.5 14 C 21.6 15.6 22.5 16.9 22.5 18 A 2 2 0 0 1 18.5 18 C 18.5 16.9 19.4 15.6 20.5 14 Z"));
                break;

            case "gradient":
                // A swatch fading from accent to clear, with the tool's own on-canvas control laid over it: the drag line
                // from a solid start handle to a ring end handle (left hollow: the fade is clear there), running the same way as the fade.
                c.Add(GradientRect(3.5, 3.5, 17, 17, 3.5));
                c.Add(StrokeRect(3.5, 3.5, 17, 17, 3.5, T));
                c.Add(StrokePath("M 8.6 15.4 L 14.6 9.4", 1.5));
                c.Add(FillDot(7.6, 16.4, 2.1));
                c.Add(StrokeCircle(16.4, 7.6, 2.1, 1.5));
                break;

            case "color-picker":
                // Eyedropper turned 45°: solid squeeze bulb and collar, an outlined glass tube, accent colour drawn up inside it.
                c.Add(AccentPath("M 10.3 12 L 12 13.7 L 8.39 17.3 L 6.13 17.87 L 6.7 15.61 Z"));
                c.Add(StrokePath("M 13.2 7.4 L 5.64 14.97 L 4.65 19.35 L 9.03 18.36 L 16.6 10.8", T));
                c.Add(FillPath("M 14.12 5.21 L 16.88 2.45 A 3.3 3.3 0 0 1 21.55 7.12 L 18.79 9.88 Z"));
                c.Add(FillPath("M 12.71 3.8 L 20.2 11.29 A 1.1 1.1 0 0 1 18.65 12.85 L 11.15 5.35 A 1.1 1.1 0 0 1 12.71 3.8 Z"));
                break;

            case "clone-stamp":
                // Rubber stamp as one solid silhouette (round grip, flared neck, block) on an accent rubber pad,
                // with the paper line it prints onto.
                c.Add(FillDot(12, 5.2, 2.9));
                c.Add(FillPath("M 10.5 7.2 H 13.5 L 14.8 11.6 H 9.2 Z"));
                c.Add(FillRect(3.5, 11.2, 17, 4.6, 1.6));
                c.Add(AccentPath("M 5 16.4 H 19 V 17.4 A 1.2 1.2 0 0 1 17.8 18.6 H 6.2 A 1.2 1.2 0 0 1 5 17.4 Z"));
                c.Add(StrokePath("M 3.5 21 H 20.5", 1.5));
                break;

            case "recolor":
                c.Add(AccentPath("M 3.9 15.2 A 6 6 0 0 0 16.1 15.2 Z"));
                c.Add(StrokePath("M 10 3.5 C 7.6 6.4 4 10.6 4 14 A 6 6 0 0 0 16 14 C 16 10.6 12.4 6.4 10 3.5 Z", T));
                c.Add(StrokePath("M 15.6 3.4 A 4.2 4.2 0 0 1 20.8 8.2 M 21.6 5.6 L 20.8 8.2 L 18.2 7.5", T));
                break;

            case "text":
                c.Add(StrokePath("M 5 7 V 4.5 H 19 V 7 M 12 4.5 V 19.5 M 9 19.5 H 15", 2.0));
                break;

            case "line-curve":
                c.Add(StrokePath("M 5 19 C 7 9 17 15 19 5", T));
                c.Add(AccentDot(5, 19, 2.3));
                c.Add(AccentDot(19, 5, 2.3));
                break;

            case "shapes":
                c.Add(StrokePath("M 8.5 3 L 13 10.5 H 4 Z", T));
                c.Add(StrokeRect(3.5, 13.5, 7.5, 7.5, 1.5, T));
                c.Add(AccentDot(17, 17, 4));
                break;

            case "zoom":
                c.Add(SoftEllipse(10.5, 10.5, 6.8, 6.8));
                c.Add(StrokeCircle(10.5, 10.5, 6.8, T));
                c.Add(StrokePath("M 15.5 15.5 L 20.5 20.5", 2.3));
                c.Add(AccentStrokePath("M 10.5 7.8 V 13.2 M 7.8 10.5 H 13.2", T));
                break;

            case "pan":
                // A solid open hand: four separate rounded fingers with real gaps (outlined fingers that share
                // walls blur into one lump at toolbar size), a palm, and a thumb angled out to the left.
                c.Add(FillRect(6.2, 6.4, 2.9, 8, 1.45));
                c.Add(FillRect(9.9, 3.6, 2.9, 10.8, 1.45));
                c.Add(FillRect(13.6, 4.6, 2.9, 9.8, 1.45));
                c.Add(FillRect(17.3, 7.4, 2.9, 7, 1.45));
                c.Add(FillPath("M 6.2 12 H 20.2 V 15 C 20.2 18.9 17.4 21.4 13.6 21.4 H 12.8 C 10.4 21.4 8.8 20.5 7.4 18.9 L 6.2 17.4 Z"));
                c.Add(StrokePath("M 8.2 17.4 L 4.3 13.2", 2.9));
                break;

            // Canvas-tool effects (Liquify, Twist, Smudge, Splatter, Grid Warp). Same grid and weights as the tools.
            case "warp-push":
                c.Add(SoftEllipse(9, 12, 5.5, 5.5));
                c.Add(StrokeCircle(9, 12, 5.5, T));
                c.Add(AccentStrokePath("M 13 12 H 21 M 17.5 8.5 L 21 12 L 17.5 15.5", T));
                break;

            case "warp-twist-left":
                // Counter-clockwise turn around a soft centre.
                c.Add(SoftEllipse(12, 12, 3, 3));
                c.Add(StrokeCircle(12, 12, 3, T));
                c.Add(StrokePath("M 16.95 7.05 A 7 7 0 1 0 19 12", T));
                c.Add(AccentStrokePath("M 16.6 13.6 L 19 11.2 L 21.4 13.6", T));
                break;

            case "warp-twist-right":
                // Clockwise turn around a soft centre.
                c.Add(SoftEllipse(12, 12, 3, 3));
                c.Add(StrokeCircle(12, 12, 3, T));
                c.Add(StrokePath("M 7.05 7.05 A 7 7 0 1 1 5 12", T));
                c.Add(AccentStrokePath("M 2.6 13.6 L 5 11.2 L 7.4 13.6", T));
                break;

            case "warp-bloat":
                c.Add(SoftEllipse(12, 12, 4, 4));
                c.Add(StrokeCircle(12, 12, 4, T));
                c.Add(AccentStrokePath("M 12 6 V 2.5 M 10.2 4.2 L 12 2.5 L 13.8 4.2 M 12 18 V 21.5 M 10.2 19.8 L 12 21.5 L 13.8 19.8 M 6 12 H 2.5 M 4.2 10.2 L 2.5 12 L 4.2 13.8 M 18 12 H 21.5 M 19.8 10.2 L 21.5 12 L 19.8 13.8", 1.6));
                break;

            case "warp-pucker":
                c.Add(SoftEllipse(12, 12, 2.6, 2.6));
                c.Add(StrokeCircle(12, 12, 2.6, T));
                c.Add(AccentStrokePath("M 12 2.5 V 7 M 10.2 5.3 L 12 7 L 13.8 5.3 M 12 21.5 V 17 M 10.2 18.7 L 12 17 L 13.8 18.7 M 2.5 12 H 7 M 5.3 10.2 L 7 12 L 5.3 13.8 M 21.5 12 H 17 M 18.7 10.2 L 17 12 L 18.7 13.8", 1.6));
                break;

            case "warp-reconstruct":
                c.Add(StrokePath("M 5 12 A 7 7 0 1 0 7.1 7 M 7.4 3.2 V 7.2 H 3.4", T));
                c.Add(AccentStrokePath("M 9.5 12 H 14.5 M 12 9.5 V 14.5", T));
                break;

            case "warp-freeze":
                c.Add(StrokePath("M 12 3 V 21 M 4.2 7.5 L 19.8 16.5 M 4.2 16.5 L 19.8 7.5 M 9.8 4.6 L 12 6.6 L 14.2 4.6 M 9.8 19.4 L 12 17.4 L 14.2 19.4", T));
                c.Add(AccentDot(12, 12, 2.2));
                break;

            case "warp-thaw":
                c.Add(StrokePath("M 12 3 V 10 M 4.2 7.5 L 10 10.8 M 19.8 7.5 L 14 10.8 M 9.8 4.6 L 12 6.6 L 14.2 4.6", T));
                c.Add(AccentPath("M 12 12.5 C 13.6 14.6 15 16.3 15 17.8 A 3 3 0 0 1 9 17.8 C 9 16.3 10.4 14.6 12 12.5 Z"));
                break;

            case "smudge":
                c.Add(SoftPath("M 3.5 17 C 7 13.5 11 19.5 14.5 15.5 C 16.5 13.2 18.5 13.8 20.5 15 V 19 C 18.5 17.8 16.8 17.6 15.2 19.2 C 11 23 7.2 16.8 3.5 20.5 Z"));
                c.Add(StrokePath("M 3.5 17 C 7 13.5 11 19.5 14.5 15.5 C 16.5 13.2 18.5 13.8 20.5 15", T));
                c.Add(AccentStrokePath("M 9 10.5 L 15.5 4 A 1.8 1.8 0 0 1 18 6.5 L 11.5 13 C 10.5 14 8 14 7.5 13.5 C 7 13 7 11.5 9 10.5 Z", T));
                break;

            case "brush-soft":
                c.Add(SoftEllipse(12, 12, 8.5, 8.5));
                c.Add(DashedEllipse(12, 12, 8.5, 8.5, 1.4));
                c.Add(AccentDot(12, 12, 4.2));
                break;

            case "brush-image":
                c.Add(StrokeRect(4, 4, 16, 16, 2.5, T));
                c.Add(AccentPath("M 6.5 17.5 L 10.5 12 L 13.2 15.2 L 15 13 L 17.5 17.5 Z"));
                c.Add(AccentDot(15, 8.5, 1.6));
                break;

            case "splatter":
                c.Add(AccentPath("M 9 6.5 C 12.6 5.6 15.2 8.4 14.4 11.6 C 13.8 14.4 10.4 15.6 8 14.2 C 5.4 12.6 5.6 7.4 9 6.5 Z"));
                c.Add(StrokePath("M 14.4 11.6 C 16.4 13.4 18.8 15.4 20.5 18.5", T));
                c.Add(FillDot(18.5, 6.2, 1.6));
                c.Add(FillDot(4.6, 17.6, 1.4));
                c.Add(FillDot(11.2, 19.4, 1.9));
                c.Add(FillDot(20, 11, 1.1));
                break;

            case "grid-warp":
                c.Add(StrokePath("M 3.5 4 C 9 6 15 2 20.5 4 M 3.5 12 C 9 14.5 15 9.5 20.5 12 M 3.5 20 C 9 22 15 18 20.5 20 M 3.5 4 C 5.5 9 1.5 15 3.5 20 M 12 4 C 14.5 9 9.5 15 12 20 M 20.5 4 C 22.5 9 18.5 15 20.5 20", 1.5));
                c.Add(AccentDot(12, 12, 2.4));
                break;

            default:
                c.Add(StrokePath("M 5 12 H 19 M 12 5 V 19", 2.0));
                break;
        }

        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            Stretch = Stretch.Uniform,
        };
    }

    // Action icons render at 12–14 px, so they use a heavier 2.0 stroke and simpler silhouettes.
    private const double A = 2.0;

    public static Control CreateActionIcon(string name, double size = 14)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        var c = canvas.Children;
        switch (name)
        {
            case "add":
                c.Add(StrokePath("M 12 5 V 19 M 5 12 H 19", A));
                break;
            case "folder":
                c.Add(StrokePath("M 3.5 18 V 6.5 A 1.5 1.5 0 0 1 5 5 H 9.5 L 12 8 H 19 A 1.5 1.5 0 0 1 20.5 9.5 V 18 A 1.5 1.5 0 0 1 19 19.5 H 5 A 1.5 1.5 0 0 1 3.5 18 Z", A));
                break;
            case "mask":
                c.Add(StrokeRect(3.5, 5, 17, 14, 2.5, A));
                c.Add(FillDot(12, 12, 4));
                break;
            case "lock":
                c.Add(StrokeRect(5.5, 11, 13, 9, 2, A));
                c.Add(StrokePath("M 8.5 11 V 8 A 3.5 3.5 0 0 1 15.5 8 V 11", A));
                break;
            case "minus":
                c.Add(StrokePath("M 5 12 H 19", A));
                break;
            case "more-options":
                // Double chevron: more of the bar continues to the right.
                c.Add(StrokePath("M 6.5 7 L 11.5 12 L 6.5 17 M 12.5 7 L 17.5 12 L 12.5 17", A));
                break;
            case "reset-value":
                // Counter-clockwise arrow: a three-quarter arc with its head at the top left.
                c.Add(StrokePath("M 6.5 8.5 A 7.5 7.5 0 1 1 5 13.5 M 6.5 3.5 V 8.5 H 11.5", A));
                break;
            case "duplicate":
                c.Add(StrokeRect(8.5, 8.5, 12, 12, 2.5, A));
                c.Add(StrokePath("M 15.5 8.5 V 6 A 2.5 2.5 0 0 0 13 3.5 H 6 A 2.5 2.5 0 0 0 3.5 6 V 13 A 2.5 2.5 0 0 0 6 15.5 H 8.5", A));
                break;
            case "delete":
                c.Add(StrokePath("M 4 6.5 H 20 M 9.5 6.5 V 4.8 A 1.3 1.3 0 0 1 10.8 3.5 H 13.2 A 1.3 1.3 0 0 1 14.5 4.8 V 6.5 M 6 6.5 L 7 18.8 A 1.8 1.8 0 0 0 8.8 20.5 H 15.2 A 1.8 1.8 0 0 0 17 18.8 L 18 6.5 M 10 10.5 V 16.5 M 14 10.5 V 16.5", A));
                break;
            case "merge-down":
                c.Add(StrokePath("M 12 3.5 V 13 M 8 9.5 L 12 13.5 L 16 9.5 M 4.5 16.5 L 12 20.5 L 19.5 16.5", A));
                break;
            case "move-up":
                c.Add(StrokePath("M 12 19.5 V 4.5 M 6.5 10 L 12 4.5 L 17.5 10", A));
                break;
            case "move-down":
                c.Add(StrokePath("M 12 4.5 V 19.5 M 6.5 14 L 12 19.5 L 17.5 14", A));
                break;
            case "properties":
                c.Add(StrokePath("M 4 6.5 H 20 M 4 12 H 20 M 4 17.5 H 20", A));
                c.Add(KnobDot(15, 6.5));
                c.Add(KnobDot(8.5, 12));
                c.Add(KnobDot(14, 17.5));
                break;
            case "swap":
                c.Add(StrokePath("M 7.5 3.5 L 4 7 L 7.5 10.5 M 4 7 H 15.5 A 4.5 4.5 0 0 1 20 11.5 M 16.5 20.5 L 20 17 L 16.5 13.5 M 20 17 H 8.5 A 4.5 4.5 0 0 1 4 12.5", A));
                break;
            case "reset":
                // Default colours: a filled (primary) well over an outlined (secondary) one.
                c.Add(StrokeRect(9.5, 9.5, 11, 11, 2.5, A));
                c.Add(FillRect(3.5, 3.5, 11, 11, 2.5));
                break;
            case "layers":
                c.Add(StrokePath("M 12 3 L 21 7.5 L 12 12 L 3 7.5 Z M 3 12 L 12 16.5 L 21 12 M 3 16.5 L 12 21 L 21 16.5", A));
                break;
            case "history":
                c.Add(StrokePath("M 4 12 A 8 8 0 1 0 6.4 6.3 M 6.6 2.6 V 6.4 H 2.8 M 12 7.5 V 12 L 15 14", A));
                break;
            case "colors":
                c.Add(StrokePath("M 12 3.5 C 7 3.5 3.5 7 3.5 11.8 C 3.5 15.5 6.2 17.5 8.8 17.5 C 10.2 17.5 10.8 18.3 10.8 19.3 C 10.8 20.2 11.5 20.8 12.6 20.8 C 17 20.8 20.5 17 20.5 12 C 20.5 7 17 3.5 12 3.5 Z", A));
                c.Add(AccentDot(8.3, 9.6, 1.7));
                c.Add(FillDot(12.2, 7.6, 1.6));
                c.Add(FillDot(16, 10.2, 1.6));
                break;
            case "open":
                c.Add(StrokePath("M 3.5 18.5 V 6 A 1.5 1.5 0 0 1 5 4.5 H 9.5 L 11.5 7 H 18.5 A 1.5 1.5 0 0 1 20 8.5 V 10 M 3.5 18.5 L 6.3 11.4 A 1.5 1.5 0 0 1 7.7 10.5 H 20.6 A 1 1 0 0 1 21.5 11.9 L 19 18.5 Z", A));
                break;
            case "save":
                c.Add(StrokePath("M 4 6 A 2 2 0 0 1 6 4 H 16.5 L 20 7.5 V 18 A 2 2 0 0 1 18 20 H 6 A 2 2 0 0 1 4 18 Z M 8 4 V 8.5 H 15 V 4 M 7.5 20 V 14 H 16.5 V 20", A));
                break;
            case "curve-spline":
                c.Add(StrokePath("M 4 20 C 9 20 9 4 20 4", A));
                break;
            case "curve-linear":
                c.Add(StrokePath("M 4 20 L 10 11 L 14 14 L 20 4", A));
                break;
            case "curve-pencil":
                c.Add(StrokePath("M 4.5 15.5 L 14.5 5.5 A 2 2 0 0 1 17.3 5.5 L 18.5 6.7 A 2 2 0 0 1 18.5 9.5 L 8.5 19.5 L 4 20 Z M 12.5 7.5 L 16.5 11.5", A));
                break;
            case "grid-fewer":
                c.Add(StrokeRect(3.5, 3.5, 17, 17, 2, A));
                c.Add(StrokePath("M 12 3.5 V 20.5 M 3.5 12 H 20.5", A));
                break;
            case "grid-more":
                c.Add(StrokeRect(3.5, 3.5, 17, 17, 2, A));
                c.Add(StrokePath("M 9.2 3.5 V 20.5 M 14.8 3.5 V 20.5 M 3.5 9.2 H 20.5 M 3.5 14.8 H 20.5", 1.5));
                break;
            case "undo":
                c.Add(StrokePath("M 9 13.5 L 4 8.5 L 9 3.5 M 4 8.5 H 14.5 A 5.5 5.5 0 0 1 14.5 19.5 H 11", A));
                break;
            case "redo":
                c.Add(StrokePath("M 15 13.5 L 20 8.5 L 15 3.5 M 20 8.5 H 9.5 A 5.5 5.5 0 0 0 9.5 19.5 H 13", A));
                break;
            case "theme":
                c.Add(StrokeCircle(12, 12, 8.5, A));
                c.Add(FillPath("M 12 3.5 A 8.5 8.5 0 0 1 12 20.5 Z"));
                break;
            case "zoom-in":
                c.Add(StrokeCircle(10.5, 10.5, 6.8, A));
                c.Add(StrokePath("M 15.6 15.6 L 20.5 20.5 M 10.5 7.8 V 13.2 M 7.8 10.5 H 13.2", A));
                break;
            case "zoom-out":
                c.Add(StrokeCircle(10.5, 10.5, 6.8, A));
                c.Add(StrokePath("M 15.6 15.6 L 20.5 20.5 M 7.8 10.5 H 13.2", A));
                break;
            case "zoom-fit":
                c.Add(StrokePath("M 4 9 V 5.5 A 1.5 1.5 0 0 1 5.5 4 H 9 M 15 4 H 18.5 A 1.5 1.5 0 0 1 20 5.5 V 9 M 20 15 V 18.5 A 1.5 1.5 0 0 1 18.5 20 H 15 M 9 20 H 5.5 A 1.5 1.5 0 0 1 4 18.5 V 15", A));
                c.Add(StrokeRect(9, 9, 6, 6, 1.2, A));
                break;
            case "close":
                c.Add(StrokePath("M 6.5 6.5 L 17.5 17.5 M 17.5 6.5 L 6.5 17.5", A));
                break;
            case "eye":
                c.Add(StrokePath("M 2.5 12 C 5 7.2 8.3 5.5 12 5.5 C 15.7 5.5 19 7.2 21.5 12 C 19 16.8 15.7 18.5 12 18.5 C 8.3 18.5 5 16.8 2.5 12 Z", A));
                c.Add(StrokeCircle(12, 12, 3, A));
                break;
            case "logo":
                var bg = new Rectangle
                {
                    Width = 22,
                    Height = 22,
                    RadiusX = 5.2,
                    RadiusY = 5.2,
                    Fill = new LinearGradientBrush
                    {
                        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                        GradientStops = { new GradientStop(Color.Parse("#18D8F0"), 0), new GradientStop(Color.Parse("#0284C7"), 1) },
                    },
                };
                Canvas.SetLeft(bg, 1);
                Canvas.SetTop(bg, 1);
                canvas.Children.Add(bg);
                var card = new Path
                {
                    Data = Geometry.Parse("M 7.5 4.2 H 15 L 18 7.2 V 18.2 Q 18 19.8 16.4 19.8 H 7.6 Q 6 19.8 6 18.2 V 5.8 Q 6 4.2 7.5 4.2 Z"),
                    Fill = Brushes.White,
                };
                canvas.Children.Add(card);
                canvas.Children.Add(new Path
                {
                    Data = Geometry.Parse("M 15 4.2 V 7.2 H 18 Z"),
                    Fill = new SolidColorBrush(Color.Parse("#E2E8F0")),
                });
                canvas.Children.Add(new Path
                {
                    Data = Geometry.Parse("M 11.4 10.6 L 15.2 6.8 C 15.6 6.4 16.1 6.9 15.7 7.3 L 12 11.2 Z"),
                    Fill = new SolidColorBrush(Color.Parse("#1E2430")),
                });
                canvas.Children.Add(new Path
                {
                    Data = Geometry.Parse("M 8.6 12.6 Q 11 13.8 14.8 12.1"),
                    Stroke = new SolidColorBrush(Color.Parse("#0284C7")),
                    StrokeThickness = 1.5,
                    StrokeLineCap = PenLineCap.Round,
                });
                canvas.Children.Add(new Path
                {
                    Data = Geometry.Parse("M 8.2 14.3 V 18 H 10.9"),
                    Stroke = new SolidColorBrush(Color.Parse("#1E2430")),
                    StrokeThickness = 1.6,
                    StrokeLineCap = PenLineCap.Square,
                });
                canvas.Children.Add(new Path
                {
                    Data = Geometry.Parse("M 12.5 14.3 L 15.6 18 M 15.6 14.3 L 12.5 18"),
                    Stroke = new SolidColorBrush(Color.Parse("#0284C7")),
                    StrokeThickness = 1.6,
                    StrokeLineCap = PenLineCap.Round,
                });
                break;
        }
        return new Viewbox
        {
            Width = size,
            Height = size,
            Child = canvas,
            Stretch = Stretch.Uniform,
        };
    }

    private static Rectangle StrokeRect(double x, double y, double w, double h, double r, double thickness)
    {
        var rect = new Rectangle { Width = w, Height = h, RadiusX = r, RadiusY = r, StrokeThickness = thickness, StrokeJoin = PenLineJoin.Round };
        rect.Classes.Add("icon-stroke");
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        return rect;
    }

    private static Rectangle FillRect(double x, double y, double w, double h, double r)
    {
        var rect = new Rectangle { Width = w, Height = h, RadiusX = r, RadiusY = r };
        rect.Classes.Add("icon-fill");
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        return rect;
    }

    private static Ellipse StrokeCircle(double cx, double cy, double r, double thickness)
    {
        var e = new Ellipse { Width = r * 2, Height = r * 2, StrokeThickness = thickness };
        e.Classes.Add("icon-stroke");
        Canvas.SetLeft(e, cx - r);
        Canvas.SetTop(e, cy - r);
        return e;
    }

    /// <summary>Slider knob: a ring punched out of the track by the panel colour.</summary>
    private static Ellipse KnobDot(double cx, double cy)
    {
        var e = new Ellipse { Width = 5.6, Height = 5.6, StrokeThickness = A };
        e.Classes.Add("icon-stroke");
        e.Classes.Add("icon-knob");
        Canvas.SetLeft(e, cx - 2.8);
        Canvas.SetTop(e, cy - 2.8);
        return e;
    }

    /// <summary>Accent-to-clear gradient swatch for the Gradient tool, fading from bottom-left to top-right.</summary>
    private static Rectangle GradientRect(double x, double y, double w, double h, double r)
    {
        var rect = new Rectangle
        {
            Width = w,
            Height = h,
            RadiusX = r,
            RadiusY = r,
            Fill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#60A5FA"), 0.1), new GradientStop(Color.Parse("#0060A5FA"), 0.9) },
            },
        };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        return rect;
    }

    private static Path StrokePath(string data, double thickness)
    {
        var p = new Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
        };
        p.Classes.Add("icon-stroke");
        return p;
    }

    private static Path AccentStrokePath(string data, double thickness)
    {
        var p = new Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
        };
        p.Classes.Add("icon-accent-stroke");
        return p;
    }

    private static Path DashedPath(string data, double thickness = 1.85)
    {
        var p = new Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeDashArray = new AvaloniaList<double> { 1.4, 1.6 },
        };
        p.Classes.Add("icon-stroke");
        return p;
    }

    private static Path FillPath(string data)
    {
        var p = new Path { Data = Geometry.Parse(data) };
        p.Classes.Add("icon-fill");
        return p;
    }

    private static Path AccentPath(string data)
    {
        var p = new Path { Data = Geometry.Parse(data) };
        p.Classes.Add("icon-accent");
        return p;
    }

    private static Path SoftPath(string data)
    {
        var p = new Path { Data = Geometry.Parse(data) };
        p.Classes.Add("icon-soft");
        return p;
    }

    private static Rectangle SoftRect(double x, double y, double w, double h, double r)
    {
        var rect = new Rectangle { Width = w, Height = h, RadiusX = r, RadiusY = r };
        rect.Classes.Add("icon-soft");
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        return rect;
    }

    private static Rectangle DashedRect(double x, double y, double w, double h, double r, double thickness = 1.85)
    {
        var rect = new Rectangle
        {
            Width = w,
            Height = h,
            RadiusX = r,
            RadiusY = r,
            StrokeThickness = thickness,
            StrokeDashArray = new AvaloniaList<double> { 1.4, 1.6 },
        };
        rect.Classes.Add("icon-stroke");
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        return rect;
    }

    private static Ellipse SoftEllipse(double cx, double cy, double rx, double ry)
    {
        var e = new Ellipse { Width = rx * 2, Height = ry * 2 };
        e.Classes.Add("icon-soft");
        Canvas.SetLeft(e, cx - rx);
        Canvas.SetTop(e, cy - ry);
        return e;
    }

    private static Ellipse DashedEllipse(double cx, double cy, double rx, double ry, double thickness = 1.85)
    {
        var e = new Ellipse
        {
            Width = rx * 2,
            Height = ry * 2,
            StrokeThickness = thickness,
            StrokeDashArray = new AvaloniaList<double> { 1.4, 1.6 },
        };
        e.Classes.Add("icon-stroke");
        Canvas.SetLeft(e, cx - rx);
        Canvas.SetTop(e, cy - ry);
        return e;
    }

    private static Ellipse AccentDot(double cx, double cy, double r)
    {
        var e = new Ellipse { Width = r * 2, Height = r * 2 };
        e.Classes.Add("icon-accent");
        Canvas.SetLeft(e, cx - r);
        Canvas.SetTop(e, cy - r);
        return e;
    }

    private static Ellipse FillDot(double cx, double cy, double r)
    {
        var e = new Ellipse { Width = r * 2, Height = r * 2 };
        e.Classes.Add("icon-fill");
        Canvas.SetLeft(e, cx - r);
        Canvas.SetTop(e, cy - r);
        return e;
    }
}
