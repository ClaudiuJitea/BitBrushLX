// Outline Object — BitBrushLX port of pyrochild's "Outline Object" effect for Paint.NET
// (reverse-engineered with ilspycmd).
//
// The original blurs the picture with Paint.NET's Gaussian Blur (radius = Width), or with its Motion Blur when
// "Angled" is on (distance Width, or 2·Width centred when "Both Sides" is on). The blurred alpha becomes the
// alpha of a solid outline colour, A = clamp(blurA · (256 − Softness)), and the original picture is then
// composited over that outline with the chosen blend op (outline = bottom, picture = top).
//
// The blurs and blend ops are the PDN-exact transcriptions in ../Common/PdnCompat.cs. The colour starts as the
// primary palette colour and is used opaque, as the original's colour wheel (no alpha slider) did.
//
// Deviation: the original's outline loop runs "for (i = startIndex; i < length; i++)" instead of up to
// startIndex + length, so with Paint.NET's tiled multi-threaded rendering some tiles kept the raw blur. That
// render-order-dependent glitch is not reproduced; every pixel gets its outline.

using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using BitBrush.Plugins.Ports.Common;

namespace BitBrush.Plugins.Ports.OutlineObject;

public sealed class OutlineObjectPlugin : IEffectPlugin
{
    public string Id => "ports.outlineobject";
    public string Name => "Outline Object";
    public string Version => "1.1.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new OutlineObjectEffect() };
}

/// <summary>Draws a soft outline in a solid colour around the opaque parts of a layer.</summary>
public sealed class OutlineObjectEffect : EffectBase
{
    /// <summary>UserBlendOps type names with "BlendOp" removed, as the original's drop-down shows them.</summary>
    private static readonly string[] BlendNames =
    {
        "Normal", "Multiply", "Additive", "ColorBurn", "ColorDodge", "Reflect", "Glow", "Overlay",
        "Difference", "Negation", "Lighten", "Darken", "Screen", "Xor",
    };

    public OutlineObjectEffect()
    {
        Add(EffectProperty.Int("Width", "Width", 2, 1, 100));
        Add(EffectProperty.Int("Softness", "Softness", 127, 0, 255));
        Add(EffectProperty.PaletteColorProperty("Color", "Color", PaletteColor.Primary));
        Add(EffectProperty.Angle("Angle", "Angle", 0.0));
        Add(EffectProperty.Bool("UseAngle", "Angled", false));
        Add(EffectProperty.Bool("CenteredAngle", "Both Sides", false));
        Add(EffectProperty.Enum("BlendOp", "Blend Mode", 0, BlendNames));
    }

    public override string Id => "port.outlineobject";
    public override string Name => "Outline Object";
    public override string Category => "Object";
    public override string Description => "Draws a soft outline in a solid colour around the opaque parts of a layer.";

    public override void Render(EffectRenderRequest request)
    {
        Surface src = request.Source;
        Surface dst = request.Destination;
        RectI rect = request.Roi.Intersect(src.Bounds);
        if (rect.IsEmpty) return;

        EffectConfig config = request.Config;
        int width = config.GetInt("Width");
        int softness = config.GetInt("Softness");
        ColorBgra color = config.GetColor("Color").WithAlpha(255);
        double angle = config.GetDouble("Angle");
        bool useAngle = config.GetBool("UseAngle");
        bool centered = config.GetBool("CenteredAngle");
        var mode = (Pdn.BlendMode)Math.Clamp(config.GetInt("BlendOp"), 0, BlendNames.Length - 1);

        if (!useAngle) Pdn.GaussianBlur(src, dst, rect, width, request.CancellationToken);
        else Pdn.MotionBlur(src, dst, rect, angle, (centered ? 2 : 1) * width, centered, request.CancellationToken);
        request.Progress?.Report(0.8);

        int stride = src.Width;
        Parallel.For(rect.Y, rect.Bottom, y =>
        {
            int row = y * stride;
            for (int x = rect.X; x < rect.Right; x++)
            {
                byte a = dst.Pixels[row + x].A;
                var outline = color.WithAlpha(Pdn.ClampToByte(a * (256 - softness)));
                dst.Pixels[row + x] = Pdn.BlendOp(mode, outline, src.Pixels[row + x]);
            }
        });
        request.Progress?.Report(1.0);
    }
}
