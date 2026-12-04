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

public sealed class PluginDeduplicationTests
{
    [Fact]
    public void PluginLoader_DoesNotListTheSamePluginTwice()
    {
        string first = Directory.CreateTempSubdirectory("bitbrush-plugin-a-").FullName;
        string second = Directory.CreateTempSubdirectory("bitbrush-plugin-b-").FullName;
        try
        {
            string source = typeof(SampleEffectPlugin).Assembly.Location;
            File.Copy(source, Path.Combine(first, Path.GetFileName(source)));
            File.Copy(source, Path.Combine(second, Path.GetFileName(source)));
            var result = new PluginLoader().LoadFromDirectories(new[] { first, second });
            Assert.Empty(result.Errors);
            Assert.Single(result.Plugins);
        }
        finally
        {
            Directory.Delete(first, recursive: true);
            Directory.Delete(second, recursive: true);
        }
    }
}
