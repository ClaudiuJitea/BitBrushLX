using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace BitBrush.App.Services;

/// <summary>Keeps a record of unexpected errors on this computer, for a bug report. Nothing is ever sent anywhere.</summary>
public static class CrashLog
{
    private const int MaxLength = 256 * 1024;
    private static readonly object Gate = new();

    /// <summary>The folder of the log; until the settings are loaded, the one they use by default.</summary>
    public static string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BitBrushLX");

    public static string FilePath => Path.Combine(Folder, "errors.log");

    /// <summary>Record errors that nothing else catches, on any thread.</summary>
    public static void Watch()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write(e.ExceptionObject as Exception, "The app stopped because of this error");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write(e.Exception, "Background task");
            e.SetObserved();
        };
    }

    public static void Write(Exception? error, string where)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                // Keep the newest part of a log that has grown long.
                string old = File.Exists(FilePath) ? File.ReadAllText(FilePath) : "";
                if (old.Length > MaxLength) old = old[^(MaxLength / 2)..];
                File.WriteAllText(FilePath, old + Describe(error, where));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // An error in the error log must not cause the next one.
        }
    }

    internal static string Describe(Exception? error, string where)
    {
        var version = typeof(CrashLog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        return new StringBuilder()
            .AppendLine($"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} — {where}")
            .AppendLine($"BitBrushLX {version}, {RuntimeInformation.OSDescription}, {RuntimeInformation.OSArchitecture}, .NET {Environment.Version}, session {Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "unknown"}")
            .AppendLine(error?.ToString() ?? "No details are known.")
            .AppendLine()
            .ToString();
    }
}
