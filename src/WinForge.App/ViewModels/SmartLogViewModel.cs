using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Logging;

namespace WinForge.App.ViewModels;

public partial class SmartLogViewModel : ObservableObject
{
    private readonly ISmartLogMonitorService _logService;

    public SmartLogViewModel(ISmartLogMonitorService logService)
    {
        _logService = logService;
        _ = RefreshLogsAsync();
    }

    [ObservableProperty]
    private ObservableCollection<SmartLogItem> _logs = new();

    [ObservableProperty]
    private SmartLogCategory? _selectedCategory;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusMessage = "Loading system event logs...";

    [RelayCommand]
    public async Task RefreshLogsAsync()
    {
        IsLoading = true;
        StatusMessage = "Translating Windows Event logs into plain-English diagnostics...";

        try
        {
            var list = await _logService.GetRecentLogsAsync(SelectedCategory, 60);
            Logs.Clear();
            foreach (var item in list) Logs.Add(item);

            StatusMessage = $"Translated {list.Count} events from the last 7 days.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Log error: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task FilterCategoryAsync(string? catName)
    {
        SelectedCategory = catName switch
        {
            "Crashes" => SmartLogCategory.AppCrash,
            "System" => SmartLogCategory.SystemHardware,
            "SignIns" => SmartLogCategory.SecuritySignIn,
            _ => null
        };
        await RefreshLogsAsync();
    }

    [RelayCommand]
    public async Task ExportReportAsync()
    {
        StatusMessage = "Generating diagnostic report...";
        try
        {
            var path = await _logService.ExportHealthLogReportAsync();
            StatusMessage = $"Exported diagnostic report to {path}";
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = $"Export failed: {ex.Message}";
        }
    }
}
