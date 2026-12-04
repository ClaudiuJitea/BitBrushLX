using BitBrush.Core;
using BitBrush.Imaging;
using Xunit;

namespace BitBrush.Imaging.Tests;

/// <summary>Regressions for the defects found in the 0.2.1 effects audit.</summary>
public sealed class AuditRegressionTests
{
    private static IEffect Effect(string id) => EffectRegistry.All.First(e => e.Id == id);

    private static Surface OpaqueGradient(int w = 40, int h = 30)
    {
        var s = new Surface(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                s[x, y] = new ColorBgra((byte)(x * 6), (byte)(y * 8), (byte)((x + y) * 3), 255);
        return s;
    }

    [Fact]
    public void Curves_AtItsDefaultIdentity_LeavesEveryLevelUnchanged()
    {
        var src = new Surface(256, 1);
        for (int i = 0; i < 256; i++) src[i, 0] = new ColorBgra((byte)i, (byte)(255 - i), (byte)i, 255);
        var effect = Effect("curves");
        using var dst = EffectRenderer.Render(effect, src, EffectRegistry.CreateConfig(effect));
        for (int i = 0; i < 256; i++) Assert.Equal(src[i, 0], dst[i, 0]);
    }

    [Theory]
    [InlineData("fragment-blur")]
    [InlineData("frosted-glass")]
    public void EdgeSamplingEffects_KeepAnOpaqueImageOpaque(string id)
    {
        using var src = OpaqueGradient();
        var effect = Effect(id);
        var config = EffectRegistry.CreateConfig(effect);
        if (id == "fragment-blur") config["Distance"] = 12;
        if (id == "frosted-glass") config["MaxScatterRadius"] = 8.0;
        using var dst = EffectRenderer.Render(effect, src, config);
        Assert.All(dst.Pixels, c => Assert.Equal(255, c.A));
    }

    [Theory]
    [InlineData("emboss")]
    [InlineData("relief")]
    public void ReliefEffects_OnAFlatColour_GiveAFlatResultUpToTheEdges(string id)
    {
        using var src = new Surface(20, 16);
        src.Fill(src.Bounds, new ColorBgra(90, 140, 200, 255));
        var effect = Effect(id);
        using var dst = EffectRenderer.Render(effect, src, EffectRegistry.CreateConfig(effect));
        Assert.All(dst.Pixels, c => Assert.Equal(dst[10, 8], c));
    }

    [Fact]
    public void EveryBuiltInEffect_HasADescription()
    {
        var missing = EffectRegistry.All.Where(e => string.IsNullOrWhiteSpace(e.Description)).Select(e => e.Id).ToList();
        Assert.Empty(missing);
    }

    private sealed class OutsideEffect : EffectBase, IDrawsOutsideSelection
    {
        public override string Id => "test.outside";
        public override string Name => "Outside";
        public override string Category => "Test";
        public override void Render(EffectRenderRequest r) { }
    }

    [Fact]
    public void ClipFor_KeepsTheSelection_ExceptForEffectsThatDrawOutsideIt()
    {
        var selection = SelectionMask.FromRectangle(10, 10, new RectI(2, 2, 4, 4), SelectionRenderingQuality.Aliased);
        Assert.Same(selection, EffectRenderer.ClipFor(Effect("sepia"), selection));
        Assert.Null(EffectRenderer.ClipFor(new OutsideEffect(), selection));
        Assert.Null(EffectRenderer.ClipFor(Effect("sepia"), SelectionMask.EmptyFor(10, 10)));
    }
}
