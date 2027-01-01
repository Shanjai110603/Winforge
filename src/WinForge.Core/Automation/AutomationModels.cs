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
        TriggerType.BatteryThreshold => $"On battery, when charge is ≤ {TargetValue}%",
        TriggerType.NetworkConnected => string.IsNullOrWhiteSpace(TargetValue)
            ? "When connected to any network"
            : $"When connected to network '{TargetValue}'",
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
        ActionType.PurgeTempCache => "Delete old temporary files",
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

    /// <summary>What the last run did, or why it failed. Not kept between sessions.</summary>
    public string LastResult { get; set; } = string.Empty;

    public string FormattedLastRun => LastTriggeredAt.HasValue
        ? $"{LastTriggeredAt.Value.ToLocalTime():yyyy-MM-dd HH:mm:ss}  {LastResult}".TrimEnd()
        : "Never run";

    /// <summary>True if running it deletes files, closes programs or runs a script.</summary>
    public bool IsRisky => Actions.Any(a => a.Type is ActionType.PurgeTempCache or ActionType.KillProcess or ActionType.RunPowerShellScript);

    public string StatusBadge => IsEnabled ? "Active" : "Disabled";
}
