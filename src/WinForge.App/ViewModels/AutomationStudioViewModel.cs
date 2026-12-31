using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Automation;

namespace WinForge.App.ViewModels;

public partial class AutomationStudioViewModel : ObservableObject
{
    private readonly IAutomationEngineService _automationService;

    public AutomationStudioViewModel(IAutomationEngineService automationService)
    {
        _automationService = automationService;
        RefreshWorkflows();
    }

    [ObservableProperty]
    private ObservableCollection<WorkflowRule> _workflows = new();

    [ObservableProperty]
    private string _statusMessage = "Automation Engine active.";

    [ObservableProperty]
    private int _activeWorkflowCount;

    [RelayCommand]
    public void RefreshWorkflows()
    {
        Workflows.Clear();
        int active = 0;
        foreach (var rule in _automationService.GetWorkflows())
        {
            Workflows.Add(rule);
            if (rule.IsEnabled) active++;
        }
        ActiveWorkflowCount = active;
        StatusMessage = $"Loaded {Workflows.Count} workflows ({active} currently active).";
    }

    [RelayCommand]
    public async Task ToggleWorkflowAsync(WorkflowRule rule)
    {
        if (rule == null) return;
        var res = await _automationService.ToggleWorkflowAsync(rule.Id);
        StatusMessage = res.Message;
        RefreshWorkflows();
    }

    [ObservableProperty]
    private string _newWorkflowName = string.Empty;

    [ObservableProperty]
    private string _newTriggerType = "BatteryThreshold";

    [ObservableProperty]
    private string _newTriggerValue = "15";

    [ObservableProperty]
    private string _newActionType = "SwitchProfile";

    [ObservableProperty]
    private string _newActionValue = "Battery";

    [RelayCommand]
    public async Task CreateWorkflowAsync()
    {
        if (string.IsNullOrWhiteSpace(NewWorkflowName))
        {
            StatusMessage = "Please enter a workflow name.";
            return;
        }

        if (!Enum.TryParse<WinForge.Core.Automation.TriggerType>(NewTriggerType, true, out var trigType))
            trigType = WinForge.Core.Automation.TriggerType.BatteryThreshold;

        if (!Enum.TryParse<WinForge.Core.Automation.ActionType>(NewActionType, true, out var actType))
            actType = WinForge.Core.Automation.ActionType.SwitchProfile;

        var rule = new WorkflowRule
        {
            Id = $"rule-user-{Guid.NewGuid():N}",
            Name = NewWorkflowName.Trim(),
            Description = $"User-defined workflow: On {trigType} ({NewTriggerValue}) -> {actType} ({NewActionValue}).",
            IsEnabled = true,
            Trigger = new TriggerDefinition { Type = trigType, TargetValue = NewTriggerValue },
            Actions = new List<ActionDefinition>
            {
                new() { Type = actType, ParameterValue = NewActionValue }
            }
        };

        var res = await _automationService.AddWorkflowAsync(rule);
        StatusMessage = res.Message;
        NewWorkflowName = string.Empty;
        RefreshWorkflows();
    }

    [RelayCommand]
    public async Task RunWorkflowAsync(WorkflowRule rule)
    {
        if (rule == null) return;
        StatusMessage = $"Triggering workflow '{rule.Name}'...";
        var res = await _automationService.ExecuteWorkflowAsync(rule.Id);
        StatusMessage = res.Message;
        RefreshWorkflows();
    }

    [RelayCommand]
    public async Task DeleteWorkflowAsync(WorkflowRule rule)
    {
        if (rule == null) return;
        var res = await _automationService.DeleteWorkflowAsync(rule.Id);
        StatusMessage = res.Message;
        RefreshWorkflows();
    }
}
