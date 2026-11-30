using Avalonia;

namespace BitBrush.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        App.StartupFiles.AddRange(args.Where(File.Exists));
        App.SingleInstance = new BitBrush.App.Services.SingleInstance();
        if (!App.SingleInstance.TryAcquire(App.StartupFiles))
        {
            App.SingleInstance.Dispose();
            App.SingleInstance = null;
            return 0;
        }
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            App.SingleInstance?.Dispose();
            App.SingleInstance = null;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
