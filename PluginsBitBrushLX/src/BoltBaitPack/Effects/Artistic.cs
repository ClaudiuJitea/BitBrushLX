using BitBrush.Core;
using BitBrush.Imaging;
using PluginsBitBrushLX.BoltBaitPack.Support;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Effects;

public sealed class OilPaintingPlusEffect : BoltEffect
{
    public OilPaintingPlusEffect()
    {
        Add(EffectProperty.Int("PencilLayers", "Pencil layers", 5, 1, 10));
        Add(EffectProperty.Int("BrushSize", "Brush size", 5, 1, 10));
        Add(EffectProperty.Int("PencilSize", "Pencil size", 3, 1, 10));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.oilpaintingplus";
    public override string Name => "Oil Painting+";
    public override string Category => "Artistic";
    public override string Description => "Oil-paints with quantised hue and value, then multiplies a pencil sketch over it for canvas texture.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        int layers = r.Config.GetInt("PencilLayers");
        int brush = r.Config.GetInt("BrushSize");
        int pencil = r.Config.GetInt("PencilSize");
        using var oil = new Surface(r.Source.Width, r.Source.Height);
        using var med = new Surface(r.Source.Width, r.Source.Height);
        using var top = new Surface(r.Source.Width, r.Source.Height);
        Classic.OilPainting(r.Source, oil, r.Source.Bounds, brush, 50, r.CancellationToken);
        QuantizeHsv(oil, roi);
        Classic.Median(r.Source, med, r.Source.Bounds, Math.Clamp(brush * 2, 1, 30), 50, r.CancellationToken);
        Classic.PencilSketch(med, top, r.Source.Bounds, pencil, pencil * 2, r.CancellationToken);
        using var baseOil = new Surface(r.Source.Width, r.Source.Height);
        Classic.Median(oil, baseOil, r.Source.Bounds, Math.Clamp(brush * 2, 1, 30), 50, r.CancellationToken);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = baseOil[x, y];
                for (int i = 0; i < layers; i++) c = Compat.BlendOp(Compat.BlendMode.Multiply, c, top[x, y]);
                r.Destination[x, y] = c;
            }
        r.Progress?.Report(1);
    }

    internal static void QuantizeHsv(Surface s, RectI roi, int hueSteps = 36, double saturationDiv = 1.0, double valueDiv = 30.0)
    {
        double step = 360.0 / hueSteps;
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = s[x, y];
                var hsv = PdnColor.ToHsv(c);
                double h = step * Math.Round(hsv.Hue / step);
                double sat = hsv.Saturation / 100.0 / saturationDiv;
                double val = hsv.Value / 100.0 * 100.0 / (valueDiv * 10.0) + 1.0 - valueDiv / 100.0 + 0.1;
                if (val > 1.0) val = 1.0;
                s[x, y] = PdnColor.FromHsv((int)h, (int)(sat * 100), (int)(val * 100)).WithAlpha(c.A);
            }
    }
}

public sealed class PastelEffect : BoltEffect
{
    public PastelEffect()
    {
        Add(EffectProperty.Int("BrushSize", "Oil brush size", 3, 1, 8));
        Add(EffectProperty.Int("Levels", "Oil levels", 50, 3, 255));
        Add(EffectProperty.Double("PencilStrength", "Pencil strength", 0.5, 0.0, 1.0, 0.01));
        Add(EffectProperty.Int("PencilSize", "Pencil size", 2, 1, 20));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.pastel";
    public override string Name => "Pastel";
    public override string Category => "Artistic";
    public override string Description => "Lays a pencil-sketch line over soft oil-painting colour for a chalk-pastel look.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        int brush = r.Config.GetInt("BrushSize");
        int levels = r.Config.GetInt("Levels");
        double strength = r.Config.GetDouble("PencilStrength");
        int pencil = r.Config.GetInt("PencilSize");
        using var sketch = new Surface(r.Source.Width, r.Source.Height);
        using var aux = new Surface(r.Source.Width, r.Source.Height);
        Classic.PencilSketch(r.Source, sketch, r.Source.Bounds, pencil, 0, r.CancellationToken);
        Classic.OilPainting(r.Source, aux, r.Source.Bounds, brush, levels, r.CancellationToken);
        OilPaintingPlusEffect.QuantizeHsv(aux, r.Source.Bounds);
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var sk = sketch[x, y];
                byte a = (byte)Math.Clamp((int)((255 - sk.R) * strength), 0, 255);
                var ink = new ColorBgra(0, 0, 0, a);
                r.Destination[x, y] = Compat.BlendOp(Compat.BlendMode.Normal, aux[x, y], ink);
            }
        r.Progress?.Report(1);
    }
}
