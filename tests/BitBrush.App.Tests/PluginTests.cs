using BitBrush.Imaging;
using BitBrush.Core;
using BitBrush.App.Services;
using BitBrush.App.Dialogs;
using Avalonia.VisualTree;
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

public sealed class PluginManagerTests
{
    private static string SampleFile => typeof(SampleEffectPlugin).Assembly.Location;

    /// <summary>A manager over empty folders. The tests run in portable mode, so the user's real plugins are never touched.</summary>
    private static void WithManager(Action<PluginManager, string> test) => Headless.Run(() =>
    {
        string folder = App.SettingsService.PluginEffectDirectory;
        Assert.StartsWith(AppContext.BaseDirectory, folder);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        string bundled = Directory.CreateTempSubdirectory("bitbrush-bundled-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(bundled, "Effects"));
            var manager = new PluginManager(new PluginLoader(), App.SettingsService, App.Settings, bundled);
            test(manager, Path.Combine(bundled, "Effects"));
        }
        finally
        {
            foreach (var effect in new SampleEffectPlugin().CreateEffects()) EffectRegistry.Unregister(effect.Id);
            Directory.Delete(bundled, recursive: true);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public void AddSwitchOffAndRemove_TakeEffectAtOnce() => WithManager((manager, _) =>
    {
        manager.Load();
        Assert.Empty(manager.Entries);
        int changes = 0;
        manager.Changed += () => changes++;

        var (added, message) = manager.Add(SampleFile);
        Assert.NotNull(added);
        Assert.Contains("was added", message);
        Assert.False(added!.IsBundled);
        Assert.NotNull(EffectRegistry.Find("sample.vintage"));

        manager.SetEnabled(added, false);
        Assert.Null(EffectRegistry.Find("sample.vintage"));
        // Remembered: a new session starts with it switched off.
        var later = new PluginManager(new PluginLoader(), App.SettingsService, App.SettingsService.Load(), Path.GetTempPath());
        later.Load();
        Assert.False(Assert.Single(later.Entries).IsEnabled);
        Assert.Null(EffectRegistry.Find("sample.vintage"));

        manager.SetEnabled(added, true);
        Assert.NotNull(EffectRegistry.Find("sample.vintage"));
        manager.Remove(added);
        Assert.Null(EffectRegistry.Find("sample.vintage"));
        Assert.Empty(manager.Entries);
        Assert.Empty(Directory.GetFiles(App.SettingsService.PluginEffectDirectory));
        Assert.Equal(4, changes);
    });

    [Fact]
    public void Add_RefusesFilesThatAreNoPlugin_AndPluginsTheAppAlreadyHas() => WithManager((manager, bundled) =>
    {
        File.Copy(SampleFile, Path.Combine(bundled, "Sample.dll"));
        manager.Load();
        var entry = Assert.Single(manager.Entries);
        Assert.True(entry.IsBundled);
        Assert.Throws<InvalidOperationException>(() => manager.Remove(entry));
        Assert.Contains("already included", manager.Add(SampleFile).Message);
        Assert.Contains("could not be added", manager.Add(typeof(Surface).Assembly.Location).Message);
        Assert.False(Directory.Exists(App.SettingsService.PluginEffectDirectory));
        Assert.Single(manager.Entries);
    });

    [Fact]
    public void Add_OfANewerFile_ReplacesTheOldOne() => WithManager((manager, _) =>
    {
        manager.Load();
        Assert.NotNull(manager.Add(SampleFile).Added);
        string renamed = Path.Combine(Directory.CreateTempSubdirectory("bitbrush-newer-").FullName, "SampleV2.dll");
        File.Copy(SampleFile, renamed);
        Assert.Contains("after a restart", manager.Add(renamed).Message);
        Assert.Equal("SampleV2.dll", Path.GetFileName(Assert.Single(Directory.GetFiles(App.SettingsService.PluginEffectDirectory))));
        Directory.Delete(Path.GetDirectoryName(renamed)!, recursive: true);
    });

    [Fact]
    public void BuiltInEffects_CannotBeUnregistered()
    {
        Assert.False(EffectRegistry.Unregister("gaussian-blur"));
        Assert.NotNull(EffectRegistry.Find("gaussian-blur"));
    }

    [Fact]
    public void Dialog_ListsPlugins_AndFindsThemByEffect() => WithManager((manager, bundled) =>
    {
        File.Copy(SampleFile, Path.Combine(bundled, "Sample.dll"));
        File.WriteAllText(Path.Combine(bundled, "Broken.dll"), "not a library");
        manager.Load();
        var dialog = new PluginsDialog(manager, "/nowhere", _ => { });
        dialog.Show();
        string Texts() => string.Join("|", dialog.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Inlines?.Text ?? t.Text));
        Assert.Contains("Broken.dll could not be loaded", Texts());
        Assert.Contains("1 plugin, 1 effect", Texts());
        dialog.Query = "vintage";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        dialog.UpdateLayout();
        Assert.Contains("Vintage (sample)", Texts());
        dialog.Query = "zzz";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        dialog.UpdateLayout();
        Assert.Contains("Nothing matches.", Texts());
        dialog.Close();
    });
}
