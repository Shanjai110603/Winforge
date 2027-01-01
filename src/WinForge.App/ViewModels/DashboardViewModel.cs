using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using WinForge.App.Services;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Events;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class DashboardViewModel : ObservableObject, IDisposable
{
    private readonly IEventBus _eventBus;
    private readonly IAuditRepository _auditRepo;
    private readonly ISystemMonitoringService _monitoringService;
    private DispatcherQueue? _dispatcherQueue;
    private readonly IDisposable _metricsSub;
    private readonly IDisposable _auditSub;

    [ObservableProperty]
    private double _cpuPercent;

    [ObservableProperty]
    private double _ramPercent;

    [ObservableProperty]
    private string _ramUsageText = "-- / -- GB";

    [ObservableProperty]
    private double _gpuPercent;

    [ObservableProperty]
    private string _gpuText = "—";

    [ObservableProperty]
    private string _gpuDetailText = string.Empty;

    [ObservableProperty]
    private double _diskPercent;

    [ObservableProperty]
    private string _diskUsageText = "-- / -- GB";

    [ObservableProperty]
    private string _networkSpeedText = "0 B/s ↓  0 B/s ↑";

    [ObservableProperty]
    private string _activeAdapterText = "Wi-Fi / Ethernet Active";

    [ObservableProperty]
    private double _networkActivityPercent;

    [ObservableProperty]
    private int _batteryPercent = 100;

    [ObservableProperty]
    private string _activeProfileName = "Balanced Profile";

    [ObservableProperty]
    private string _systemHealthScore = "Optimal (92/100)";

    [ObservableProperty]
    private string _batteryHealthBadge = "Detecting Battery...";

    [ObservableProperty]
    private string _driveSmartBadge = "Checking drive health...";

    public ObservableCollection<RecommendedAction> Opportunities { get; } = new();
    public ObservableCollection<AuditEntry> RecentAuditLogs { get; } = new();

    private readonly WinForge.Core.Hardware.IDeviceHealthService _deviceHealthService;

    public DashboardViewModel(
        IEventBus eventBus,
        IAuditRepository auditRepo,
        ISystemMonitoringService monitoringService,
        WinForge.Core.Hardware.IDeviceHealthService deviceHealthService,
        WinForge.Core.Profiles.IProfileService profiles)
    {
        _eventBus = eventBus;
        _auditRepo = auditRepo;
        _monitoringService = monitoringService;
        _deviceHealthService = deviceHealthService;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        ActiveProfileName = $"{profiles.Current} Profile";
        _eventBus.Subscribe<ProfileActivatedEvent>(e => _dispatcherQueue?.TryEnqueue(() => ActiveProfileName = $"{e.ProfileName} Profile"));

        // 1. Immediately sample and display real system hardware metrics
        var initial = _monitoringService.CurrentMetrics ?? _monitoringService.SampleMetrics();
        ApplyMetrics(initial);

        // 2. Load audit trail
        LoadRecentAuditLogs();

        // 3. Scan real system opportunities in the background
        _ = ScanRealSystemOpportunitiesAsync();

        // 4. Subscribe to live background metrics and audit events
        _metricsSub = _eventBus.Subscribe<MetricsUpdatedEvent>(OnMetricsUpdated);
        _auditSub = _eventBus.Subscribe<AuditLoggedEvent>(OnAuditLogged);
    }

    private async Task ScanRealSystemOpportunitiesAsync()
    {
        try
        {
            var bat = await _deviceHealthService.GetBatteryHealthAsync();
            _dispatcherQueue?.TryEnqueue(() =>
            {
                if (bat.HasBattery)
                {
                    BatteryHealthBadge = bat.IsHealthKnown
                        ? $"🔋 {bat.BatteryHealthPercent:F0}% Health ({bat.WearLevelPercent:F0}% Wear)"
                        : "🔋 Battery wear not reported";
                }
                else
                {
                    BatteryHealthBadge = "⚡ Desktop AC Power";
                }
            });

            var drives = await _deviceHealthService.GetDrivesHealthAsync();
            if (drives.Count > 0)
            {
                var primary = drives.MinBy(d => d.DriveIndex)!;
                _dispatcherQueue?.TryEnqueue(() =>
                {
                    DriveSmartBadge = $"Drive health: {primary.SmartStatus}";
                });
            }
        }
        catch { }

        await Task.Run(() =>
        {
            var discovered = new List<RecommendedAction>();

            // 1. Real Temp files scan
            try
            {
                long tempBytes = 0;
                var userTemp = Path.GetTempPath();
                if (Directory.Exists(userTemp))
                {
                    var dir = new DirectoryInfo(userTemp);
                    tempBytes += dir.EnumerateFiles("*", SearchOption.AllDirectories)
                                    .Take(2000)
                                    .Sum(f => { try { return f.Length; } catch { return 0; } });
                }

                if (tempBytes > 100 * 1024 * 1024) // > 100 MB
                {
                    var tempGb = Math.Round((double)tempBytes / (1024 * 1024 * 1024), 1);
                    discovered.Add(new RecommendedAction
                    {
                        Id = "opp-temp",
                        Title = $"{tempGb} GB Temporary Cache Recoverable",
                        WhyExplanation = "User temp folders and local cache files can be safely reclaimed to free disk space.",
                        Category = "Cleanup",
                        Risk = ActionRisk.Safe,
                        ActionCommand = "clean:temp",
                        ActionButtonText = "Preview Cleanup",
                        PotentialSavingBytes = tempBytes
                    });
                }
            }
            catch { }

            // 2. Real Startup applications scan
            try
            {
                var startupApps = new List<string>();
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (key != null)
                    {
                        startupApps.AddRange(key.GetValueNames());
                    }
                }
                using (var key = Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (key != null)
                    {
                        startupApps.AddRange(key.GetValueNames());
                    }
                }

                var distinctApps = startupApps.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToList();
                if (distinctApps.Count > 0)
                {
                    var previewList = string.Join(", ", distinctApps.Take(3));
                    discovered.Add(new RecommendedAction
                    {
                        Id = "opp-startup",
                        Title = $"{distinctApps.Count} Startup Applications Detected",
                        WhyExplanation = $"{previewList} are configured to launch automatically on Windows login.",
                        Category = "Startup",
                        Risk = ActionRisk.Review,
                        ActionCommand = "startup:review",
                        ActionButtonText = "Inspect Startup",
                        PotentialSavingBytes = 0
                    });
                }
            }
            catch { }

            // 3. Real Storage Capacity warning
            try
            {
                var drive = new DriveInfo("C");
                if (drive.IsReady)
                {
                    var usedBytes = drive.TotalSize - drive.AvailableFreeSpace;
                    var pct = (double)usedBytes / drive.TotalSize * 100.0;
                    if (pct > 70.0)
                    {
                        var freeGb = Math.Round((double)drive.AvailableFreeSpace / (1024 * 1024 * 1024), 0);
                        discovered.Add(new RecommendedAction
                        {
                            Id = "opp-storage",
                            Title = $"Drive C: Storage ({Math.Round(pct, 0)}% Full)",
                            WhyExplanation = $"{freeGb} GB remaining on primary partition. Run Storage Analyzer to identify space hogs.",
                            Category = "Storage",
                            Risk = ActionRisk.Review,
                            ActionCommand = "storage:analyze",
                            ActionButtonText = "Analyze Drive C:",
                            PotentialSavingBytes = 0
                        });
                    }
                }
            }
            catch { }

            // Dispatch update to UI thread
            void UpdateUi()
            {
                Opportunities.Clear();
                foreach (var item in discovered)
                {
                    Opportunities.Add(item);
                }
            }

            if (_dispatcherQueue != null && !_dispatcherQueue.HasThreadAccess)
            {
                _dispatcherQueue.TryEnqueue(UpdateUi);
            }
            else
            {
                UpdateUi();
            }
        });
    }

    private void LoadRecentAuditLogs()
    {
        RecentAuditLogs.Clear();
        var recents = _auditRepo.GetRecent(5);
        if (recents.Count == 0)
        {
            var seed = new AuditEntry
            {
                Id = 1,
                Timestamp = DateTime.UtcNow,
                ModuleId = "System",
                ActionId = "WinForge_Session_Started",
                Target = Environment.MachineName,
                RiskLevel = ActionRisk.Safe,
                IsUndoable = false,
                Status = "Success"
            };
            RecentAuditLogs.Add(seed);
        }
        else
        {
            foreach (var item in recents)
            {
                RecentAuditLogs.Add(item);
            }
        }
    }

    private void OnMetricsUpdated(MetricsUpdatedEvent evt)
    {
        _dispatcherQueue ??= DispatcherQueue.GetForCurrentThread();
        if (_dispatcherQueue != null && !_dispatcherQueue.HasThreadAccess)
        {
            _dispatcherQueue.TryEnqueue(() => ApplyMetrics(evt.Metrics));
        }
        else
        {
            ApplyMetrics(evt.Metrics);
        }
    }

    private void ApplyMetrics(SystemMetrics m)
    {
        CpuPercent = m.CpuPercent;
        RamPercent = Math.Round(m.RamPercent, 1);
        RamUsageText = $"{m.RamUsedGb:F1} / {m.RamTotalGb:F1} GB";
        GpuPercent = m.GpuPercent ?? 0;
        GpuText = m.GpuPercent is { } gpu ? $"{gpu:0.#} %" : "—";
        GpuDetailText = m.GpuPercent != null ? "Busiest part of the GPU" : "Not reported by this PC";
        DiskPercent = Math.Round(m.DiskPercent, 1);
        DiskUsageText = $"{m.DiskUsedGb:F0} / {m.DiskTotalGb:F0} GB";
        NetworkSpeedText = !string.IsNullOrEmpty(m.NetworkSpeedFormatted)
            ? m.NetworkSpeedFormatted
            : $"{m.NetworkDownloadMbps:F1} Mb/s ↓  {m.NetworkUploadMbps:F1} Mb/s ↑";
        ActiveAdapterText = !string.IsNullOrEmpty(m.ActiveNetworkAdapterName)
            ? m.ActiveNetworkAdapterName
            : "Wi-Fi / Ethernet Active";

        var maxRate = Math.Max(m.NetworkDownloadBytesPerSec, m.NetworkUploadBytesPerSec);
        NetworkActivityPercent = maxRate > 0
            ? Math.Clamp(Math.Round(Math.Log10(Math.Max(10, maxRate)) / 6.0 * 100.0, 0), 8, 100)
            : 0;

        BatteryPercent = m.BatteryPercent;
        UpdateHealthScore(m);
    }

    private void UpdateHealthScore(SystemMetrics m)
    {
        int score = 100;
        if (m.CpuPercent > 80) score -= 15;
        else if (m.CpuPercent > 50) score -= 5;

        if (m.RamPercent > 85) score -= 15;
        else if (m.RamPercent > 70) score -= 5;

        if (m.DiskPercent > 85) score -= 15;
        else if (m.DiskPercent > 70) score -= 8;

        string label = score >= 85 ? "Optimal" : score >= 70 ? "Good" : "Attention Needed";
        SystemHealthScore = $"{label} ({score}/100)";
    }

    private void OnAuditLogged(AuditLoggedEvent evt)
    {
        void UpdateAudit()
        {
            RecentAuditLogs.Insert(0, evt.Entry);
            if (RecentAuditLogs.Count > 10)
            {
                RecentAuditLogs.RemoveAt(RecentAuditLogs.Count - 1);
            }
        }

        if (_dispatcherQueue != null && !_dispatcherQueue.HasThreadAccess)
        {
            _dispatcherQueue.TryEnqueue(UpdateAudit);
        }
        else
        {
            UpdateAudit();
        }
    }

    [RelayCommand]
    private void DismissOpportunity(RecommendedAction? action)
    {
        if (action != null)
        {
            Opportunities.Remove(action);
        }
    }

    public void Dispose()
    {
        _metricsSub.Dispose();
        _auditSub.Dispose();
    }
}
