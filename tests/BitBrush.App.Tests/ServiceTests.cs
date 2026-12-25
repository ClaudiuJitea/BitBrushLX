using System.Text.Json;
using BitBrush.App.Services;
using BitBrush.Core;
using BitBrush.Tools;
using Xunit;

namespace BitBrush.App.Tests;

public sealed class ServiceTests
{
    [Fact]
    public void TextRenderer_ProducesVisibleGlyphs()
    {
        var request = new TextRenderRequest("BitBrush", "Inter", 24, false, false, false, "Left", TextRenderingMode.Smooth,
            new ColorBgra(0, 0, 0, 255));
        using var surface = TextRenderer.Render(request);
        Assert.True(surface.Width > 10);
        Assert.True(surface.Height > 10);
        Assert.Contains(surface.Pixels, p => p.A > 0);
    }

    [Fact]
    public void AppSettings_RoundTripsJson()
    {
        var settings = new AppSettings
        {
            Theme = "Light",
            ShowPixelGrid = true,
            CheckerboardBrightness = 0.7,
            RecentFiles = { "/tmp/a.png" },
        };
        var json = JsonSerializer.Serialize(settings);
        var restored = JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.Equal("Light", restored.Theme);
        Assert.True(restored.ShowPixelGrid);
        Assert.Equal(0.7, restored.CheckerboardBrightness);
        Assert.Contains("/tmp/a.png", restored.RecentFiles);
    }
}

public sealed class ToolOptionsStoreTests
{
    [Fact]
    public void RemembersEveryOption_ExceptTheTextAndSelectionModes()
    {
        var options = new BitBrush.Tools.ToolOptions
        {
            FontFamily = "Serif", FontSize = 72.5, FontBold = true, PenWidth = 7, DashStyle = "Dot", ShapeOpacity = 90, BrushSmoothing = 40,
            TextContent = "secret", SelectionMode = SelectionCombineMode.Exclude, SelectionDrawMode = SelectionDrawMode.FixedSize, SelectionFixedWidth = 99,
        };
        var store = new Dictionary<string, string>();
        ToolOptionsStore.Save(options, store);
        var loaded = new BitBrush.Tools.ToolOptions();
        ToolOptionsStore.Load(loaded, store);
        Assert.Equal(("Serif", 72.5, true, 7.0, "Dot", (byte)90, 40, 99), (loaded.FontFamily, loaded.FontSize, loaded.FontBold, loaded.PenWidth, loaded.DashStyle, loaded.ShapeOpacity, loaded.BrushSmoothing, loaded.SelectionFixedWidth));
        Assert.Equal(("", SelectionCombineMode.Replace, SelectionDrawMode.Normal), (loaded.TextContent, loaded.SelectionMode, loaded.SelectionDrawMode));
    }

    [Fact]
    public void IgnoresValuesThatMakeNoSense()
    {
        var loaded = new BitBrush.Tools.ToolOptions();
        ToolOptionsStore.Load(loaded, new Dictionary<string, string> { ["BrushWidth"] = "NaN", ["Opacity"] = "0", ["BlendMode"] = "9999", ["PencilSize"] = "lots", ["FontSize"] = "-3", ["Tolerance"] = "4000" });
        Assert.Equal((10.0, (byte)1, LayerBlendMode.Normal, 1, 4.0, 100), (loaded.BrushWidth, loaded.Opacity, loaded.BlendMode, loaded.PencilSize, loaded.FontSize, loaded.Tolerance));
    }
}

public sealed class TextFallbackTests
{
    private static BitBrush.Tools.TextRenderRequest Request(string text, ColorBgra color)
        => new(text, TextRenderer.DefaultFontFamily(), 40, false, false, false, "Left", TextRenderingMode.Smooth, color);

    [Fact]
    public void ColoredText_HasNoDarkEdges()
    {
        using var text = TextRenderer.Render(Request("Sage", new ColorBgra(0, 0, 255, 255)));
        Assert.Contains(text.Pixels, p => p.A is > 0 and < 255);
        Assert.All(text.Pixels.Where(p => p.A > 8), p => Assert.True(p.R >= 235 && p.G <= 8 && p.B <= 8, p.ToHex()));
    }

    [Fact]
    public void MissingCharacters_ComeFromAnotherFont_AndTheCaretFollows()
    {
        if (SkiaSharp.SKFontManager.Default.MatchCharacter(0x65E5) is null) return; // no such font on this machine
        // The boxes drawn for characters a font lacks all look the same; real ones do not.
        using var one = TextRenderer.Render(Request("日", ColorBgra.Black));
        using var other = TextRenderer.Render(Request("本", ColorBgra.Black));
        Assert.False(one.Pixels.AsSpan().SequenceEqual(other.Pixels));
        var request = Request("A日B", ColorBgra.Black);
        double[] carets = Enumerable.Range(0, 4).Select(i => TextRenderer.Measure(request, i).CaretX).ToArray();
        Assert.True(carets[0] < carets[1] && carets[1] + 20 < carets[2] && carets[2] < carets[3]);
    }
}
