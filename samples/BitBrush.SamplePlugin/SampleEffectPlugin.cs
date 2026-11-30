using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;

namespace BitBrush.SamplePlugin;

public sealed class SampleEffectPlugin : IEffectPlugin
{
    public string Id => "sample.effects";
    public string Name => "BitBrush Sample Effects";
    public string Version => "1.0.0";
    public string Author => "BitBrushLX";
    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new VintageEffect() };
}

/// <summary>Example third-party effect; install the built DLL into ~/.local/share/BitBrushLX/Effects.</summary>
public sealed class VintageEffect : EffectBase
{
    public VintageEffect() => Add(EffectProperty.Int("Strength", "Strength", 60, 0, 100));

    public override string Id => "sample.vintage";
    public override string Name => "Vintage (sample)";
    public override string Category => "Photo";
    public override string Description => "Sample plugin effect: warm, faded film look.";

    public override void Render(EffectRenderRequest request)
    {
        double strength = request.Config.GetInt("Strength") / 100.0;
        var src = request.Source;
        var dst = request.Destination;
        for (int y = 0; y < src.Height; y++)
        {
            for (int x = 0; x < src.Width; x++)
            {
                var c = src[x, y];
                double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
                double nr = 0.393 * r + 0.769 * g + 0.189 * b;
                double ng = 0.349 * r + 0.686 * g + 0.168 * b;
                double nb = 0.272 * r + 0.534 * g + 0.131 * b;
                dst[x, y] = ColorBgra.FromNormalized(
                    r * (1 - strength) + Math.Clamp(nr, 0, 1) * strength,
                    g * (1 - strength) + Math.Clamp(ng, 0, 1) * strength,
                    b * (1 - strength) + Math.Clamp(nb, 0, 1) * strength,
                    c.A);
            }
        }
    }
}
