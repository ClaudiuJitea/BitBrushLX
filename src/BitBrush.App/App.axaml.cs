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
    public static AppSettings Settings { get; internal set; } = new();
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
        CrashLog.Folder = SettingsService.CacheDirectory;
        RequestedThemeVariant = Settings.Theme switch
        {
            "Light" => ThemeVariant.Light,
            "Default" => ThemeVariant.Default,
            _ => ThemeVariant.Dark,
        };
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) => e.Handled = window.HandleUnexpectedError(e.Exception);
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            _ = Task.Run(SettingsService.DeleteOldHistory);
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
