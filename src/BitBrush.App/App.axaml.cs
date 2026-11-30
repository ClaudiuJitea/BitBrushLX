using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Controls;
using Avalonia.Styling;
using BitBrush.App.Services;
using Microsoft.Extensions.DependencyInjection;

namespace BitBrush.App;

public sealed partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();
    public static SettingsService SettingsService { get; private set; } = null!;
    public static List<string> StartupFiles { get; } = new();
    public static SingleInstance? SingleInstance { get; set; }
    public static IServiceProvider Services { get; private set; } = null!;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Services = CompositionRoot.Build();
        SettingsService = Services.GetRequiredService<SettingsService>();
        Settings = SettingsService.Load();
        RequestedThemeVariant = Settings.Theme switch
        {
            "Light" => ThemeVariant.Light,
            "Default" => ThemeVariant.Default,
            _ => ThemeVariant.Dark,
        };
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        }
        base.OnFrameworkInitializationCompleted();
    }

    public static void ApplyTheme(string theme)
    {
        Settings.Theme = theme;
        Current!.RequestedThemeVariant = theme switch
        {
            "Light" => ThemeVariant.Light,
            "Default" => ThemeVariant.Default,
            _ => ThemeVariant.Dark,
        };
        SettingsService.Save(Settings);
    }
}

/// <summary>Composition root (Microsoft.Extensions.DependencyInjection).</summary>
public static class CompositionRoot
{
    public static IServiceProvider Build()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<BitBrush.Plugins.PluginLoader>();
        return Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
    }
}
