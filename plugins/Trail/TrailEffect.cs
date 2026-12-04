// Trail — BitBrushLX port of pyrochild's "Trail" effect for Paint.NET (reverse-engineered with ilspycmd).
//
// For each step from 0 out to Distance along Direction, a copy of the picture shifted by that step is put
// *behind* what is already there: the original calls NormalBlendOp.Apply(sample, existing), whose right-hand
// side is the top layer. On an opaque picture nothing therefore changes; the trail shows through transparent
// and translucent pixels, which is what an "Object" effect is for.
//
// Transcribed exactly: per-axis spacing/distance from |cos| and |sin|, the loop test x ≤ DistanceX && y ≤
// DistanceY, bounds tested against the whole picture, nearest sampling by truncation or Paint.NET's bilinear
// sample, and the fade A·(1 − step/DistanceX) truncated to a byte.

using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using BitBrush.Plugins.Ports.Common;

namespace BitBrush.Plugins.Ports.Trail;

public sealed class TrailPlugin : IEffectPlugin
{
    public string Id => "ports.trail";
    public string Name => "Trail";
    public string Version => "1.1.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new TrailEffect() };
}

/// <summary>Repeats an object behind itself along a direction, optionally fading the repeats out.</summary>
public sealed class TrailEffect : EffectBase
{
    public TrailEffect()
    {
        // Same order, ranges and defaults as the original's property collection.
        Add(EffectProperty.Int("Distance", "Distance", 25, 1, 500));
        Add(EffectProperty.Int("Spacing", "Spacing", 1, 1, 100));
        Add(EffectProperty.Angle("Direction", "Direction", 0.0, 0.0, 360.0));
        Add(EffectProperty.Bool("Fade", "Fade out", true));
        Add(EffectProperty.Bool("Bilinear", "High quality", true));
    }

    public override string Id => "port.trail";
    public override string Name => "Trail";
    public override string Category => "Object";
    public override string Description => "Repeats an object behind itself along a direction, optionally fading each repeat out.";

    public override void Render(EffectRenderRequest request)
    {
        Surface src = request.Source;
        Surface dst = request.Destination;
        RectI rect = request.Roi.Intersect(src.Bounds);
        if (rect.IsEmpty) return;

        EffectConfig config = request.Config;
        double direction = config.GetDouble("Direction") * Math.PI / 180.0;
        int distance = config.GetInt("Distance");
        int spacing = Math.Max(1, config.GetInt("Spacing"));
        bool fade = config.GetBool("Fade");
        bool bilinear = config.GetBool("Bilinear");

        double spacingX = spacing * Math.Abs(Math.Cos(direction));
        double spacingY = spacing * Math.Abs(Math.Sin(direction));
        double distanceX = distance * Math.Abs(Math.Cos(direction));
        double distanceY = distance * Math.Abs(Math.Sin(direction));
        int directionX = Math.Sign(Math.Cos(direction));
        int directionY = -Math.Sign(Math.Sin(direction));

        Pdn.CopyRect(src, dst, rect);
        int width = src.Width, height = src.Height;
        double num = 0.0, num2 = 0.0;
        while (num <= distanceX && num2 <= distanceY)
        {
            request.CancellationToken.ThrowIfCancellationRequested();
            float offsetX = -(float)num * directionX;
            float offsetY = -(float)num2 * directionY;
            // The original divides by DistanceX; cos never rounds to exactly zero for these angles, so this
            // stays finite, but guard it anyway.
            double fadeFactor = distanceX > 0 ? 1.0 - num / distanceX : 1.0;
            for (int y = rect.Y; y < rect.Bottom; y++)
            {
                float sy = y + offsetY;
                if (!(0 <= sy) || !(sy < height)) continue;
                int row = y * width;
                int srcRow = (int)sy * width;
                for (int x = rect.X; x < rect.Right; x++)
                {
                    float sx = x + offsetX;
                    if (!(0 <= sx) || !(sx < width)) continue;
                    ColorBgra sample = bilinear ? Pdn.GetBilinearSample(src, sx, sy) : src.Pixels[srcRow + (int)sx];
                    if (fade) sample = sample.WithAlpha((byte)(sample.A * fadeFactor));
                    dst.Pixels[row + x] = Pdn.BlendOp(Pdn.BlendMode.Normal, sample, dst.Pixels[row + x]);
                }
            }
            num += spacingX;
            num2 += spacingY;
        }
        request.Progress?.Report(1.0);
    }
}
