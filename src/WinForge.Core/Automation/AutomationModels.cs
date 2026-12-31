using WinForge.Common.Enums;
using WinForge.Common.Models;

namespace WinForge.Core.Automation;

public enum TriggerType
{
    ProcessStarted,
    ProcessExited,
    TimeSchedule,
    BatteryThreshold,
    NetworkConnected,
    Manual
}

public enum ConditionType
{
    ProfileActive,
    FullScreenAppRunning,
    TimeWindow
}

public enum ActionType
{
    SwitchProfile,
    LaunchApplication,
    RunPowerShellScript,
    PurgeTempCache,
    ShowNotification,
    KillProcess
}

public class TriggerDefinition
{
    public TriggerType Type { get; init; } = TriggerType.Manual;
    public string TargetValue { get; init; } = string.Empty;

    public string DisplayText => Type switch
    {
        TriggerType.ProcessStarted => $"When process '{TargetValue}' starts",
        TriggerType.ProcessExited => $"When process '{TargetValue}' closes",
        TriggerType.TimeSchedule => $"At scheduled time '{TargetValue}'",
        TriggerType.BatteryThreshold => $"When battery level ≤ {TargetValue}%",
        TriggerType.NetworkConnected => $"When connected to network '{TargetValue}'",
        _ => "Manual execution"
    };
}

public class ConditionDefinition
{
    public ConditionType Type { get; init; } = ConditionType.ProfileActive;
    public string ExpectedValue { get; init; } = string.Empty;

    public string DisplayText => Type switch
    {
        ConditionType.ProfileActive => $"If active profile is '{ExpectedValue}'",
        ConditionType.FullScreenAppRunning => "If full-screen application is running",
        ConditionType.TimeWindow => $"If between hours '{ExpectedValue}'",
        _ => "Always"
    };
}

public class ActionDefinition
{
    public ActionType Type { get; init; } = ActionType.ShowNotification;
    public string ParameterValue { get; init; } = string.Empty;

    public string DisplayText => Type switch
    {
        ActionType.SwitchProfile => $"Switch profile to '{ParameterValue}'",
        ActionType.LaunchApplication => $"Launch '{ParameterValue}'",
        ActionType.RunPowerShellScript => $"Execute script '{ParameterValue}'",
        ActionType.PurgeTempCache => "Safely purge temporary cache",
        ActionType.ShowNotification => $"Show notification '{ParameterValue}'",
        ActionType.KillProcess => $"Terminate process '{ParameterValue}'",
        _ => "No action"
    };
}

public class WorkflowRule
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public TriggerDefinition Trigger { get; init; } = new();
    public List<ConditionDefinition> Conditions { get; init; } = new();
    public List<ActionDefinition> Actions { get; init; } = new();
    public DateTime? LastTriggeredAt { get; set; }
    public int ExecutionCount { get; set; }

    public string FormattedLastRun => LastTriggeredAt.HasValue
        ? LastTriggeredAt.Value.ToString("yyyy-MM-dd HH:mm:ss")
        : "Never run";

    public string StatusBadge => IsEnabled ? "Active" : "Disabled";
}
