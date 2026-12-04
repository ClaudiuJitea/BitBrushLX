using System.Diagnostics;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BitBrush.App.Dialogs;
using BitBrush.App.Services;

namespace BitBrush.App;

public sealed partial class MainWindow
{
    private readonly UpdateService _updates = new();
    private readonly CancellationTokenSource _updateCts = new();
    private bool _updateCheckRunning;

    /// <summary>Starts the once-a-day background check a few seconds after the window opens.</summary>
    private void ScheduleAutomaticUpdateCheck()
    {
        if (!UpdateService.IsAutomaticCheckDue(App.Settings, DateTime.UtcNow)) return;
        DispatcherTimer.RunOnce(async () => await CheckForUpdatesAsync(manual: false), TimeSpan.FromSeconds(4));
    }

    private async void CheckForUpdates_Click(object? sender, RoutedEventArgs e) => await CheckForUpdatesAsync(manual: true);

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (_updateCheckRunning) return;
        _updateCheckRunning = true;
        try
        {
            if (manual) StatusMessage.Text = "Checking for updates…";
            var current = UpdateService.CurrentVersion;
            UpdateCheckResult result;
            try
            {
                result = await _updates.CheckAsync(current, _updateCts.Token);
            }
            catch (OperationCanceledException)
            {
                return; // Window closing.
            }

            if (result.Status != UpdateCheckStatus.Failed)
            {
                App.Settings.LastUpdateCheckUtc = DateTime.UtcNow;
                App.SettingsService.Save(App.Settings);
            }

            switch (result.Status)
            {
                case UpdateCheckStatus.UpdateAvailable when result.Update is { } update:
                    if (!manual && string.Equals(App.Settings.SkippedUpdateVersion, update.Version.ToString(3), StringComparison.Ordinal))
                        return;
                    StatusMessage.Text = $"BitBrushLX {update.Version.ToString(3)} is available.";
                    // Don't stack a startup notice on top of another dialog (e.g. crash recovery); the status bar has it.
                    if (!manual && OwnedWindows.Count > 0) return;
                    await ShowUpdateDialogAsync(update, current, offerSkip: !manual);
                    break;
                case UpdateCheckStatus.UpToDate:
                    if (!manual) return;
                    StatusMessage.Text = "BitBrushLX is up to date.";
                    ShowMessage("Check for Updates", $"You're running the latest version of BitBrushLX ({current.ToString(3)}).");
                    break;
                default:
                    if (!manual) return; // Offline at startup is not worth an interruption.
                    StatusMessage.Text = "Update check failed.";
                    ShowMessage("Check for Updates", $"Could not check for updates.\n{result.Error}\n\nReleases are also listed at {UpdateService.ReleasesPage}");
                    break;
            }
        }
        finally
        {
            _updateCheckRunning = false;
        }
    }

    private async Task ShowUpdateDialogAsync(UpdateInfo update, Version current, bool offerSkip)
    {
        var choice = await new UpdateDialog(update, current, offerSkip).ShowDialog<UpdateChoice>(this);
        switch (choice)
        {
            case UpdateChoice.Download:
                try { Process.Start(new ProcessStartInfo("xdg-open", update.Url) { UseShellExecute = false }); }
                catch (Exception) { ShowMessage("Check for Updates", $"Open this page to download the update:\n{update.Url}"); }
                break;
            case UpdateChoice.Skip:
                App.Settings.SkippedUpdateVersion = update.Version.ToString(3);
                App.SettingsService.Save(App.Settings);
                break;
        }
    }
}
