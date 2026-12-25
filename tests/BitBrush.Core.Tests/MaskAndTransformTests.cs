using Xunit;

namespace BitBrush.Core.Tests;

public sealed class MaskAndTransformTests
{
    private static Surface Noise(int w, int h, int seed, bool gray = false)
    {
        var random = new Random(seed);
        var s = new Surface(w, h);
        for (int i = 0; i < s.Pixels.Length; i++)
        {
            byte v = (byte)random.Next(256);
            s.Pixels[i] = gray ? new ColorBgra(v, v, v, 255) : new ColorBgra((byte)random.Next(256), (byte)random.Next(256), v, (byte)random.Next(256));
        }
        return s;
    }

    /// <summary>Three layers, two of them with masks, a text and guides.</summary>
    private static Document Sample(int w = 14, int h = 9)
    {
        var doc = new Document(w, h);
        doc.Layers[0].ReplaceSurface(Noise(w, h, 1));
        doc.Layers[0].Mask = new Layer(Noise(w, h, 2, gray: true), "Mask");
        doc.AddLayer(new Layer(Noise(w, h, 3), "a") { Opacity = 180, BlendMode = LayerBlendMode.Multiply }, 1);
        doc.AddLayer(new Layer(Noise(w, h, 4), "b") { Mask = new Layer(Noise(w, h, 5, gray: true), "Mask") }, 2);
        doc.ActiveLayer.Text = new LayerText("Hi", "Sans", 20, false, false, false, "Left", TextRenderingMode.Smooth, ColorBgra.Black, 3, 2, 0);
        doc.Guides = new[] { new Guide(true, 4), new Guide(false, 7) };
        return doc;
    }

    [Fact]
    public void Compositing_WithAMask_EqualsCompositingTheMaskedPicture()
    {
        using var doc = Sample();
        using var direct = doc.Flatten();
        using var baked = new Document(doc.Width, doc.Height);
        baked.ReplaceLayers(doc.Layers.Select(l => new Layer(l.Bake(withOpacity: false), l.Name) { Opacity = l.Opacity, BlendMode = l.BlendMode }).ToList());
        using var expected = baked.Flatten();
        Assert.Equal(expected.Pixels, direct.Pixels);
    }

    public static TheoryData<string> Changes => new() { "mirror x", "mirror y", "half turn", "right", "left", "crop" };

    /// <summary>Changing all layers and then merging them must look the same as merging them first.</summary>
    [Theory]
    [MemberData(nameof(Changes))]
    public void ImageCommands_TakeMasksAlong(string change)
    {
        using var doc = Sample();
        using var flat = doc.Flatten();
        var crop = new RectI(3, 1, 7, 6);
        using var expected = change switch
        {
            "mirror x" => ImageOps.FlipHorizontal(flat),
            "mirror y" => ImageOps.FlipVertical(flat),
            "half turn" => ImageOps.Rotate180(flat),
            "right" => ImageOps.Rotate90(flat, true),
            "left" => ImageOps.Rotate90(flat, false),
            _ => ImageOps.Crop(flat, crop),
        };
        Apply(doc, change, crop);
        Assert.Equal((expected.Width, expected.Height), (doc.Width, doc.Height));
        using var actual = doc.Flatten();
        Assert.Equal(expected.Pixels, actual.Pixels);
    }

    private static void Apply(Document doc, string change, RectI crop)
    {
        switch (change)
        {
            case "mirror x": DocumentTransforms.Mirror(doc, true, false); break;
            case "mirror y": DocumentTransforms.Mirror(doc, false, true); break;
            case "half turn": DocumentTransforms.Mirror(doc, true, true); break;
            case "right": DocumentTransforms.Rotate90(doc, true); break;
            case "left": DocumentTransforms.Rotate90(doc, false); break;
            default: DocumentTransforms.Crop(doc, crop, null); break;
        }
    }

    [Theory]
    [InlineData("mirror x", 10, 7)]
    [InlineData("mirror y", 4, 2)]
    [InlineData("half turn", 10, 2)]
    [InlineData("right", 2, 4)] // the guides change places
    [InlineData("left", 7, 10)]
    [InlineData("crop", 1, 6)]
    public void ImageCommands_TakeGuidesAlong(string change, double vertical, double horizontal)
    {
        using var doc = Sample();
        Apply(doc, change, new RectI(3, 1, 7, 6));
        Assert.Equal(vertical, Assert.Single(doc.Guides, g => g.Vertical).Position);
        Assert.Equal(horizontal, Assert.Single(doc.Guides, g => !g.Vertical).Position);
    }

    [Fact]
    public void Cropping_DropsGuidesOutside_AndMovesTheText()
    {
        using var doc = Sample();
        DocumentTransforms.Crop(doc, new RectI(5, 1, 6, 5), null);
        Assert.Empty(doc.Guides);
        Assert.Equal((-2, 1), (doc.Layers[2].Text!.X, doc.Layers[2].Text!.Y));
    }

    [Fact]
    public void Cropping_ToAShape_MakesTextPixels_ButAFullRectangleDoesNot()
    {
        using var doc = Sample();
        DocumentTransforms.Crop(doc, new RectI(2, 1, 8, 7), SelectionMask.FromRectangle(14, 9, new RectI(2, 1, 8, 7), SelectionRenderingQuality.Aliased));
        Assert.NotNull(doc.Layers[2].Text);
        var hole = new byte[8 * 7];
        Array.Fill(hole, (byte)255);
        hole[10] = 0;
        DocumentTransforms.Crop(doc, new RectI(0, 0, 8, 7), new SelectionMask(8, 7, hole));
        Assert.Null(doc.Layers[2].Text);
        Assert.Equal(0, doc.Layers[2].Surface.Pixels[10].A);
    }

    [Fact]
    public void FourQuarterTurns_BringTheTextBack()
    {
        using var doc = Sample();
        var text = doc.Layers[2].Text!;
        for (int i = 0; i < 4; i++) DocumentTransforms.Rotate90(doc, clockwise: true);
        Assert.Equal(text with { AngleDegrees = 360 }, doc.Layers[2].Text);
        for (int i = 0; i < 4; i++) DocumentTransforms.Rotate90(doc, clockwise: false);
        Assert.Equal(text, doc.Layers[2].Text);
        DocumentTransforms.Mirror(doc, true, false);
        Assert.Null(doc.Layers[2].Text);
    }

    [Fact]
    public void Resizing_ScalesTextEvenly_OrMakesItPixels()
    {
        using var doc = Sample();
        void Resize(int w, int h) => DocumentTransforms.ApplyResize(doc, w, h,
            DocumentTransforms.Resample(doc.Layers.Select(l => (l.Surface, l.Mask?.Surface)), s => Resampler.Resample(s, w, h, ResamplingAlgorithm.Bilinear)));
        Resize(28, 18);
        var text = doc.Layers[2].Text!;
        // The letters, 4 px from the anchor at (3, 2), go from (7, 6) to (14, 12); the margin is still 4 px.
        Assert.Equal((40, 10, 8), (text.FontSize, text.X, text.Y));
        Assert.Equal((28, 18), (doc.Layers[0].Mask!.Width, doc.Layers[0].Mask!.Height));
        Assert.Equal(new[] { new Guide(true, 8), new Guide(false, 14) }, doc.Guides);
        Resize(28, 30);
        Assert.Null(doc.Layers[2].Text);
    }

    [Fact]
    public void LargerCanvas_ShowsEverythingOfTheNewArea()
    {
        using var doc = Sample();
        doc.ResizeCanvas(20, 15, 3, 4, ColorBgra.White);
        Assert.Equal(255, Layer.MaskValue(doc.Layers[0].Mask!.Surface[0, 0]));
        Assert.Equal((6, 6), (doc.Layers[2].Text!.X, doc.Layers[2].Text!.Y));
        using var flat = doc.Flatten();
        Assert.Equal(ColorBgra.White, flat[0, 0]);
    }

    [Fact]
    public void ChoosingAnotherLayer_EndsPaintingOnTheMask()
    {
        using var doc = Sample();
        doc.ActiveLayer.EditMask = true;
        Assert.Same(doc.ActiveLayer.Mask, doc.EditTarget);
        doc.ActiveLayerIndex = 0;
        doc.ActiveLayerIndex = 2;
        Assert.Same(doc.ActiveLayer, doc.EditTarget);
    }

    [Fact]
    public void MergingDown_WorksTheMasksIn()
    {
        using var doc = new Document(4, 4);
        doc.Layers[0].ReplaceSurface(new Surface(4, 4, ColorBgra.White));
        doc.AddLayer(new Layer(4, 4, "top", ColorBgra.Black) { Mask = new Layer(4, 4, "Mask", ColorBgra.Black) }, 1);
        doc.ActiveLayer.Mask!.Surface[1, 1] = ColorBgra.White;
        doc.MergeDown();
        Assert.Equal(ColorBgra.Black, doc.ActiveLayer.Surface[1, 1]);
        Assert.Equal(ColorBgra.White, doc.ActiveLayer.Surface[2, 2]);
        Assert.Null(doc.ActiveLayer.Mask);
    }
}
