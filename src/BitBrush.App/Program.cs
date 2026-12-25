using Avalonia;

namespace BitBrush.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        BitBrush.App.Services.CrashLog.Watch();
        BitBrush.App.Services.StartupNotification.Capture();
        App.StartupFiles.AddRange(args.Where(File.Exists));
        App.SingleInstance = new BitBrush.App.Services.SingleInstance();
        if (!App.SingleInstance.TryAcquire(App.StartupFiles))
        {
            App.SingleInstance.Dispose();
            App.SingleInstance = null;
            // The files went to the running instance; end this launch's busy cursor now.
            BitBrush.App.Services.StartupNotification.Complete();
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
            // WM_CLASS must equal the desktop entry's StartupWMClass so the shell ties the window to its
            // launcher: correct dock icon and window grouping.
            .With(new X11PlatformOptions { WmClass = "bitbrushlx" })
            .WithInterFont()
            .LogToTrace();
}
