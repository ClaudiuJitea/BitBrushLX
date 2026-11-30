using BitBrush.Core;
using Xunit;

namespace BitBrush.Core.Tests;

public sealed class SurfaceTests
{
    [Fact]
    public void SetAndGetPixel_RoundTrips()
    {
        using var surface = new Surface(4, 3);
        var color = new ColorBgra(1, 2, 3, 4);
        surface[2, 1] = color;
        Assert.Equal(color, surface[2, 1]);
        Assert.Equal(ColorBgra.Transparent, surface.GetPixel(9, 9));
    }

    [Fact]
    public void CloneRect_CopiesRequestedRegion()
    {
        using var surface = new Surface(4, 4);
        surface[1, 1] = new ColorBgra(10, 20, 30, 40);
        using var patch = surface.Clone(new RectI(1, 1, 2, 2));
        Assert.Equal(2, patch.Width);
        Assert.Equal(new ColorBgra(10, 20, 30, 40), patch[0, 0]);
    }

    [Fact]
    public void CopyRectFrom_ClipsAtEdges()
    {
        using var source = new Surface(3, 3, new ColorBgra(1, 2, 3, 255));
        using var target = new Surface(2, 2);
        target.CopyRectFrom(source, new RectI(0, 0, 3, 3), 1, 1);
        Assert.Equal(new ColorBgra(1, 2, 3, 255), target[1, 1]);
        Assert.Equal(ColorBgra.Transparent, target[0, 0]);
    }

    [Fact]
    public void Fill_RectOnly()
    {
        using var surface = new Surface(4, 4);
        surface.Fill(new RectI(1, 1, 2, 2), ColorBgra.White);
        Assert.Equal(ColorBgra.White, surface[1, 1]);
        Assert.Equal(ColorBgra.White, surface[2, 2]);
        Assert.Equal(ColorBgra.Transparent, surface[0, 0]);
    }

    [Fact]
    public void SurfaceFromBytes_PreservesBgraOrder()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        using var surface = Surface.FromBytes(1, 1, bytes);
        Assert.Equal(new ColorBgra(1, 2, 3, 4), surface[0, 0]);
    }

    [Fact]
    public void Compositor_CompositesBottomToTop()
    {
        var doc = new Document(1, 1);
        doc.Layers[0].ReplaceSurface(new Surface(1, 1, new ColorBgra(0, 0, 0, 255)));
        doc.AddLayer(new Layer(1, 1, "Top", new ColorBgra(255, 255, 255, 255)) { Opacity = 128 });
        using var result = new Surface(1, 1);
        Compositor.Composite(doc, result);
        var pixel = result[0, 0];
        Assert.Equal(255, pixel.A);
        Assert.True(pixel.B is > 120 and < 135);
    }
}
