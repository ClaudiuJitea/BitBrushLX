// Film — BitBrushLX port of pyrochild's "Film" effect for Paint.NET (reverse-engineered with ilspycmd).
//
// The original does no pixel maths of its own: it chains four of Paint.NET's classic effects and one blend op.
//
//   1. Zoom Blur, source → destination, amount (int)(10·Distortion), pan offset = Focus.
//   2. Brightness / Contrast in place on the destination: brightness (int)(−30·Discoloration),
//      contrast (int)(50·Discoloration).
//   3. A grain overlay: an opaque black surface gets Add Noise (intensity (int)(40·Grain), saturation 0),
//      then — in place — Motion Blur (Grain Angle, distance 25, centred) and Add Noise again
//      (intensity (int)(20·Grain), saturation 0).
//   4. Difference blend op: destination (bottom) with the grain overlay (top).
//
// All four run on the PDN-exact transcriptions in ../Common/PdnCompat.cs rather than BitBrushLX's built-ins
// of the same names, which use different maths.
//
// Deviations
//   * Paint.NET's Add Noise seeds its generator from the clock, so the original's grain changes on every
//     render and "Randomize Grain" merely forces a fresh one. Here the button advances a seed, so a given
//     press always reproduces the same grain (and the preview matches the applied result).
//   * Focus is stored as a fraction of the picture (0.5, 0.5 = centre) so it can be picked by clicking the
//     preview; it converts to the original's −2…2 pan offset as (f − 0.5)·2.

using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using BitBrush.Plugins.Ports.Common;

namespace BitBrush.Plugins.Ports.Film;

public sealed class FilmPlugin : IEffectPlugin
{
    public string Id => "ports.film";
    public string Name => "Film";
    public string Version => "1.1.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new FilmEffect() };
}

/// <summary>Photographic grain over a soft, discoloured zoom bloom.</summary>
public sealed class FilmEffect : EffectBase
{
    public FilmEffect()
    {
        // Same order as the original's property collection.
        Add(EffectProperty.Double("Grain", "Grain", 1.0, 0.0, 2.0, 0.05));
        Add(EffectProperty.Action("GrainSeed", "Randomize Grain"));
        Add(EffectProperty.Angle("GrainAngle", "Grain Angle", 90.0));
        Add(EffectProperty.Double("Discoloration", "Discoloration", 1.0, 0.0, 2.0, 0.05));
        Add(EffectProperty.Double("Distortion", "Distortion", 1.0, 0.0, 2.0, 0.05));
        Add(EffectProperty.Point("Offset", "Focus", 0.5, 0.5));
    }

    public override string Id => "port.film";
    public override string Name => "Film";
    public override string Category => "Photo";
    public override string Description => "Photographic grain over a soft, discoloured bloom.";

    public override void Render(EffectRenderRequest request)
    {
        Surface src = request.Source;
        Surface dst = request.Destination;
        RectI roi = request.Roi.Intersect(src.Bounds);
        if (roi.IsEmpty) return;

        EffectConfig config = request.Config;
        double grain = config.GetDouble("Grain");
        int grainSeed = config.GetInt("GrainSeed");
        double grainAngle = config.GetDouble("GrainAngle");
        double discoloration = config.GetDouble("Discoloration");
        double distortion = config.GetDouble("Distortion");
        PointD focus = config.GetPoint("Offset");
        CancellationToken ct = request.CancellationToken;

        // 1. Distortion.
        Pdn.ZoomBlur(src, dst, roi, (int)(10.0 * distortion), (focus.X - 0.5) * 2.0, (focus.Y - 0.5) * 2.0, ct);
        request.Progress?.Report(0.3);

        // 2. Discoloration, in place.
        Pdn.BrightnessContrast(dst, dst, roi, (int)(-30.0 * discoloration), (int)(50.0 * discoloration));
        ct.ThrowIfCancellationRequested();
        request.Progress?.Report(0.4);

        // 3. Grain overlay.
        using var overlay = new Surface(src.Width, src.Height, new ColorBgra(0, 0, 0, 255));
        var random = new Random(unchecked(grainSeed * 7919 + 17));
        Pdn.AddNoise(overlay, overlay, roi, (int)(40.0 * grain), 0, 100, random);
        ct.ThrowIfCancellationRequested();
        Pdn.MotionBlur(overlay, overlay, roi, grainAngle, 25, centered: true, ct);
        request.Progress?.Report(0.9);
        Pdn.AddNoise(overlay, overlay, roi, (int)(20.0 * grain), 0, 100, random);

        // 4. Difference blend of the grain over the result.
        int width = dst.Width;
        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            int row = y * width;
            for (int x = roi.X; x < roi.Right; x++)
            {
                dst.Pixels[row + x] = Pdn.BlendOp(Pdn.BlendMode.Difference, dst.Pixels[row + x], overlay.Pixels[row + x]);
            }
        }
        request.Progress?.Report(1.0);
    }
}
