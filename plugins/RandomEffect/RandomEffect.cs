// Random Effect — BitBrushLX port of pyrochild's "Random Effect" for Paint.NET (reverse-engineered with ilspycmd).
//
// The original is a dispatcher. Its dialog gathers every property-based effect (plugins included), picks one at
// random ("Randomize Effect") and gives it random settings ("Randomize Settings"); rendering then forwards to the
// chosen effect with that token. Both dice are seeded from the clock. Settings are rolled the way
// ConfigDialog.RandomizeToken does it, with booleans sorted to the end:
//
//   Int     random.Next(min, max + 1), skipping properties whose name contains "donate" or "button"
//   Bool    random.Next(2) == 0
//   Double  random.NextDouble() · (max − min) + min
//   Choice  one of the choices
//   Vector  each component like a Double
//
// Here the two buttons are Action properties. Each press re-rolls from a seed taken from the clock when the effect
// is created, so a roll stays put while the dialog is open (preview and final render agree), and a new press, or
// a new session, gives a new roll.
//
// The candidates are the non-adjustment effects whose settings are all plain values (numbers, angles, choices,
// points, check boxes, colours), the equivalent of Paint.NET's PropertyBasedEffect: effects with custom editors
// (files, gradients, curves) or an interactive canvas had their own dialogs in the original too and are skipped.
// Colours are Int32 properties in Paint.NET, so they get a random opaque colour.

using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;

namespace BitBrush.Plugins.Ports.RandomEffect;

public sealed class RandomEffectPlugin : IEffectPlugin
{
    public string Id => "ports.randomeffect";
    public string Name => "Random Effect";
    public string Version => "1.1.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new RandomEffectEffect() };
}

/// <summary>Applies a randomly chosen effect with random settings.</summary>
public sealed class RandomEffectEffect : EffectBase
{
    private readonly int _instanceSeed = (int)DateTime.Now.Ticks;

    public RandomEffectEffect()
    {
        Add(EffectProperty.Action("RandomizeEffect", "Randomize Effect"));
        Add(EffectProperty.Action("RandomizeSettings", "Randomize Settings"));
    }

    public override string Id => "port.randomeffect";
    public override string Name => "Random Effect";
    public override string Category => "Effects";
    public override string Description =>
        "Applies a randomly chosen effect with random settings. Randomize Effect picks another effect; Randomize Settings re-rolls its settings.";

    private static readonly HashSet<EffectPropertyType> PlainTypes = new()
    {
        EffectPropertyType.Int, EffectPropertyType.Double, EffectPropertyType.Angle, EffectPropertyType.Bool,
        EffectPropertyType.Enum, EffectPropertyType.Point, EffectPropertyType.Color,
    };

    public override void Render(EffectRenderRequest r)
    {
        RectI bounds = r.Roi.Intersect(r.Source.Bounds);
        if (bounds.IsEmpty) return;

        var candidates = EffectRegistry.Effects
            .Where(e => !ReferenceEquals(e, this) && e.Id != Id && e is not IInteractiveEffect
                        && e.Properties.Count > 0 && e.Properties.All(p => PlainTypes.Contains(p.Type)))
            .ToList();
        if (candidates.Count == 0)
        {
            CopySource(r);
            return;
        }

        int effectRoll = r.Config.GetInt("RandomizeEffect");
        int settingsRoll = r.Config.GetInt("RandomizeSettings");
        var effectRandom = new Random(unchecked(_instanceSeed * 31 + effectRoll));
        IEffect chosen = candidates[effectRandom.Next(candidates.Count)];

        var random = new Random(unchecked((_instanceSeed * 31 + effectRoll) * 31 + settingsRoll));
        EffectConfig config = EffectRegistry.CreateConfig(chosen);
        // list.Sort((p, q) => p is BooleanProperty ? 1 : 0): booleans move to the end.
        foreach (EffectProperty p in chosen.Properties.OrderBy(p => p.Type == EffectPropertyType.Bool ? 1 : 0))
        {
            string lower = p.Name.ToLowerInvariant();
            switch (p.Type)
            {
                case EffectPropertyType.Int when !lower.Contains("donate") && !lower.Contains("button"):
                    config[p.Name] = (int)random.NextInt64((long)p.Min, (long)p.Max + 1);
                    break;
                case EffectPropertyType.Bool:
                    config[p.Name] = random.Next(2) == 0;
                    break;
                case EffectPropertyType.Double:
                case EffectPropertyType.Angle:
                    config[p.Name] = random.NextDouble() * (p.Max - p.Min) + p.Min;
                    break;
                case EffectPropertyType.Enum:
                {
                    int count = p.Choices is { Length: > 0 } choices ? choices.Length : (int)p.Max + 1;
                    config[p.Name] = count < 1 ? 0 : random.Next(count);
                    break;
                }
                case EffectPropertyType.Point:
                    config[p.Name] = new PointD(random.NextDouble(), random.NextDouble());
                    break;
                case EffectPropertyType.Color:
                {
                    int rgb = random.Next(0, 0x1000000);
                    config[p.Name] = new ColorBgra((byte)rgb, (byte)(rgb >> 8), (byte)(rgb >> 16), 255);
                    break;
                }
            }
        }

        using var rendered = EffectRenderer.Render(chosen, r.Source, config, bounds, r.CancellationToken, r.Progress);
        int width = r.Destination.Width;
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            int row = y * width;
            Array.Copy(rendered.Pixels, row + bounds.X, r.Destination.Pixels, row + bounds.X, bounds.Width);
        }
        r.Progress?.Report(1.0);
    }
}
