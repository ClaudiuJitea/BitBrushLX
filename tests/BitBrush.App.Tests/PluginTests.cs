using BitBrush.Plugins;
using BitBrush.SamplePlugin;
using Xunit;

namespace BitBrush.App.Tests;

public sealed class PluginTests
{
    [Fact]
    public void SamplePlugin_ExposesEffect()
    {
        var plugin = new SampleEffectPlugin();
        var effects = plugin.CreateEffects().ToList();
        Assert.Single(effects);
        Assert.Equal("Vintage (sample)", effects[0].Name);
        Assert.NotEmpty(effects[0].Properties);
    }

    [Fact]
    public void PluginLoader_MissingDirectoryIsNotAnError()
    {
        var loader = new PluginLoader();
        var result = loader.LoadFromDirectories(new[] { Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")) });
        Assert.Empty(result.Plugins);
        Assert.Empty(result.Errors);
    }
}
