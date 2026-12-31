using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Maintenance;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class SystemMaintenanceViewModel : ObservableObject
{
    private readonly ISystemCleaner _systemCleaner;
    private readonly IAuditRepository _auditRepository;

    public SystemMaintenanceViewModel(ISystemCleaner systemCleaner, IAuditRepository auditRepository)
    {
        _systemCleaner = systemCleaner;
        _auditRepository = auditRepository;
    }

    [ObservableProperty]
    private ObservableCollection<JunkCategoryItem> _junkCategories = new();

    [ObservableProperty]
    private ObservableCollection<WindowsServiceItem> _essentialServices = new();

    [ObservableProperty]
    private DiskHealthStatus? _diskHealth;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Ready to scan system cache and temp files.";

    [ObservableProperty]
    private string _totalJunkSizeFormatted = "0 B";

    [ObservableProperty]
    private int _totalJunkFiles;

    [ObservableProperty]
    private bool _hasJunkItems;

    [RelayCommand]
    public async Task ScanJunkAsync()
    {
        IsBusy = true;
        StatusMessage = "Scanning system temp folders, caches, and error logs...";
        JunkCategories.Clear();

        try
        {
            var categories = await _systemCleaner.ScanJunkAsync();

            JunkCategories.Clear();
            long totalBytes = 0;
            int totalFiles = 0;

            foreach (var cat in categories)
            {
                JunkCategories.Add(cat);
                totalBytes += cat.SizeBytes;
                totalFiles += cat.FileCount;
            }

            TotalJunkSizeFormatted = FormatBytes(totalBytes);
            TotalJunkFiles = totalFiles;
            HasJunkItems = totalBytes > 0;

            StatusMessage = $"Scan complete: Found {TotalJunkFiles:N0} temporary/cache files ({TotalJunkSizeFormatted}) ready for safe cleanup.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error scanning: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task CleanSelectedAsync()
    {
        var selected = JunkCategories.Where(c => c.IsSelected && c.SizeBytes > 0).ToList();
        if (selected.Count == 0)
        {
            StatusMessage = "No categories selected or no files to clean.";
            return;
        }

        IsBusy = true;
        StatusMessage = "Safely purging unlocked temporary and cache files older than 24 hours...";

        try
        {
            var result = await _systemCleaner.CleanJunkAsync(selected, olderThanHours: 24);

            StatusMessage = $"Clean complete: Reclaimed {result.FormattedBytesReclaimed} ({result.TotalFilesDeleted:N0} files removed). {result.FailedFilesCount} locked file(s) safely skipped.";

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "system_maintenance",
                ActionId = "junk_clean",
                Target = $"{result.CleanedCategories.Count} categories",
                DetailsJson = $"{{\"deletedFiles\": {result.TotalFilesDeleted}, \"bytesReclaimed\": {result.TotalBytesReclaimed}}}",
                RiskLevel = ActionRisk.Review,
                IsUndoable = false,
                Status = "Success"
            });

            // Rescan
            await ScanJunkAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error cleaning: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task FlushDnsAsync()
    {
        IsBusy = true;
        StatusMessage = "Flushing Windows DNS Resolver Cache...";

        try
        {
            var result = await _systemCleaner.FlushDnsAsync();
            StatusMessage = result.Success ? result.Message : $"Failed: {result.ErrorMessage}";

            if (result.Success)
            {
                await _auditRepository.InsertAsync(new AuditEntry
                {
                    ModuleId = "system_maintenance",
                    ActionId = "flush_dns",
                    Target = "DNS Resolver",
                    DetailsJson = "{}",
                    RiskLevel = ActionRisk.Safe,
                    Status = "Success"
                });
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task RestartExplorerAsync()
    {
        IsBusy = true;
        StatusMessage = "Restarting Windows Explorer shell...";

        try
        {
            var result = await _systemCleaner.RestartExplorerAsync();
            StatusMessage = result.Success ? result.Message : $"Failed: {result.ErrorMessage}";

            if (result.Success)
            {
                await _auditRepository.InsertAsync(new AuditEntry
                {
                    ModuleId = "system_maintenance",
                    ActionId = "restart_explorer",
                    Target = "explorer.exe",
                    DetailsJson = "{}",
                    RiskLevel = ActionRisk.Safe,
                    Status = "Success"
                });
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
        int counter = 0;
        decimal number = bytes;
        while (Math.Round(number / 1024) >= 1)
        {
            number /= 1024;
            counter++;
        }
        return $"{number:n1} {suffixes[counter]}";
    }

    [RelayCommand]
    public async Task RefreshServicesAsync()
    {
        IsBusy = true;
        StatusMessage = "Querying essential Windows background services...";

        try
        {
            var services = await _systemCleaner.GetEssentialServicesAsync();
            EssentialServices.Clear();
            foreach (var s in services)
            {
                EssentialServices.Add(s);
            }
            StatusMessage = $"Loaded {EssentialServices.Count} Windows background services.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Service query error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task RestartServiceAsync(string serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceName)) return;

        IsBusy = true;
        StatusMessage = $"Restarting service '{serviceName}'...";

        try
        {
            var result = await _systemCleaner.RestartServiceAsync(serviceName);
            StatusMessage = result.Success ? result.Message : $"Failed: {result.ErrorMessage}";

            if (result.Success)
            {
                await _auditRepository.InsertAsync(new AuditEntry
                {
                    ModuleId = "system_maintenance",
                    ActionId = "restart_service",
                    Target = serviceName,
                    DetailsJson = $"{{\"service\": \"{serviceName}\"}}",
                    RiskLevel = ActionRisk.Review,
                    Status = "Success"
                });

                await RefreshServicesAsync();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task CheckDiskHealthAsync()
    {
        IsBusy = true;
        StatusMessage = "Querying NTFS volume integrity and file table health for drive C:...";

        try
        {
            DiskHealth = await _systemCleaner.CheckDiskHealthAsync("C:");
            StatusMessage = DiskHealth.StatusMessage;

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "system_maintenance",
                ActionId = "disk_health_check",
                Target = "C:",
                DetailsJson = $"{{\"healthState\": \"{DiskHealth.HealthState}\", \"isDirty\": {DiskHealth.IsDirty}}}",
                RiskLevel = ActionRisk.Safe,
                Status = "Success"
            });
        }
        catch (Exception ex)
        {
            StatusMessage = $"Disk diagnostic error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
