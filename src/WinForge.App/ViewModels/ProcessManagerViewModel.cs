using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Processes;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class ProcessManagerViewModel : ObservableObject
{
    private readonly IProcessManager _processManager;
    private readonly IAuditRepository _auditRepository;
    private readonly WinForge.App.Services.IConfirmationService _confirmation;
    private List<ProcessInfoItem> _allProcesses = new();

    public ProcessManagerViewModel(IProcessManager processManager, IAuditRepository auditRepository, WinForge.App.Services.IConfirmationService confirmation)
    {
        _confirmation = confirmation;
        _processManager = processManager;
        _auditRepository = auditRepository;
    }

    [ObservableProperty]
    private ObservableCollection<ProcessInfoItem> _filteredProcesses = new();

    [ObservableProperty]
    private ObservableCollection<ProcessInfoItem> _resourceHogs = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedProcess))]
    private ProcessInfoItem? _selectedProcess;

    public bool HasSelectedProcess => SelectedProcess != null;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Loading processes...";

    [ObservableProperty]
    private int _totalProcessCount;

    [ObservableProperty]
    private bool _hasResourceHogs;

    partial void OnSearchQueryChanged(string value)
    {
        ApplyFilter();
    }

    [RelayCommand]
    public async Task RefreshProcessesAsync()
    {
        IsBusy = true;
        StatusMessage = "Sampling system processes...";

        try
        {
            var list = await _processManager.GetProcessesAsync();
            _allProcesses = list.ToList();
            TotalProcessCount = _allProcesses.Count;

            var hogs = _processManager.GetResourceHogs(list);
            ResourceHogs.Clear();
            foreach (var hog in hogs) ResourceHogs.Add(hog);
            HasResourceHogs = hogs.Count > 0;

            ApplyFilter();

            StatusMessage = $"Monitoring {TotalProcessCount} active processes. {hogs.Count} high-resource process(es) identified.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error refreshing processes: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyFilter()
    {
        var query = SearchQuery?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(query)
            ? _allProcesses
            : _allProcesses.Where(p =>
                p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                p.Id.ToString().Contains(query) ||
                p.Description.Contains(query, StringComparison.OrdinalIgnoreCase));

        FilteredProcesses.Clear();
        foreach (var p in filtered)
        {
            FilteredProcesses.Add(p);
        }
    }

    [RelayCommand]
    public async Task TerminateSelectedAsync()
    {
        if (SelectedProcess == null) return;

        var proc = SelectedProcess;
        if (!await _confirmation.ConfirmAsync(new ActionPreview
            {
                Title = $"End {proc.Name}?",
                Explanation = "It and the programs it started close at once. Work that is not saved is lost.",
                Risk = ActionRisk.Dangerous
            }, "End")) return;

        StatusMessage = $"Terminating process {proc.Name} (PID {proc.Id})...";

        var result = await _processManager.TerminateProcessAsync(proc.Id);
        if (result.Success)
        {
            StatusMessage = result.Message;

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "process_manager",
                ActionId = "terminate_process",
                Target = $"{proc.Name} (PID {proc.Id})",
                DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { pid = proc.Id, name = proc.Name }),
                RiskLevel = ActionRisk.Dangerous,
                IsUndoable = false,
                Status = "Success"
            });

            await RefreshProcessesAsync();
        }
        else
        {
            StatusMessage = $"Failed: {result.ErrorMessage}";
        }
    }

    [RelayCommand]
    public async Task SuspendSelectedAsync()
    {
        if (SelectedProcess == null) return;

        var proc = SelectedProcess;
        var result = await _processManager.SuspendProcessAsync(proc.Id);
        StatusMessage = result.Success ? result.Message : $"Failed to suspend: {result.ErrorMessage}";
    }

    [RelayCommand]
    public async Task ResumeSelectedAsync()
    {
        if (SelectedProcess == null) return;

        var proc = SelectedProcess;
        var result = await _processManager.ResumeProcessAsync(proc.Id);
        StatusMessage = result.Success ? result.Message : $"Failed to resume: {result.ErrorMessage}";
    }

    [RelayCommand]
    public async Task SetPriorityAsync(string priorityStr)
    {
        if (SelectedProcess == null) return;

        if (Enum.TryParse<ProcessPriorityClass>(priorityStr, true, out var priority))
        {
            var result = await _processManager.SetPriorityAsync(SelectedProcess.Id, priority);
            StatusMessage = result.Success ? result.Message : $"Failed: {result.ErrorMessage}";
            if (result.Success)
            {
                await RefreshProcessesAsync();
            }
        }
    }
}
