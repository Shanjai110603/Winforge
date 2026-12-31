using System.Diagnostics;
using WinForge.Core.Events;

namespace WinForge.App.Services;

public interface INotificationService : IDisposable
{
    void Initialize();
    void ShowNotification(string title, string message, string severity = "Info");
    void ShowStorageAlert(string driveLetter, double usedPercent, long freeSpaceBytes);
}

public class NotificationService : INotificationService
{
    private readonly IEventBus _eventBus;
    private readonly ISystemTrayService _trayService;
    private IDisposable? _notificationSub;
    private IDisposable? _storageSub;
    private bool _isDisposed;

    public NotificationService(IEventBus eventBus, ISystemTrayService trayService)
    {
        _eventBus = eventBus;
        _trayService = trayService;
    }

    public void Initialize()
    {
        // Subscribe to app-wide notification requests (e.g., from Automation Engine, Profile Switcher)
        _notificationSub = _eventBus.Subscribe<NotificationRequestedEvent>(e =>
        {
            ShowNotification(e.Title, e.Message, e.Severity);
        });

        // Subscribe to Storage Guardian threshold alerts
        _storageSub = _eventBus.Subscribe<StorageThresholdAlertEvent>(e =>
        {
            ShowStorageAlert(e.DriveLetter, e.UsedPercent, e.FreeSpaceBytes);
        });
    }

    public void ShowNotification(string title, string message, string severity = "Info")
    {
        var trayType = severity.ToLowerInvariant() switch
        {
            "warning" => TrayNotificationType.Warning,
            "error" => TrayNotificationType.Error,
            _ => TrayNotificationType.Info
        };

        _trayService.ShowNotification(title, message, trayType);
    }

    public void ShowStorageAlert(string driveLetter, double usedPercent, long freeSpaceBytes)
    {
        var freeGb = Math.Round((double)freeSpaceBytes / (1024 * 1024 * 1024), 1);
        var title = $"Storage Guardian: Drive {driveLetter} Low Space";
        var message = $"Partition {driveLetter} is {Math.Round(usedPercent, 0)}% full ({freeGb} GB remaining). Open Storage Studio to reclaim space.";

        _trayService.ShowNotification(title, message, TrayNotificationType.Warning);
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        _notificationSub?.Dispose();
        _storageSub?.Dispose();
    }
}
