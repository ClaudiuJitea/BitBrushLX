using System.Security.Cryptography;
using BitBrush.Core;
using BitBrush.Imaging;
using Xunit;

namespace BitBrush.Imaging.Tests;

public sealed class EffectTests
{
    private static Surface MakeSource(int w = 24, int h = 18)
    {
        var surface = new Surface(w, h);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                surface[x, y] = new ColorBgra((byte)(x * 11 % 255), (byte)(y * 13 % 255), (byte)((x + y) * 7 % 255), (byte)(200 + ((x + y) % 56)));
            }
        }
        return surface;
    }

    public static IEnumerable<object[]> AllEffects() => EffectRegistry.All.Select(e => new object[] { e.Id });

    [Theory]
    [MemberData(nameof(AllEffects))]
    public void Effect_RendersAndIsDeterministic(string id)
    {
        var effect = EffectRegistry.Find(id)!;
        using var source = MakeSource();
        var config = EffectRegistry.CreateConfig(effect);
        using var first = EffectRenderer.Render(effect, source, config);
        using var second = EffectRenderer.Render(effect, source, config);
        Assert.Equal(source.Width, first.Width);
        Assert.Equal(source.Height, first.Height);
        Assert.Equal(SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(first.Pixels.AsSpan())),
                     SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(second.Pixels.AsSpan())));
    }

    [Fact]
    public void GaussianBlur_PropertySchemaMatchesSpec()
    {
        var effect = EffectRegistry.Find("gaussian-blur")!;
        Assert.Equal(new[] { "Radius", "GammaBoost", "Quality" }, effect.Properties.Select(p => p.Name));
        var radius = effect.Properties[0];
        Assert.Equal(2.0, (double)radius.DefaultValue);
        Assert.Equal(0.0, radius.Min);
        Assert.Equal(100.0, radius.Max);
        var quality = effect.Properties[2];
        Assert.Equal(3, (int)quality.DefaultValue);
        Assert.Equal(1, (int)quality.Min);
        Assert.Equal(4, (int)quality.Max);
    }

    [Fact]
    public void InvertColors_InvertsRgbKeepsAlpha()
    {
        using var source = new Surface(1, 1, new ColorBgra(1, 2, 3, 4));
        var effect = EffectRegistry.Find("invert-colors")!;
        using var result = EffectRenderer.Render(effect, source, EffectRegistry.CreateConfig(effect));
        Assert.Equal(new ColorBgra(254, 253, 252, 4), result[0, 0]);
    }

    [Fact]
    public void Exposure_DoublesChannelsAt100()
    {
        using var source = new Surface(1, 1, new ColorBgra(10, 20, 30, 255));
        var effect = EffectRegistry.Find("exposure")!;
        var config = EffectRegistry.CreateConfig(effect);
        config["Exposure"] = 100;
        using var result = EffectRenderer.Render(effect, source, config);
        Assert.Equal(new ColorBgra(20, 40, 60, 255), result[0, 0]);
    }

    [Fact]
    public void HueSaturation_LeavesZeroSaturationGray()
    {
        using var source = new Surface(1, 1, new ColorBgra(10, 100, 200, 255));
        var effect = EffectRegistry.Find("hue-saturation")!;
        var config = EffectRegistry.CreateConfig(effect);
        config["Saturation"] = 0;
        using var result = EffectRenderer.Render(effect, source, config);
        Assert.Equal(result[0, 0].B, result[0, 0].G);
        Assert.Equal(result[0, 0].G, result[0, 0].R);
    }

    [Fact]
    public void Registry_ContainsEveryEffectName()
    {
        var expected = new[]
        {
            "Add Noise", "Gaussian Blur", "Bokeh Blur", "Bulge", "Clouds", "Crystalize", "Curves", "Dents",
            "Black and White", "Drop Shadow", "Edge Detect", "Emboss", "Exposure", "Fragment Blur", "Frosted Glass",
            "Glow", "Halftone", "Highlights / Shadows", "Ink Sketch", "Invert Alpha", "Invert Colors", "Julia Fractal",
            "Levels", "Linocut", "Mandelbrot Fractal", "Median Blur", "Median", "Morphology", "Mosaic", "Motion Blur",
            "Oil Painting", "Ordered Dither", "Outline", "Pencil Sketch", "Pixelate", "Pointillism", "Quantize / Dither",
            "Radial Blur", "Red Eye Removal", "Reduce Noise", "Relief", "Rotate / Zoom", "Sepia", "Sharpen", "Sketch Blur",
            "Soften Portrait", "Spherize", "Square Blur", "Stained Glass", "Straighten", "Surface Blur",
            "Temperature / Tint", "Tile Reflection", "Turbulence", "Twist", "Unfocus", "Vignette", "Waves", "Zoom Blur",
        };
        foreach (var name in expected) Assert.NotNull(EffectRegistry.FindByName(name));
    }

    [Fact]
    public void Adjustments_AreMarkedAsAdjustments()
    {
        Assert.Contains(EffectRegistry.Adjustments, e => e.Name == "Invert Colors");
        Assert.DoesNotContain(EffectRegistry.Adjustments, e => e.Name == "Gaussian Blur");
    }

    [Fact]
    public void EffectRenderer_RespectsSelectionMask()
    {
        using var source = new Surface(2, 1, new ColorBgra(10, 20, 30, 255));
        using var rendered = new Surface(2, 1, new ColorBgra(250, 250, 250, 255));
        var mask = SelectionMask.FromRectangle(2, 1, new RectI(0, 0, 1, 1), SelectionRenderingQuality.Aliased);
        using var target = source.Clone();
        EffectRenderer.ApplyMasked(target, rendered, mask);
        Assert.Equal(new ColorBgra(250, 250, 250, 255), target[0, 0]);
        Assert.Equal(new ColorBgra(10, 20, 30, 255), target[1, 0]);
    }

    [Fact]
    public void EffectRenderer_AppliesFullSurfaceWithoutSelection()
    {
        using var source = new Surface(2, 1, new ColorBgra(10, 20, 30, 255));
        using var rendered = new Surface(2, 1, new ColorBgra(250, 240, 230, 255));
        using var target = source.Clone();
        EffectRenderer.ApplyMasked(target, rendered, null);
        Assert.Equal(new ColorBgra(250, 240, 230, 255), target[0, 0]);
        Assert.Equal(new ColorBgra(250, 240, 230, 255), target[1, 0]);
    }
}
