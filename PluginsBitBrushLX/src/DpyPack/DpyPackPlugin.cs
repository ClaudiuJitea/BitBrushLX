using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.DpyPack.Effects;

namespace PluginsBitBrushLX.DpyPack;

/// <summary>
/// dpy's Paint.NET effect collection (dpyplugins 8.1), rebuilt for BitBrushLX's effect contract. GDI+
/// drawing is replaced by SkiaSharp (the host's own text engine), and every setting goes through the
/// host's themed effect dialog. RotateTextSUI and WaveTextSUI, reduced-option copies of Rotate Text and
/// Wave Text, are covered by those two effects.
/// </summary>
public sealed class DpyPackPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.dpypack";
    public string Name => "dpy Pack";
    public string Version => "1.0.0";
    public string Author => "dpy (port by PluginsBitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[]
    {
        // Object: alpha channel and edge tools
        new AlphaTo0Effect(),
        new AlphaTo255Effect(),
        new AAsAssistantEffect(),
        new PxExpansionEffect(),

        // Adjustments
        new BlackAndAlphaEffect(),
        new ColorBalancePlusEffect(),

        // Color
        new MetallizeEffect(),
        new MultiThresholdEffect(),

        // Distort
        new PerspectiveEffect(),
        new RotateZoomPlusEffect(),

        // Text
        new CircleTextEffect(),
        new RotateTextEffect(),
        new SpiralTextEffect(),
        new WaveTextEffect(),
        new TextPlusEffect(),
        new SpeechBubbleEffect(),
    };
}
