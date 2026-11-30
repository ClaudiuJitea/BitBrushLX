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
