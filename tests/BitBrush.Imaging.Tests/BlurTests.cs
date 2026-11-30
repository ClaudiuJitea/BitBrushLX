using BitBrush.Core;
using BitBrush.Imaging;
using Xunit;

namespace BitBrush.Imaging.Tests;

public sealed class BlurTests
{
    [Fact]
    public void GaussianBlur_PreservesConstantImage()
    {
        using var source = new Surface(32, 32, new ColorBgra(40, 80, 120, 255));
        using var destination = new Surface(32, 32);
        EffectMath.GaussianBlur(source, destination, 5);
        var center = destination[16, 16];
        Assert.InRange(center.B, 39, 41);
        Assert.InRange(center.G, 79, 81);
        Assert.InRange(center.R, 119, 121);
        Assert.Equal(255, center.A);
    }

    [Fact]
    public void Median_RemovesSinglePixelOutlier()
    {
        using var source = new Surface(3, 3, new ColorBgra(10, 10, 10, 255));
        source[1, 1] = new ColorBgra(250, 250, 250, 255);
        using var destination = new Surface(3, 3);
        EffectMath.Median(source, destination, 1, 50);
        Assert.Equal(new ColorBgra(10, 10, 10, 255), destination[1, 1]);
    }

    [Fact]
    public void BoxBlur_AveragesNeighbours()
    {
        using var source = new Surface(3, 1);
        source[0, 0] = new ColorBgra(0, 0, 0, 255);
        source[1, 0] = new ColorBgra(90, 90, 90, 255);
        source[2, 0] = new ColorBgra(180, 180, 180, 255);
        using var destination = new Surface(3, 1);
        EffectMath.BoxBlur(source, destination, 1);
        Assert.InRange(destination[1, 0].B, 80, 100);
    }
}
