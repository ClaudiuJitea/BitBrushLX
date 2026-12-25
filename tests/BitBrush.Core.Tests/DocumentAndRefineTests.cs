using Xunit;

namespace BitBrush.Core.Tests;

public sealed class DocumentAndRefineTests
{
    private static SelectionMask Box(int size, RectI rect) => SelectionMask.FromRectangle(size, size, rect, SelectionRenderingQuality.Aliased);

    [Fact]
    public void Grow_ThenShrink_MovesTheEdgeByTheAmount()
    {
        var mask = Box(60, new RectI(20, 20, 20, 20));
        Assert.Equal(new RectI(15, 15, 30, 30), mask.Grow(5).GetBounds());
        Assert.Equal(new RectI(25, 25, 10, 10), mask.Shrink(5).GetBounds());
        Assert.Equal(0, mask.Grow(5)[15, 15]); // corners are round
        Assert.True(mask.Shrink(15).IsEmpty);
    }

    [Fact]
    public void Shrink_DoesNotTreatTheImageBorderAsAnEdge()
        => Assert.Equal(new RectI(0, 0, 17, 60), Box(60, new RectI(0, 0, 20, 60)).Shrink(3).GetBounds());

    [Fact]
    public void Border_SelectsABandAroundTheEdge()
    {
        var band = Box(60, new RectI(20, 20, 20, 20)).Border(4);
        Assert.Equal(255, band[20, 30]);
        Assert.Equal(255, band[19, 30]);
        Assert.Equal(0, band[30, 30]);
        Assert.Equal(0, band[10, 30]);
    }

    [Fact]
    public void Feather_FadesAcrossTheEdge_AndStaysSolidAtTheImageBorder()
    {
        var soft = Box(80, new RectI(0, 0, 40, 80)).Feather(8);
        Assert.Equal(255, soft[0, 40]);
        Assert.InRange(soft[39, 40], 110, 150);
        Assert.Equal(0, soft[70, 40]);
        for (int x = 1; x < 80; x++) Assert.True(soft[x, 40] <= soft[x - 1, 40]);
    }

    [Fact]
    public void MirrorAndRotate_FollowTheImageOperations()
    {
        var random = new Random(4);
        using var image = new Surface(17, 11);
        for (int i = 0; i < image.Pixels.Length; i++) image.Pixels[i] = new ColorBgra(0, 0, 0, (byte)random.Next(256));
        var mask = SelectionMask.FromAlpha(image);
        void Same(Surface expected, SelectionMask actual)
        {
            Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
            for (int y = 0; y < expected.Height; y++)
                for (int x = 0; x < expected.Width; x++) Assert.Equal(expected[x, y].A, actual[x, y]);
        }
        Same(ImageOps.FlipHorizontal(image), mask.Mirror(true, false));
        Same(ImageOps.FlipVertical(image), mask.Mirror(false, true));
        Same(ImageOps.Rotate180(image), mask.Mirror(true, true));
        Same(ImageOps.Rotate90(image, true), mask.Rotate90(true));
        Same(ImageOps.Rotate90(image, false), mask.Rotate90(false));
    }

    [Fact]
    public void MergeDown_LooksTheSame_WhenTheLowerLayerIsTranslucent()
    {
        using var doc = new Document(4, 4);
        doc.Layers[0].Surface.Fill(doc.Layers[0].Surface.Bounds, ColorBgra.White);
        doc.AddLayer(new Layer(4, 4, "a", ColorBgra.FromArgb(255, 200, 0, 0)) { Opacity = 100 }, 1);
        doc.AddLayer(new Layer(4, 4, "b", ColorBgra.FromArgb(180, 0, 0, 200)), 2);
        doc.ActiveLayerIndex = 2;
        using var before = doc.Flatten();
        doc.MergeDown();
        using var after = doc.Flatten();
        Assert.Equal(2, doc.LayerCount);
        Assert.InRange(Math.Abs(before[1, 1].R - after[1, 1].R), 0, 2);
        Assert.InRange(Math.Abs(before[1, 1].B - after[1, 1].B), 0, 2);
    }

    [Fact]
    public void ResizeCanvas_FillsOnlyTheBottomLayer()
    {
        using var doc = new Document(4, 4);
        doc.AddLayer(new Layer(4, 4, "top", ColorBgra.Black), 1);
        doc.ResizeCanvas(8, 8, 0, 0, ColorBgra.White);
        Assert.Equal(ColorBgra.White, doc.Layers[0].Surface[6, 6]);
        Assert.Equal(0, doc.Layers[1].Surface[6, 6].A);
        Assert.Equal(ColorBgra.Black, doc.Layers[1].Surface[1, 1]);
        // Moving everything off the canvas still gives every layer the new size.
        doc.ResizeCanvas(5, 5, 50, 50, ColorBgra.White);
        Assert.All(doc.Layers, l => Assert.Equal((5, 5), (l.Surface.Width, l.Surface.Height)));
    }

    [Fact]
    public void Snapshot_IsIndependentOfTheOriginal()
    {
        using var doc = new Document(4, 4, "original");
        doc.Metadata["k"] = "v";
        using var copy = doc.Snapshot();
        doc.Layers[0].Surface[0, 0] = ColorBgra.Black;
        Assert.NotEqual(ColorBgra.Black, copy.Layers[0].Surface[0, 0]);
        Assert.Equal("v", copy.Metadata["k"]);
        Assert.Equal("original", copy.Name);
    }

    [Fact]
    public void AdaptiveResize_InterpolatesWhenEnlarging_AndWeighsAreasWhenShrinking()
    {
        using var ramp = new Surface(4, 1);
        for (int x = 0; x < 4; x++) ramp[x, 0] = ColorBgra.FromArgb(255, (byte)(x * 80), 0, 0);
        using var large = Resampler.Resample(ramp, 40, 1, ResamplingAlgorithm.AdaptiveBestQuality);
        int distinct = Enumerable.Range(0, 40).Select(x => large[x, 0].R).Distinct().Count();
        Assert.True(distinct > 20, $"only {distinct} different values: the pixels were repeated");

        // Three pixels into two: each new pixel covers one and a half old ones.
        using var three = new Surface(3, 1);
        three[0, 0] = ColorBgra.FromArgb(255, 0, 0, 0);
        three[1, 0] = ColorBgra.FromArgb(255, 90, 0, 0);
        three[2, 0] = ColorBgra.FromArgb(255, 240, 0, 0);
        using var two = Resampler.Resample(three, 2, 1, ResamplingAlgorithm.AdaptiveBestQuality);
        Assert.Equal(30, two[0, 0].R);
        Assert.Equal(190, two[1, 0].R);
    }
}
