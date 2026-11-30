using BitBrush.Core;
using Xunit;

namespace BitBrush.Core.Tests;

/// <summary>
/// Parity tests for the integer composition formula.
/// </summary>
public sealed class BlendTests
{
    private static readonly ColorBgra Dst = new(100, 150, 200, 128);
    private static readonly ColorBgra Src = new(50, 75, 250, 200);

    [Theory]
    [InlineData(LayerBlendMode.Normal, 56, 84, 243, 228)]
    [InlineData(LayerBlendMode.Multiply, 42, 70, 220, 228)]
    [InlineData(LayerBlendMode.Additive, 100, 150, 246, 228)]
    [InlineData(LayerBlendMode.ColorBurn, 34, 51, 221, 228)]
    [InlineData(LayerBlendMode.ColorDodge, 88, 144, 246, 228)]
    [InlineData(LayerBlendMode.Reflect, 55, 106, 246, 228)]
    [InlineData(LayerBlendMode.Glow, 41, 74, 246, 228)]
    [InlineData(LayerBlendMode.Overlay, 51, 98, 245, 228)]
    [InlineData(LayerBlendMode.Difference, 56, 84, 156, 228)]
    [InlineData(LayerBlendMode.Negation, 100, 150, 160, 228)]
    [InlineData(LayerBlendMode.Lighten, 78, 117, 243, 228)]
    [InlineData(LayerBlendMode.Darken, 56, 84, 221, 228)]
    [InlineData(LayerBlendMode.Screen, 91, 130, 245, 228)]
    [InlineData(LayerBlendMode.Xor, 71, 148, 156, 228)]
    public void Blend_MatchesReference(LayerBlendMode mode, byte b, byte g, byte r, byte a)
    {
        var actual = BlendOps.Blend(Dst, Src, mode);
        Assert.Equal(new ColorBgra(b, g, r, a), actual);
    }

    [Fact]
    public void OpaqueSourceReplacesDestination()
    {
        var dst = new ColorBgra(10, 20, 30, 255);
        var src = new ColorBgra(1, 2, 3, 255);
        Assert.Equal(src, BlendOps.Blend(dst, src, LayerBlendMode.Normal));
    }

    [Fact]
    public void TransparentSourceKeepsDestination()
    {
        Assert.Equal(Dst, BlendOps.Blend(Dst, ColorBgra.Transparent, LayerBlendMode.Screen));
    }

    [Fact]
    public void OpacityScalesSourceAlphaWithFastScale()
    {
        var actual = BlendOps.Blend(Dst, Src, LayerBlendMode.Multiply, 128);
        Assert.Equal(new ColorBgra(63, 99, 212, 178), actual);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(255, 128, 128)]
    [InlineData(100, 50, 20)]
    public void FastScale_MatchesReference(byte x, byte frac, byte expected)
    {
        Assert.Equal(expected, ByteMath.FastScale(x, frac));
    }

    [Fact]
    public void OverwriteIgnoresDestination()
    {
        var result = BlendOps.Overwrite(Src, 255);
        Assert.Equal(Src, result);
    }
}
