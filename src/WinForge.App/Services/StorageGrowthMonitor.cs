using Serilog;
using WinForge.Core.Storage;
using WinForge.Settings;

namespace WinForge.App.Services;

/// <summary>Once a month, if the user turned it on, looks for folders that grew a lot and says so.</summary>
public class StorageGrowthMonitor
{
    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(10);

    private readonly IStorageHistoryService _history;
    private readonly ISettingsManager _settings;
    private readonly INotificationService _notifications;
    private bool _started;

    public StorageGrowthMonitor(IStorageHistoryService history, ISettingsManager settings, INotificationService notifications)
    {
        _history = history;
        _settings = settings;
        _notifications = notifications;
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _ = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        await Task.Delay(FirstCheckDelay); // Leave Windows alone while it is starting
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await CheckAsync();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Monthly storage check failed");
            }
        } while (await timer.WaitForNextTickAsync());
    }

    private async Task CheckAsync()
    {
        var storage = _settings.Storage;
        if (!storage.MonthlyGrowthCheck || DateTime.UtcNow - storage.LastGrowthCheckUtc < TimeSpan.FromDays(30)) return;

        // Recorded first, so a drive that cannot be scanned is not tried again every hour.
        _settings.UpdateStorage(s => s with { LastGrowthCheckUtc = DateTime.UtcNow });
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!;
        var report = await _history.CheckMonthlyGrowthAsync(drive);
        if (report == null || report.Folders.Count == 0) return;

        var biggest = report.Folders[0];
        var more = report.Folders.Count > 1 ? $" {report.Folders.Count - 1} more folders grew too." : string.Empty;
        _notifications.ShowNotification("Your drive is filling up",
            $"{biggest.FullPath} grew by {DeletionAdvisor.FormatBytes(biggest.GrowthBytes)} since {report.SinceUtc.ToLocalTime():yyyy-MM-dd}.{more} Open Storage in WinForge to see what you can remove.",
            "Warning");
    }
}
