using BitBrush.Core;
using Xunit;

namespace BitBrush.Core.Tests;

/// <summary>Locks every option enum that is not covered by EnumTests.</summary>
public sealed class OptionEnumTests
{
    [Fact]
    public void SelectionDrawMode_Values()
        => Assert.Equal(new[] { 0, 1, 2 }, Enum.GetValues<SelectionDrawMode>().Select(v => (int)v));

    [Fact]
    public void ShapeDrawType_Values()
        => Assert.Equal(new[] { 1, 2, 3 }, Enum.GetValues<ShapeDrawType>().Select(v => (int)v));

    [Fact]
    public void ToolGammaMode_Values()
        => Assert.Equal(new[] { 0, 1 }, Enum.GetValues<ToolGammaMode>().Select(v => (int)v));

    [Fact]
    public void BrushFillType_Values()
        => Assert.Equal(new[] { 0, 1, 2 }, Enum.GetValues<BrushFillType>().Select(v => (int)v));

    [Fact]
    public void RecolorToolSamplingMode_Values()
        => Assert.Equal(new[] { 0, 1 }, Enum.GetValues<RecolorToolSamplingMode>().Select(v => (int)v));

    [Fact]
    public void ToleranceAlphaMode_Values()
        => Assert.Equal(new[] { 1, 2 }, Enum.GetValues<ToleranceAlphaMode>().Select(v => (int)v));

    [Fact]
    public void TextRenderingMode_Values()
        => Assert.Equal(new[] { 0, 1, 2 }, Enum.GetValues<TextRenderingMode>().Select(v => (int)v));

    [Fact]
    public void GradientRepeatType_Values()
        => Assert.Equal(new[] { 0, 1, 2 }, Enum.GetValues<GradientRepeatType>().Select(v => (int)v));

    [Fact]
    public void MoveToolInterpolationMode_Values()
        => Assert.Equal(new[] { 10000, 10001, 10002, 10003, 10004, 10005 }, Enum.GetValues<MoveToolInterpolationMode>().Select(v => (int)v));

    [Fact]
    public void ResamplingAlgorithm_ExpectedNamesPresent()
    {
        Assert.Equal(1, (int)ResamplingAlgorithm.Bilinear);
        Assert.Equal(2, (int)ResamplingAlgorithm.Bicubic);
        Assert.Equal(3, (int)ResamplingAlgorithm.SuperSampling);
        Assert.Equal(7, (int)ResamplingAlgorithm.Lanczos3);
        Assert.Equal(9, (int)ResamplingAlgorithm.AdaptiveHighQuality);
    }
}
