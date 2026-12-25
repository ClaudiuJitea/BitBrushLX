using BitBrush.Core;
using BitBrush.Imaging;
using PluginsBitBrushLX.Shared;
using SkiaSharp;

namespace PluginsBitBrushLX.DpyPack.Effects;

/// <summary>Shared settings of the text effects: font drop-down, pixel size, style and palette colour.</summary>
public abstract class DpyTextEffect : EffectBase
{
    public override string Category => "Text";

    protected void AddFont(int size, int min, int max, bool styles = true)
    {
        Add(SkiaText.FontProperty());
        Add(EffectProperty.Int("FontSize", "Font size", size, min, max, "px"));
        if (!styles) return;
        Add(EffectProperty.Bool("Bold", "Bold", false));
        Add(EffectProperty.Bool("Italic", "Italic", false));
    }

    protected void AddColor(string display = "Color") =>
        Add(EffectProperty.PaletteColorProperty("Color", display, PaletteColor.Primary));

    protected static SKPaint FontPaint(EffectRenderRequest r, double size) => SkiaText.Paint(
        SkiaText.Family(r.Config), size, r.Config.GetBool("Bold"), r.Config.GetBool("Italic"), r.Config.GetColor("Color"));
}

/// <summary>Circle Text: the characters of a line of text placed around a circle or an arc.</summary>
public sealed class CircleTextEffect : DpyTextEffect
{
    public CircleTextEffect()
    {
        Add(EffectProperty.Text("Text", "Text", "Text around a circle • "));
        AddFont(32, 6, 288);
        AddColor();
        Add(EffectProperty.Point("Center", "Center", 0, 0, PointSpace.Centered));
        Add(EffectProperty.Int("Radius", "Radius", 150, 0, 2000, "px"));
        Add(EffectProperty.Double("ArcAngle", "Angle of arc", 360.0, 1.0, 360.0, 0.1, "°"));
        Add(EffectProperty.Angle("StartAngle", "Angle of start", 0, -180, 180));
        Add(EffectProperty.Bool("Clockwise", "Clockwise", true));
        Add(EffectProperty.Int("Adjust", "Fine adjustment", 0, -100, 100));
    }

    public override string Id => "pluginsbitbrushlx.dpy.circletext";
    public override string Name => "Circle Text";
    public override string Description => "Writes text around a circle or along an arc, clockwise or anticlockwise.";

    public override void Render(EffectRenderRequest request)
    {
        CopySource(request);
        string text = request.Config.GetString("Text");
        if (text.Length == 0) return;
        var (cx, cy) = SkiaText.Place(request.Config.GetPoint("Center"), request.Roi);
        bool clockwise = request.Config.GetBool("Clockwise");
        int radius = request.Config.GetInt("Radius");
        double arc = request.Config.GetDouble("ArcAngle");
        double start = request.Config.GetDouble("StartAngle");
        int adjust = request.Config.GetInt("Adjust");
        float step = (float)(arc / text.Length);

        SkiaText.Draw(request.Destination, request.Roi, canvas =>
        {
            using var paint = FontPaint(request, request.Config.GetInt("FontSize"));
            float height = SkiaText.LineHeight(paint);
            canvas.Translate(cx, cy);
            // As in the original: the last character is placed first, stepping back around the arc.
            canvas.RotateDegrees(clockwise ? (float)(start + arc) : -(float)(start + arc));
            for (int i = 0; i < text.Length; i++)
            {
                request.CancellationToken.ThrowIfCancellationRequested();
                string ch = text[text.Length - i - 1].ToString();
                float width = SkiaText.Measure(paint, ch);
                canvas.RotateDegrees(clockwise ? -step : step);
                SkiaText.DrawTop(canvas, ch, adjust - width / 2, clockwise ? -height / 2 - radius : -height / 2 + radius, paint);
            }
        });
    }
}

/// <summary>
/// RotateText (and RotateTextSUI, its three-line copy): up to four lines of text, each with its own
/// sideways offset, rotated as a block about a chosen point.
/// </summary>
public sealed class RotateTextEffect : DpyTextEffect
{
    public RotateTextEffect()
    {
        for (int i = 1; i <= 4; i++)
        {
            Add(EffectProperty.Text($"Text{i}", $"Line {i}", i == 1 ? "Rotated text" : ""));
            Add(EffectProperty.Int($"Move{i}", $"Line {i} offset", 0, -500, 500, "px"));
        }
        AddFont(40, 6, 288);
        Add(EffectProperty.Int("Pitch", "Line gap", 0, 0, 288, "px"));
        AddColor();
        Add(EffectProperty.Point("Center", "Center", 0, 0, PointSpace.Centered));
        Add(EffectProperty.Angle("Angle", "Angle", 45, -180, 180));
    }

    public override string Id => "pluginsbitbrushlx.dpy.rotatetext";
    public override string Name => "Rotate Text";
    public override string Description => "Draws up to four lines of text, each with its own offset, rotated as a block around a chosen point.";

    public override void Render(EffectRenderRequest request)
    {
        CopySource(request);
        var lines = new List<(string Text, int Move)>();
        for (int i = 1; i <= 4; i++) lines.Add((request.Config.GetString($"Text{i}"), request.Config.GetInt($"Move{i}")));
        int count = lines.FindLastIndex(l => l.Text.Length > 0) + 1;
        if (count == 0) return;
        var (cx, cy) = SkiaText.Place(request.Config.GetPoint("Center"), request.Roi);
        double angle = request.Config.GetDouble("Angle");
        int fontSize = request.Config.GetInt("FontSize");
        int lineStep = fontSize + request.Config.GetInt("Pitch");

        SkiaText.Draw(request.Destination, request.Roi, canvas =>
        {
            using var paint = FontPaint(request, fontSize);
            float left = float.MaxValue, right = float.MinValue;
            for (int i = 0; i < count; i++)
            {
                if (lines[i].Text.Length == 0) continue;
                left = Math.Min(left, lines[i].Move);
                right = Math.Max(right, lines[i].Move + SkiaText.Measure(paint, lines[i].Text));
            }
            float blockHeight = (count - 1) * lineStep + SkiaText.LineHeight(paint);
            // The block's centre sits on the chosen point and turns about it.
            canvas.Translate(cx, cy);
            canvas.RotateDegrees((float)-angle);
            canvas.Translate(-(left + right) / 2, -blockHeight / 2);
            for (int i = 0; i < count; i++)
                SkiaText.DrawTop(canvas, lines[i].Text, lines[i].Move, i * lineStep, paint);
        });
    }
}

/// <summary>SpiralText: repeated text winding round a point, moving inward and optionally shrinking.</summary>
public sealed class SpiralTextEffect : DpyTextEffect
{
    public SpiralTextEffect()
    {
        Add(EffectProperty.Text("Text", "Text", "Spiral text "));
        AddFont(28, 4, 288);
        Add(EffectProperty.Int("ReductionRatio", "Shrink font by", 0, 0, 288));
        Add(EffectProperty.Bool("ReverseReduction", "Reverse shrinking", false).DisabledIf("ReductionRatio", 0));
        AddColor();
        Add(EffectProperty.Point("Center", "Center", 0, 0, PointSpace.Centered));
        Add(EffectProperty.Int("Radius", "Radius", 150, 0, 2000, "px"));
        Add(EffectProperty.Int("Repeat", "Repeat", 3, 1, 100));
        Add(EffectProperty.Int("Division", "Characters per turn", 36, 1, 180));
        Add(EffectProperty.Int("Pitch", "Inward step (tenths of a px per character)", 6, 0, 100));
        Add(EffectProperty.Angle("StartAngle", "Angle of start", 0, -180, 180));
        Add(EffectProperty.Bool("Clockwise", "Clockwise", true));
        Add(EffectProperty.Int("Adjust", "Fine adjustment", 0, -100, 100));
    }

    public override string Id => "pluginsbitbrushlx.dpy.spiraltext";
    public override string Name => "Spiral Text";
    public override string Description => "Winds repeated text in a spiral around a point, stepping inward and optionally shrinking as it goes.";

    public override void Render(EffectRenderRequest request)
    {
        CopySource(request);
        string text = request.Config.GetString("Text");
        if (text.Length == 0) return;
        int fontSize = request.Config.GetInt("FontSize");
        int reduction = request.Config.GetInt("ReductionRatio");
        bool reverse = request.Config.GetBool("ReverseReduction");
        var (cx, cy) = SkiaText.Place(request.Config.GetPoint("Center"), request.Roi);
        bool clockwise = request.Config.GetBool("Clockwise");
        int radius = request.Config.GetInt("Radius");
        int division = request.Config.GetInt("Division");
        int pitch = request.Config.GetInt("Pitch");
        float start = (float)request.Config.GetDouble("StartAngle");
        int adjust = request.Config.GetInt("Adjust");
        string repeated = string.Concat(Enumerable.Repeat(text, Math.Max(1, request.Config.GetInt("Repeat"))));
        float step = 360f / division;
        // The original's shrink: one pixel less every (size - ratio) characters, the ratio kept below the size.
        double shrinkEvery = fontSize - Math.Min(reduction, fontSize - 1);

        SkiaText.Draw(request.Destination, request.Roi, canvas =>
        {
            canvas.Translate(cx, cy);
            canvas.RotateDegrees(clockwise ? start - step : step - start);
            for (int i = 0; i < repeated.Length; i++)
            {
                request.CancellationToken.ThrowIfCancellationRequested();
                int size = reduction == 0 ? fontSize
                    : (int)(fontSize - (reverse ? repeated.Length - i : i) / shrinkEvery);
                using var paint = FontPaint(request, Math.Max(1, size));
                string ch = repeated[i].ToString();
                float width = SkiaText.Measure(paint, ch);
                float height = SkiaText.LineHeight(paint);
                int inward = i * pitch / 10;
                canvas.RotateDegrees(clockwise ? step : -step);
                SkiaText.DrawTop(canvas, ch, adjust - width / 2,
                    clockwise ? -height / 2 - radius + inward : -height / 2 + radius - inward, paint);
            }
        });
    }
}

/// <summary>
/// WaveText (and WaveTextSUI, its copy without bold and italic): repeated text riding a sine wave, with
/// growing ("sound wave") or mirrored amplitude and font sizes.
/// </summary>
public sealed class WaveTextEffect : DpyTextEffect
{
    public WaveTextEffect()
    {
        Add(EffectProperty.Text("Text", "Text", "Wave text "));
        AddFont(28, 2, 288);
        Add(EffectProperty.Int("ReductionRatio", "Shrink font by", 0, 0, 288));
        Add(EffectProperty.Bool("ReverseReduction", "Reverse shrinking", false).DisabledIf("ReductionRatio", 0));
        AddColor();
        Add(EffectProperty.Point("Center", "Start", -0.8, 0, PointSpace.Centered));
        Add(EffectProperty.Bool("ChangeXY", "Vertical (swap x and y)", false));
        Add(EffectProperty.Int("Repeat", "Repeat", 2, 1, 100));
        Add(EffectProperty.Int("XPitch", "Wavelength", 200, 0, 1000, "px"));
        Add(EffectProperty.Int("YPitch", "Wave height", 60, 0, 1000, "px"));
        Add(EffectProperty.Int("CharPitch", "Character spacing", 18, -100, 100, "px"));
        Add(EffectProperty.Angle("StartAngle", "Angle of start", 0, -90, 90));
        Add(EffectProperty.Bool("SoundWave", "Sound wave (growing height)", false));
        Add(EffectProperty.Bool("Symmetry", "Symmetry", false));
        Add(EffectProperty.Bool("Reverse", "Reverse", false));
    }

    public override string Id => "pluginsbitbrushlx.dpy.wavetext";
    public override string Name => "Wave Text";
    public override string Description => "Runs repeated text along a sine wave, with growing, mirrored or reversed wave height and font size.";

    public override void Render(EffectRenderRequest request)
    {
        CopySource(request);
        string text = request.Config.GetString("Text");
        if (text.Length == 0) return;
        int fontSize = request.Config.GetInt("FontSize");
        int reduction = request.Config.GetInt("ReductionRatio");
        bool reverseReduction = request.Config.GetBool("ReverseReduction");
        var (cx, cy) = SkiaText.Place(request.Config.GetPoint("Center"), request.Roi);
        bool changeXY = request.Config.GetBool("ChangeXY");
        int halfX = Math.Max(1, request.Config.GetInt("XPitch") / 2);
        int halfY = request.Config.GetInt("YPitch") / 2;
        int charPitch = request.Config.GetInt("CharPitch");
        // Degrees: the port added the setting to the radian phase unconverted.
        double startAngle = request.Config.GetDouble("StartAngle") * Math.PI / 180.0;
        bool soundWave = request.Config.GetBool("SoundWave");
        bool symmetry = request.Config.GetBool("Symmetry");
        bool reverse = request.Config.GetBool("Reverse");
        string repeated = string.Concat(Enumerable.Repeat(text, Math.Max(1, request.Config.GetInt("Repeat"))));
        int count = repeated.Length;
        int half = count / 2;
        double shrinkEvery = fontSize - Math.Min(reduction, fontSize - 1);

        // Distance (in characters) that drives the shrinking, and the wave height for character i.
        (int Steps, int Height) Shape(int i)
        {
            int steps, height;
            if (symmetry)
            {
                bool first = i < half;
                // The height grows toward the middle, or with Reverse toward both ends.
                int rise = reverse ? (first ? half - i : i - half) : (first ? i : count - i);
                height = halfY * 2 * rise / count;
                steps = reverseReduction ? (first ? i : count - i) : (first ? half - i : i - half);
            }
            else
            {
                height = halfY * (reverse ? count - i : i) / count;
                steps = reverseReduction != reverse ? count - i : i;
            }
            if (!soundWave) height = halfY;
            return (steps, Math.Max(0, height));
        }

        SkiaText.Draw(request.Destination, request.Roi, canvas =>
        {
            canvas.Translate(cx, cy);
            double phase = 0;
            for (int i = 0; i < count; i++)
            {
                request.CancellationToken.ThrowIfCancellationRequested();
                phase += charPitch;
                var (steps, height) = Shape(i);
                int size = reduction == 0 ? fontSize : Math.Clamp((int)(fontSize - steps / shrinkEvery), 1, fontSize);
                int wave = (int)(height * Math.Sin(Math.PI * phase / halfX + startAngle));
                using var paint = FontPaint(request, size);
                string ch = repeated[i].ToString();
                float width = SkiaText.Measure(paint, ch);
                float lineHeight = SkiaText.LineHeight(paint);
                int advance = (int)phase;
                if (changeXY)
                    SkiaText.DrawTop(canvas, ch, -lineHeight / 2 - wave, advance - width / 2, paint);
                else
                    SkiaText.DrawTop(canvas, ch, advance - width / 2, -lineHeight / 2 - wave, paint);
            }
        });
    }
}

/// <summary>
/// TextPlus: multi-line text set left, centred, right, justified or vertically, with spacing, indent,
/// character pitch, aspect ratio and rotation.
/// </summary>
public sealed class TextPlusEffect : DpyTextEffect
{
    public TextPlusEffect()
    {
        Add(EffectProperty.MultilineText("Text", "Text", "Text+\nSecond line"));
        Add(EffectProperty.Enum("Style", "Style", 0, "Left", "Center", "Right", "Justify", "Vertical", "Vertical, right to left"));
        AddFont(40, 1, 500);
        Add(EffectProperty.Double("AspectRatio", "Aspect ratio (width)", 1.0, 0.1, 10.0, 0.05));
        AddColor("Text color");
        Add(EffectProperty.Bool("LineSpacing", "Custom line spacing", false));
        Add(EffectProperty.Int("LineSpacingValue", "Line spacing", 60, -1000, 1000, "px").EnabledIf("LineSpacing", true));
        Add(EffectProperty.Bool("LineHead", "Indent each line", false));
        Add(EffectProperty.Int("LineHeadValue", "Indent per line", 0, -1000, 1000, "px").EnabledIf("LineHead", true));
        Add(EffectProperty.Bool("CharacterPitch", "Fixed character pitch", false));
        Add(EffectProperty.Int("CharacterPitchValue", "Character pitch", 40, -1000, 1000, "px").EnabledIf("CharacterPitch", true));
        Add(EffectProperty.Int("JustifyWidth", "Justify width", 400, -10000, 10000, "px").EnabledIf("Style", 3));
        Add(EffectProperty.Bool("CustomPosition", "Custom position", false));
        Add(EffectProperty.Int("PositionX", "X", 10, -9999, 9999, "px").EnabledIf("CustomPosition", true));
        Add(EffectProperty.Int("PositionY", "Y", 10, -9999, 9999, "px").EnabledIf("CustomPosition", true));
        Add(EffectProperty.Angle("Rotate", "Rotate", 0, -180, 180));
        Add(EffectProperty.Bool("ClearCanvas", "Clear the canvas first", false));
    }

    public override string Id => "pluginsbitbrushlx.dpy.textplus";
    public override string Name => "Text+";
    public override string Description => "Sets multi-line text left, centred, right, justified or vertically, with line spacing, indent, character pitch, aspect ratio and rotation.";

    public override void Render(EffectRenderRequest request)
    {
        var cfg = request.Config;
        int style = cfg.GetInt("Style");
        string text = cfg.GetString("Text");
        double fontSize = cfg.GetInt("FontSize");
        double aspect = Math.Max(0.01, cfg.GetDouble("AspectRatio"));
        bool pitchOn = cfg.GetBool("CharacterPitch");
        int charPitch = cfg.GetInt("CharacterPitchValue");
        int lineSpacing = cfg.GetBool("LineSpacing") ? cfg.GetInt("LineSpacingValue") : (int)(1.5 * fontSize);
        int lineHead = cfg.GetBool("LineHead") ? cfg.GetInt("LineHeadValue") : 0;
        int justifyWidth = cfg.GetInt("JustifyWidth");
        var bounds = request.Roi;

        CopySource(request);
        if (cfg.GetBool("ClearCanvas")) request.Destination.Fill(bounds, ColorBgra.Transparent);
        if (bounds.IsEmpty || text.Length == 0) return;

        // Default anchors are fractions of the selection; a custom position is pixels from its top-left
        // (top-right for right-to-left vertical text).
        float originX, originY;
        if (cfg.GetBool("CustomPosition"))
        {
            originX = style == 5 ? bounds.Right - cfg.GetInt("PositionX") : bounds.X + cfg.GetInt("PositionX");
            originY = bounds.Y + cfg.GetInt("PositionY");
        }
        else
        {
            double fx = style switch { 1 => 0.5, 2 or 5 => 0.95, _ => 0.05 };
            originX = (float)(bounds.X + Math.Round(fx * bounds.Width));
            originY = (float)(bounds.Y + Math.Round(0.05 * bounds.Height));
        }
        string[] lines = SkiaText.Lines(text);

        SkiaText.Draw(request.Destination, bounds, canvas =>
        {
            using var paint = FontPaint(request, fontSize);
            float charStep = pitchOn ? charPitch : SkiaText.LineHeight(paint);
            canvas.Translate(originX, originY);
            // Rotate, then stretch: the aspect ratio widens the glyphs, not the rotated frame.
            canvas.RotateDegrees((float)cfg.GetDouble("Rotate"));
            canvas.Scale((float)aspect, 1);
            for (int li = 0; li < lines.Length; li++)
            {
                request.CancellationToken.ThrowIfCancellationRequested();
                string line = lines[li];
                float y = li * lineSpacing;
                float head = li * lineHead;
                switch (style)
                {
                    case 0:
                        if (!pitchOn) { SkiaText.DrawTop(canvas, line, head, y, paint); break; }
                        for (int i = 0; i < line.Length; i++)
                            SkiaText.DrawTopCentered(canvas, line[i].ToString(), head + i * charPitch, y, paint);
                        break;
                    case 1:
                        if (!pitchOn) { SkiaText.DrawTopCentered(canvas, line, head, y, paint); break; }
                        for (int i = 0; i < line.Length; i++)
                            SkiaText.DrawTopCentered(canvas, line[i].ToString(), head + (i - (line.Length - 1) / 2f) * charPitch, y, paint);
                        break;
                    case 2:
                        if (!pitchOn) { SkiaText.DrawTopRight(canvas, line, head, y, paint); break; }
                        for (int i = 0; i < line.Length; i++)
                            SkiaText.DrawTopCentered(canvas, line[line.Length - i - 1].ToString(), head - i * charPitch, y, paint);
                        break;
                    case 3:
                        for (int i = 0; i < line.Length; i++)
                        {
                            float x = line.Length == 1 ? justifyWidth / 2f : i * justifyWidth / (float)(line.Length - 1);
                            SkiaText.DrawTopCentered(canvas, line[i].ToString(), head + x, y, paint);
                        }
                        break;
                    default:
                    {
                        // Vertical: one character per row; columns run right (Vertical) or left (right to left).
                        float column = style == 4 ? li * lineSpacing : -li * lineSpacing - (float)fontSize / 2;
                        for (int i = 0; i < line.Length; i++)
                            SkiaText.DrawTopCentered(canvas, line[i].ToString(), column, head + i * charStep, paint);
                        break;
                    }
                }
            }
        });
    }
}

/// <summary>
/// Speech bubble: a rounded-rectangle, ellipse or cloud bubble with a tail, and its text centred inside.
/// The primary colour is the outline and text, the secondary colour the fill, as in the original.
/// </summary>
public sealed class SpeechBubbleEffect : DpyTextEffect
{
    public SpeechBubbleEffect()
    {
        Add(EffectProperty.MultilineText("Text", "Text", "Hello!"));
        Add(EffectProperty.Enum("Shape", "Shape", 0, "Rounded rectangle", "Ellipse", "Cloud", "None (text only)"));
        Add(EffectProperty.Enum("Direction", "Tail", 0, "Left, long", "Left, middle", "Left, short", "Right, long", "Right, middle", "Right, short", "None"));
        Add(EffectProperty.Point("Position", "Position", -0.5, -0.5, PointSpace.Centered));
        Add(EffectProperty.Int("Width", "Bubble width", 10, 1, 100));
        Add(EffectProperty.Int("Height", "Bubble height", 10, 1, 100));
        Add(EffectProperty.Int("OutlineWidth", "Outline width", 2, 0, 10, "px"));
        Add(EffectProperty.Enum("Style", "Writing", 0, "Horizontal", "Vertical columns"));
        AddFont(24, 6, 200, styles: false);
        Add(EffectProperty.Int("Interlinear", "Line spacing", 130, 48, 500, "%"));
        Add(EffectProperty.Int("TextX", "Text offset X", 0, -500, 500, "px"));
        Add(EffectProperty.Int("TextY", "Text offset Y", 0, -500, 500, "px"));
        Add(EffectProperty.PaletteColorProperty("BorderColor", "Outline and text color", PaletteColor.Primary));
        Add(EffectProperty.PaletteColorProperty("FillColor", "Fill color", PaletteColor.Secondary));
    }

    public override string Id => "pluginsbitbrushlx.dpy.speechbubble";
    public override string Name => "Speech Bubble";
    public override string Description => "Draws a speech bubble (rounded rectangle, ellipse or cloud) with a tail and your text centred inside.";

    public override void Render(EffectRenderRequest request)
    {
        CopySource(request);
        var cfg = request.Config;
        var bounds = request.Roi;
        if (bounds.IsEmpty) return;
        int shape = cfg.GetInt("Shape");
        int direction = cfg.GetInt("Direction");
        var (px, py) = SkiaText.Place(cfg.GetPoint("Position"), bounds);
        int u = cfg.GetInt("Width"), v = cfg.GetInt("Height");
        int outline = cfg.GetInt("OutlineWidth");
        int fontSize = cfg.GetInt("FontSize");
        ColorBgra border = cfg.GetColor("BorderColor");
        ColorBgra fillColor = cfg.GetColor("FillColor");
        string[] lines = SkiaText.Lines(cfg.GetString("Text"));

        // The original's grid: the bubble body is 16 x 12 units, the tail leaves its lower edge.
        float w16 = 16 * u, h12 = 12 * v;
        float tailX = direction <= 2 ? 0 : w16;
        float tailY = direction <= 2 ? 2 * v * (8 - direction) : 2 * v * (11 - direction);

        SkiaText.Draw(request.Destination, bounds, canvas =>
        {
            using var outer = new SKPaint { Color = SkiaText.ToSk(outline > 0 ? border : fillColor), IsAntialias = true };
            using var inner = new SKPaint { Color = SkiaText.ToSk(fillColor), IsAntialias = true };
            using var stroke = new SKPaint { Color = SkiaText.ToSk(border), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, outline) };
            canvas.Translate(px, py);

            // Outline = the body drawn in the outline colour, then the fill inset by the outline width.
            void Body(SKPaint paint, float inset)
            {
                switch (shape)
                {
                    case 0:
                        // The original's crossed rectangles with 4 x 4 unit corner ellipses: a rounded rectangle.
                        canvas.DrawRoundRect(new SKRect(inset, inset, w16 - inset, h12 - inset),
                            Math.Max(0, 2 * u - inset), Math.Max(0, 2 * v - inset), paint);
                        break;
                    case 1:
                        canvas.DrawOval(new SKRect(inset, inset, w16 - inset, h12 - inset), paint);
                        break;
                    case 2:
                        canvas.DrawOval(new SKRect(inset, inset, w16 - inset, 10 * v - inset), paint);
                        float left = direction <= 2 ? 0 : 2 * u;
                        canvas.DrawOval(new SKRect(left + inset, 4 * v + inset, left + 14 * u - inset, h12 - inset), paint);
                        break;
                }
            }

            if (shape != 3)
            {
                Body(outer, 0);
                if (direction != 6)
                {
                    using var tail = new SKPath();
                    tail.MoveTo(6 * u, 8 * v);
                    tail.LineTo(tailX, tailY);
                    tail.LineTo(10 * u, 8 * v);
                    tail.Close();
                    canvas.DrawPath(tail, inner);
                    if (outline > 0) canvas.DrawPath(tail, stroke);
                }
                Body(inner, outline);
            }

            using var paint = SkiaText.Paint(SkiaText.Family(cfg), fontSize, false, false, border);
            float lineStep = cfg.GetInt("Interlinear") * fontSize / 100f;
            float glyph = SkiaText.LineHeight(paint);
            float centerX = w16 / 2 + cfg.GetInt("TextX"), centerY = h12 / 2 + cfg.GetInt("TextY");
            if (cfg.GetInt("Style") == 1)
            {
                // Vertical columns, first column on the right.
                int longest = lines.Max(l => l.Length);
                float top = centerY - ((longest - 1) * glyph + glyph) / 2;
                float firstColumn = centerX + (lines.Length - 1) * lineStep / 2;
                for (int i = 0; i < lines.Length; i++)
                    for (int c = 0; c < lines[i].Length; c++)
                        SkiaText.DrawTopCentered(canvas, lines[i][c].ToString(), firstColumn - i * lineStep, top + c * glyph, paint);
            }
            else
            {
                float top = centerY - ((lines.Length - 1) * lineStep + glyph) / 2;
                for (int i = 0; i < lines.Length; i++)
                    SkiaText.DrawTopCentered(canvas, lines[i], centerX, top + i * lineStep, paint);
            }
        });
    }
}
