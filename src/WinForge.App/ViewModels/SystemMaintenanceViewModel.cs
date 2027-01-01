using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.App.Services;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Maintenance;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class SystemMaintenanceViewModel : ObservableObject
{
    private readonly ISystemCleaner _systemCleaner;
    private readonly IAuditRepository _auditRepository;
    private readonly IConfirmationService _confirmation;

    public SystemMaintenanceViewModel(ISystemCleaner systemCleaner, IAuditRepository auditRepository, IConfirmationService confirmation)
    {
        _systemCleaner = systemCleaner;
        _auditRepository = auditRepository;
        _confirmation = confirmation;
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
            HasJunkItems = totalFiles > 0;
            int inaccessible = categories.Sum(c => c.InaccessibleFolders);

            StatusMessage = $"Found {TotalJunkFiles:N0} files ({TotalJunkSizeFormatted}) that can be deleted." +
                (inaccessible > 0 ? $" {inaccessible:N0} folders could not be opened without administrator rights." : string.Empty);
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
        var selected = JunkCategories.Where(c => c.IsSelected && c.FileCount > 0).ToList();
        if (selected.Count == 0)
        {
            StatusMessage = "No categories selected or no files to clean.";
            return;
        }

        var result = await ConfirmAndCleanAsync(selected);
        if (result == null) return;

        // Show the remaining size, but keep the outcome on screen.
        await ScanJunkAsync();
        StatusMessage = result.Message;
    }

    /// <summary>Scan, confirm and clean in one step, for the tray menu and command palette.</summary>
    public async Task<ActionResult> QuickCleanAsync()
    {
        if (IsBusy) return ActionResult.Fail("Another maintenance task is still running.");

        var categories = await _systemCleaner.ScanJunkAsync();
        var selected = categories.Where(c => c.IsSelected && c.FileCount > 0).ToList();
        if (selected.Count == 0) return ActionResult.Ok("There is nothing to clean.");

        return await ConfirmAndCleanAsync(selected) ?? ActionResult.Fail("Cancelled. Nothing was deleted.");
    }

    /// <summary>Returns null if the user cancelled.</summary>
    private async Task<ActionResult?> ConfirmAndCleanAsync(IReadOnlyList<JunkCategoryItem> selected)
    {
        if (!await _confirmation.ConfirmAsync(_systemCleaner.GenerateCleanPreview(selected), "Delete"))
        {
            StatusMessage = "Cancelled. Nothing was deleted.";
            return null;
        }

        IsBusy = true;
        StatusMessage = "Deleting temporary files...";

        try
        {
            var result = await _systemCleaner.CleanJunkAsync(selected);
            StatusMessage = result.Summary;

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "system_maintenance",
                ActionId = "junk_clean",
                Target = string.Join(", ", selected.Select(c => c.Name)),
                DetailsJson = $"{{\"deletedFiles\": {result.TotalFilesDeleted}, \"bytesReclaimed\": {result.TotalBytesReclaimed}, \"failedFiles\": {result.FailedFilesCount}}}",
                RiskLevel = ActionRisk.Review,
                IsUndoable = false,
                Status = result.RemovedAnything ? "Success" : "Failed"
            });

            return result.RemovedAnything ? ActionResult.Ok(result.Summary, result.TotalFilesDeleted) : ActionResult.Fail(result.Summary);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error cleaning: {ex.Message}";
            return ActionResult.Fail(StatusMessage);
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
    public async Task RepairWindowsAsync()
    {
        if (!await _confirmation.ConfirmAsync(new ActionPreview
            {
                Title = "Repair Windows files?",
                Explanation = "Windows checks its own files and replaces damaged ones. This often takes 15 to 45 minutes and may download files. Your documents are not touched.",
                Risk = ActionRisk.Review
            }, "Repair")) return;

        var result = await Task.Run(WindowsRepair.Start); // Waits while Windows asks for permission
        StatusMessage = result.Success ? result.Message : result.ErrorMessage ?? result.Message;
        if (!result.Success) return;

        await _auditRepository.InsertAsync(new AuditEntry
        {
            ModuleId = "system_maintenance",
            ActionId = "repair_windows",
            Target = "Windows system files",
            DetailsJson = "{}",
            RiskLevel = ActionRisk.Review,
            Status = "Started"
        });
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
