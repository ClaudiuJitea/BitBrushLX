using BitBrush.Core;
using Xunit;

namespace BitBrush.Imaging.Tests;

/// <summary>
/// Every control an effect dialog shows must do something: changing any parameter from its default changes the
/// rendered pixels. Dead controls (a slider that moves but leaves the preview untouched) read to users as a broken
/// live preview. Parameters that only apply in another mode are listed with the reason.
/// </summary>
public sealed class ParameterEffectTests
{
    private static readonly Dictionary<string, string> ModeDependent = new()
    {
        ["posterize/GreenLevels"] = "ignored while Linked (default) — the dialog moves the linked sliders together",
        ["posterize/BlueLevels"] = "ignored while Linked",
        ["posterize/AlphaLevels"] = "ignored while Linked",
        ["morphology/Height"] = "ignored while Linked (default)",
        ["waves/Lobes"] = "only used by the Radial pattern",
        ["morphology/Linked"] = "Width and Height are equal by default, so linking changes nothing until one moves",
        ["posterize/LinkLevels"] = "all levels are equal by default",
        ["radial-blur/Quality"] = "the default 2° arc is under a pixel on the test image, so every quality takes two samples",
        ["highlights-shadows/Radius"] = "only shapes the result once Highlights, Shadows or Clarity is non-zero",
        ["chromatic-aberration/Angle"] = "only used by the \"Along an angle\" direction",
        ["auto-level/Mode"] = "test image has the same range per channel and in luminance",
    };

    private static Surface MakeSource()
    {
        // Varied colour, alpha edges and detail so every kind of effect has something to act on.
        var s = new Surface(64, 48);
        var rnd = new Random(3);
        for (int y = 0; y < 48; y++)
            for (int x = 0; x < 64; x++)
            {
                bool inside = (x - 32) * (x - 32) + (y - 24) * (y - 24) < 400;
                byte a = (byte)(inside ? 255 : (x + y) % 3 == 0 ? 0 : 160);
                s[x, y] = new ColorBgra((byte)(x * 4), (byte)(y * 5), (byte)(inside ? 230 : rnd.Next(256)), a);
            }
        // A saturated red patch for red-eye removal.
        for (int y = 20; y < 28; y++) for (int x = 28; x < 36; x++) s[x, y] = new ColorBgra(30, 25, 220, 255);
        return s;
    }

    public static IEnumerable<object[]> Cases()
    {
        foreach (var e in EffectRegistry.All)
            foreach (var p in e.Properties)
                if (p.Type is EffectPropertyType.Int or EffectPropertyType.Double or EffectPropertyType.Angle or EffectPropertyType.Enum or EffectPropertyType.Bool)
                    yield return new object[] { e.Id, p.Name };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void ChangingParameter_ChangesOutput(string effectId, string property)
    {
        if (ModeDependent.ContainsKey($"{effectId}/{property}")) return;
        var effect = EffectRegistry.Find(effectId)!;
        var p = effect.Properties.First(q => q.Name == property);
        using var src = MakeSource();
        var config = EffectRegistry.CreateConfig(effect);
        using var baseline = EffectRenderer.Render(effect, src, config);
        foreach (var value in Alternatives(p))
        {
            var changed = new EffectConfig(config);
            changed[p.Name] = value;
            using var output = EffectRenderer.Render(effect, src, changed);
            if (!output.Pixels.AsSpan().SequenceEqual(baseline.Pixels)) return;
        }
        Assert.Fail($"{effectId}: changing '{property}' never changed the output");
    }

    private static IEnumerable<object> Alternatives(EffectProperty p)
    {
        switch (p.Type)
        {
            case EffectPropertyType.Bool:
                yield return !(bool)p.DefaultValue;
                break;
            case EffectPropertyType.Enum:
                for (int i = 0; i < (p.Choices?.Length ?? 0); i++) if (i != Convert.ToInt32(p.DefaultValue)) yield return i;
                break;
            default:
                double def = Convert.ToDouble(p.DefaultValue);
                foreach (double f in new[] { 0.0, 1.0, 0.25, 0.75, 0.5, 0.1 })
                {
                    double v = p.Min + (p.Max - p.Min) * f;
                    if (Math.Abs(v - def) < 1e-9) continue;
                    yield return p.Type == EffectPropertyType.Int ? (object)(int)Math.Round(v) : v;
                }
                break;
        }
    }
}
