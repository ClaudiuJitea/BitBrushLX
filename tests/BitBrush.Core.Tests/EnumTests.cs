using BitBrush.Core;
using Xunit;

namespace BitBrush.Core.Tests;

/// <summary>Locks the enum members, order and values.</summary>
public sealed class EnumTests
{
    [Fact]
    public void LayerBlendMode_HasExactlyExpectedMembers()
    {
        var expected = new[]
        {
            ("Normal", 0), ("Multiply", 1), ("Additive", 2), ("ColorBurn", 3), ("ColorDodge", 4),
            ("Reflect", 5), ("Glow", 6), ("Overlay", 7), ("Difference", 8), ("Negation", 9),
            ("Lighten", 10), ("Darken", 11), ("Screen", 12), ("Xor", 13),
        };
        var actual = Enum.GetValues<LayerBlendMode>().Select(v => (v.ToString(), (int)v)).ToArray();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ContentBlendMode_OverwriteValueIsExpected()
    {
        Assert.Equal(0x01000000, (int)ContentBlendMode.Overwrite);
        Assert.Equal(13, (int)ContentBlendMode.Xor);
    }

    [Fact]
    public void SelectionCombineMode_MatchesExpectedOrder()
    {
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, Enum.GetValues<SelectionCombineMode>().Select(v => (int)v));
    }

    [Fact]
    public void FloodMode_MatchesExpectedOrder()
    {
        Assert.Equal(new[] { 0, 1 }, Enum.GetValues<FloodMode>().Select(v => (int)v));
    }

    [Fact]
    public void GradientType_MatchesExpectedOrder()
    {
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6 }, Enum.GetValues<GradientType>().Select(v => (int)v));
    }

    [Fact]
    public void PixelSampleMode_MatchesExpectedValues()
    {
        Assert.Equal(new[] { 1, 3, 5, 11, 31, 51 }, Enum.GetValues<PixelSampleMode>().Select(v => (int)v));
    }

    [Fact]
    public void MeasurementUnit_MatchesExpectedValues()
    {
        Assert.Equal(new[] { 1, 2, 3 }, Enum.GetValues<MeasurementUnit>().Select(v => (int)v));
    }
}
