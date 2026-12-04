using BitBrush.Imaging;
using BitBrush.Plugins;
using PluginsBitBrushLX.BoltBaitPack.Effects;

namespace PluginsBitBrushLX.BoltBaitPack;

/// <summary>
/// BoltBait's Paint.NET effect pack, rebuilt for BitBrushLX's effect contract. The Windows-only
/// GDI+/Direct2D drawing is replaced by the pack's own raster helpers, and every setting is exposed
/// through the host's themed effect dialog (palette colours, file pickers, sliders and enums).
/// </summary>
public sealed class BoltBaitPackPlugin : IEffectPlugin
{
    public string Id => "pluginsbitbrushlx.boltbaitpack";
    public string Name => "BoltBait Pack";
    public string Version => "1.0.0";
    public string Author => "BoltBait (port by PluginsBitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[]
    {
        // Transforms and object tools
        new FlipHorizontalEffect(),
        new FlipVerticalEffect(),
        new AlphaToGrayEffect(),
        new GrayToAlphaEffect(),
        new ApplyMaskEffect(),
        new PasteAlphaEffect(),
        new FillFromFileEffect(),
        new FillFromClipboardEffect(),
        new DropShadowPlusEffect(),

        // Adjustments
        new ColorBalanceEffect(),
        new CombinedAdjustmentsEffect(),
        new HueSaturationPlusEffect(),
        new BlackAndWhitePlusEffect(),
        new TransparencyEffect(),
        new PhotoAdjustmentsEffect(),

        // Blurs and stylize
        new GaussianBlurPlusEffect(),
        new SharpenClassicEffect(),
        new EdgeDetectClassicEffect(),
        new DreamEffect(),
        new VignettePlusEffect(),
        new OilPaintingPlusEffect(),
        new PastelEffect(),

        // Render and photo
        new RemoveDustEffect(),
        new GridCheckerboardEffect(),
        new ComplementaryColorsEffect(),
        new HsvGradientsEffect(),
        new PolygonStarsEffect(),
        new DimensionsEffect(),
        new LevelHorizonEffect(),
        new LandscapeEffect(),
        new FloydSteinbergEffect(),
        new BurninateEffect(),
        new CalendarEffect(),
        new MemeMakerEffect(),
        new SeamCarvingVerticalEffect(),
        new SeamCarvingHorizontalEffect(),
        new ChartGraphEffect(),
        new TextFactoryEffect(),
        new ShapesEffect(),

        // Selection and object shaping
        new BevelSelectionEffect(),
        new BlurSelectionEffect(),
        new FeatherSelectionEffect(),
        new InnerShadowSelectionEffect(),
        new OutlineSelectionEffect(),
        new BevelObjectEffect(),
        new FeatherObjectEffect(),
        new InnerShadowObjectEffect(),
        new OutlineObjectEffect(),
    };
}
