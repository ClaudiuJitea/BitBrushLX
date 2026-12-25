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

public sealed class ContentBoundsTests
{
    [Fact]
    public void FindsWhatIsNotTransparent()
    {
        using var surface = new Surface(40, 30);
        Assert.True(ImageOps.ContentBounds(surface).IsEmpty);
        surface[5, 6] = ColorBgra.Black;
        surface[20, 6] = ColorBgra.Black;
        surface[12, 25] = new ColorBgra(0, 0, 0, 1); // the lowest row lies inside the columns of the others
        Assert.Equal(new RectI(5, 6, 16, 20), ImageOps.ContentBounds(surface));
    }

    [Fact]
    public void OfAnOpaquePicture_IsWhatDiffersFromTheBorderColor()
    {
        using var surface = new Surface(40, 30, ColorBgra.White);
        Assert.True(ImageOps.ContentBounds(surface).IsEmpty);
        surface[0, 29] = new ColorBgra(250, 252, 251, 255); // noise, as JPEG leaves it
        surface[10, 11] = ColorBgra.Black;
        surface[30, 20] = new ColorBgra(200, 255, 255, 255);
        Assert.Equal(new RectI(10, 11, 21, 10), ImageOps.ContentBounds(surface));
    }
}
