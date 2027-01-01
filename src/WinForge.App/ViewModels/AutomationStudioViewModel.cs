using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using WinForge.App.Services;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Automation;

namespace WinForge.App.ViewModels;

/// <summary>One entry of the "When" or "Do" list, with an example of what to type next to it.</summary>
public record TriggerChoice(TriggerType Type, string Label, string Example)
{
    public override string ToString() => Label;
}

public record ActionChoice(ActionType Type, string Label, string Example)
{
    public override string ToString() => Label;
}

public partial class AutomationStudioViewModel : ObservableObject
{
    private readonly IAutomationEngineService _automationService;

    private readonly IConfirmationService _confirmation;

    public IReadOnlyList<TriggerChoice> TriggerChoices { get; } = new TriggerChoice[]
    {
        new(TriggerType.BatteryThreshold, "Battery drops to (%)", "15"),
        new(TriggerType.ProcessStarted, "Program starts", "steam.exe"),
        new(TriggerType.ProcessExited, "Program closes", "steam.exe"),
        new(TriggerType.TimeSchedule, "Every day at", "18:00"),
        new(TriggerType.NetworkConnected, "Network connects", "Network name, empty for any"),
        new(TriggerType.Manual, "Only when I run it", "Nothing to enter")
    };

    public IReadOnlyList<ActionChoice> ActionChoices { get; } = new ActionChoice[]
    {
        new(ActionType.SwitchProfile, "Switch profile", "Battery, Balanced, Performance"),
        new(ActionType.ShowNotification, "Show notification", "Text to show"),
        new(ActionType.LaunchApplication, "Open program or file", @"C:\Apps\app.exe"),
        new(ActionType.PurgeTempCache, "Delete old temporary files", "Nothing to enter"),
        new(ActionType.KillProcess, "Force close program", "app.exe"),
        new(ActionType.RunPowerShellScript, "Run PowerShell script", @"C:\Scripts\task.ps1")
    };

    public AutomationStudioViewModel(IAutomationEngineService automationService, IConfirmationService confirmation)
    {
        _automationService = automationService;
        _confirmation = confirmation;
        _newTrigger = TriggerChoices[0];
        _newAction = ActionChoices[0];
        RefreshWorkflows();

        // Rules also run on their own, from another thread.
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        _automationService.WorkflowsChanged += () => dispatcher.TryEnqueue(ReloadWorkflows);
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
        ReloadWorkflows();
        StatusMessage = $"{Workflows.Count} rules, {ActiveWorkflowCount} turned on. Rules run while WinForge is open or in the tray.";
    }

    private void ReloadWorkflows()
    {
        Workflows.Clear();
        int active = 0;
        foreach (var rule in _automationService.GetWorkflows())
        {
            Workflows.Add(rule);
            if (rule.IsEnabled) active++;
        }
        ActiveWorkflowCount = active;
    }

    [RelayCommand]
    public async Task ToggleWorkflowAsync(WorkflowRule rule)
    {
        if (rule == null) return;
        var res = await _automationService.ToggleWorkflowAsync(rule.Id);
        StatusMessage = res.Message;
    }

    [ObservableProperty]
    private string _newWorkflowName = string.Empty;

    [ObservableProperty]
    private TriggerChoice _newTrigger;

    [ObservableProperty]
    private string _newTriggerValue = "15";

    [ObservableProperty]
    private ActionChoice _newAction;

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

        var trigger = new TriggerDefinition { Type = NewTrigger.Type, TargetValue = NewTriggerValue.Trim() };
        var action = new ActionDefinition { Type = NewAction.Type, ParameterValue = NewActionValue.Trim() };
        var rule = new WorkflowRule
        {
            Id = $"rule-user-{Guid.NewGuid():N}",
            Name = NewWorkflowName.Trim(),
            Description = action.DisplayText,
            IsEnabled = true,
            Trigger = trigger,
            Actions = new List<ActionDefinition> { action }
        };

        var res = await _automationService.AddWorkflowAsync(rule);
        StatusMessage = res.Message;
        if (res.Success) NewWorkflowName = string.Empty;
    }

    [RelayCommand]
    public async Task RunWorkflowAsync(WorkflowRule rule)
    {
        if (rule == null) return;
        if (rule.IsRisky && !await _confirmation.ConfirmAsync(new ActionPreview
            {
                Title = $"Run '{rule.Name}' now?",
                Explanation = "This rule does the following:",
                Risk = ActionRisk.Review,
                IsReversible = false,
                AffectedItems = rule.Actions.Select(a => a.DisplayText).ToList()
            }, "Run"))
        {
            StatusMessage = "Cancelled. The rule was not run.";
            return;
        }

        StatusMessage = $"Running '{rule.Name}'...";
        var res = await _automationService.ExecuteWorkflowAsync(rule.Id);
        StatusMessage = res.Message;
    }

    [RelayCommand]
    public async Task DeleteWorkflowAsync(WorkflowRule rule)
    {
        if (rule == null) return;
        var res = await _automationService.DeleteWorkflowAsync(rule.Id);
        StatusMessage = res.Message;
    }
}
