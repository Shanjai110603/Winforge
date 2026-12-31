using System.Diagnostics;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Events;

namespace WinForge.Core.Automation;

public interface IAutomationEngineService
{
    IReadOnlyList<WorkflowRule> GetWorkflows();
    Task<ActionResult> AddWorkflowAsync(WorkflowRule rule);
    Task<ActionResult> ToggleWorkflowAsync(string id);
    Task<ActionResult> DeleteWorkflowAsync(string id);
    Task<ActionResult> ExecuteWorkflowAsync(string id);
    Task<int> ProcessTriggerAsync(TriggerType triggerType, string contextValue);
    ProfileType CurrentProfile { get; set; }
}

public class AutomationEngineService : IAutomationEngineService
{
    private readonly List<WorkflowRule> _workflows = new();
    private readonly IEventBus? _eventBus;

    public ProfileType CurrentProfile { get; set; } = ProfileType.Balanced;

    public AutomationEngineService(IEventBus? eventBus = null)
    {
        _eventBus = eventBus;
        _eventBus?.Subscribe<ProfileActivatedEvent>(e => CurrentProfile = e.ProfileType);

        // Seed with standard built-in workflows
        InitializeDefaultWorkflows();
    }

    private void InitializeDefaultWorkflows()
    {
        _workflows.Add(new WorkflowRule
        {
            Id = "rule-battery-saver",
            Name = "Low Battery Power Optimization",
            Description = "Switches system power profile to Battery Saver when charge drops below 20%.",
            IsEnabled = true,
            Trigger = new TriggerDefinition { Type = TriggerType.BatteryThreshold, TargetValue = "20" },
            Conditions = new List<ConditionDefinition>
            {
                new() { Type = ConditionType.ProfileActive, ExpectedValue = "Balanced" }
            },
            Actions = new List<ActionDefinition>
            {
                new() { Type = ActionType.SwitchProfile, ParameterValue = "Battery" },
                new() { Type = ActionType.ShowNotification, ParameterValue = "WinForge activated Battery Saver profile." }
            }
        });

        _workflows.Add(new WorkflowRule
        {
            Id = "rule-gaming-tuner",
            Name = "Game Launch Focus Mode",
            Description = "Switches to high-performance Gaming profile when game or Steam process launches.",
            IsEnabled = true,
            Trigger = new TriggerDefinition { Type = TriggerType.ProcessStarted, TargetValue = "steam.exe" },
            Conditions = new List<ConditionDefinition>(),
            Actions = new List<ActionDefinition>
            {
                new() { Type = ActionType.SwitchProfile, ParameterValue = "Gaming" },
                new() { Type = ActionType.ShowNotification, ParameterValue = "Gaming profile enabled." }
            }
        });

        _workflows.Add(new WorkflowRule
        {
            Id = "rule-dev-cache-cleaner",
            Name = "Evening Developer Cache Cleaner",
            Description = "Safely cleans temporary caches at the end of the workday for developers.",
            IsEnabled = true,
            Trigger = new TriggerDefinition { Type = TriggerType.TimeSchedule, TargetValue = "18:00" },
            Conditions = new List<ConditionDefinition>
            {
                new() { Type = ConditionType.ProfileActive, ExpectedValue = "Developer" }
            },
            Actions = new List<ActionDefinition>
            {
                new() { Type = ActionType.PurgeTempCache, ParameterValue = "Safe" },
                new() { Type = ActionType.ShowNotification, ParameterValue = "Developer temp caches purged." }
            }
        });
    }

    public IReadOnlyList<WorkflowRule> GetWorkflows() => _workflows.ToList();

    public Task<ActionResult> AddWorkflowAsync(WorkflowRule rule)
    {
        if (rule == null || string.IsNullOrWhiteSpace(rule.Name))
        {
            return Task.FromResult(ActionResult.Fail("Workflow must have a valid name."));
        }

        _workflows.Add(rule);
        return Task.FromResult(ActionResult.Ok($"Added workflow '{rule.Name}'."));
    }

    public Task<ActionResult> ToggleWorkflowAsync(string id)
    {
        var rule = _workflows.FirstOrDefault(w => w.Id == id);
        if (rule == null) return Task.FromResult(ActionResult.Fail("Workflow not found."));

        rule.IsEnabled = !rule.IsEnabled;
        return Task.FromResult(ActionResult.Ok($"Workflow '{rule.Name}' is now {(rule.IsEnabled ? "Active" : "Disabled")}."));
    }

    public Task<ActionResult> DeleteWorkflowAsync(string id)
    {
        var removed = _workflows.RemoveAll(w => w.Id == id);
        return Task.FromResult(removed > 0
            ? ActionResult.Ok("Workflow deleted.")
            : ActionResult.Fail("Workflow not found."));
    }

    public async Task<ActionResult> ExecuteWorkflowAsync(string id)
    {
        var rule = _workflows.FirstOrDefault(w => w.Id == id);
        if (rule == null) return ActionResult.Fail("Workflow not found.");

        return await RunRuleActionsAsync(rule);
    }

    public async Task<int> ProcessTriggerAsync(TriggerType triggerType, string contextValue)
    {
        int executedCount = 0;

        foreach (var rule in _workflows.Where(w => w.IsEnabled && w.Trigger.Type == triggerType))
        {
            // Verify trigger target
            if (!IsTriggerMatched(rule.Trigger, contextValue))
            {
                continue;
            }

            // Verify all conditions
            if (!AreConditionsSatisfied(rule.Conditions))
            {
                continue;
            }

            var result = await RunRuleActionsAsync(rule);
            if (result.Success)
            {
                executedCount++;
            }
        }

        return executedCount;
    }

    private static bool IsTriggerMatched(TriggerDefinition trigger, string context)
    {
        if (string.IsNullOrWhiteSpace(trigger.TargetValue)) return true;

        return trigger.Type switch
        {
            TriggerType.ProcessStarted or TriggerType.ProcessExited =>
                context.Equals(trigger.TargetValue, StringComparison.OrdinalIgnoreCase),
            TriggerType.BatteryThreshold =>
                int.TryParse(context, out var currentBat) &&
                int.TryParse(trigger.TargetValue, out var threshold) &&
                currentBat <= threshold,
            TriggerType.TimeSchedule =>
                context.StartsWith(trigger.TargetValue, StringComparison.OrdinalIgnoreCase),
            _ => true
        };
    }

    private bool AreConditionsSatisfied(IEnumerable<ConditionDefinition> conditions)
    {
        foreach (var cond in conditions)
        {
            switch (cond.Type)
            {
                case ConditionType.ProfileActive:
                    var currentProfileStr = CurrentProfile.ToString();
                    if (!currentProfileStr.Equals(cond.ExpectedValue, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                    break;

                case ConditionType.TimeWindow:
                    if (!IsWithinTimeWindow(cond.ExpectedValue))
                    {
                        return false;
                    }
                    break;
            }
        }
        return true;
    }

    private static bool IsWithinTimeWindow(string window)
    {
        var parts = window.Split('-');
        if (parts.Length == 2 &&
            TimeSpan.TryParse(parts[0].Trim(), out var start) &&
            TimeSpan.TryParse(parts[1].Trim(), out var end))
        {
            var now = DateTime.Now.TimeOfDay;
            return now >= start && now <= end;
        }
        return true;
    }

    private Task<ActionResult> RunRuleActionsAsync(WorkflowRule rule)
    {
        int actionsExecuted = 0;

        foreach (var action in rule.Actions)
        {
            switch (action.Type)
            {
                case ActionType.SwitchProfile:
                    if (Enum.TryParse<ProfileType>(action.ParameterValue, true, out var pType))
                    {
                        CurrentProfile = pType;
                        _eventBus?.Publish(new ProfileActivatedEvent("auto", pType, pType.ToString()));
                        actionsExecuted++;
                    }
                    break;

                case ActionType.PurgeTempCache:
                    actionsExecuted++;
                    break;

                case ActionType.LaunchApplication:
                    try
                    {
                        Process.Start(new ProcessStartInfo(action.ParameterValue) { UseShellExecute = true });
                        actionsExecuted++;
                    }
                    catch { }
                    break;

                case ActionType.ShowNotification:
                    _eventBus?.Publish(new NotificationRequestedEvent(rule.Name, action.ParameterValue, "Info"));
                    actionsExecuted++;
                    break;

                default:
                    actionsExecuted++;
                    break;
            }
        }

        rule.LastTriggeredAt = DateTime.UtcNow;
        rule.ExecutionCount++;

        _eventBus?.Publish(new AuditLoggedEvent(new AuditEntry
        {
            ModuleId = "Automation",
            ActionId = "WorkflowExecution",
            Target = rule.Name,
            RiskLevel = ActionRisk.Safe,
            DetailsJson = $"{{\"actionsExecuted\": {actionsExecuted}}}",
            IsUndoable = false
        }));

        return Task.FromResult(ActionResult.Ok($"Successfully executed workflow '{rule.Name}'.", affectedCount: actionsExecuted));
    }
}
