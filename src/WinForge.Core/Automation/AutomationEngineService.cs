using System.Diagnostics;
using System.Text.Json;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Events;
using WinForge.Core.Maintenance;
using WinForge.Core.Processes;
using WinForge.Core.Profiles;
using WinForge.Core.Storage;

namespace WinForge.Core.Automation;

public interface IAutomationEngineService
{
    IReadOnlyList<WorkflowRule> GetWorkflows();
    Task<ActionResult> AddWorkflowAsync(WorkflowRule rule);
    Task<ActionResult> ToggleWorkflowAsync(string id);
    Task<ActionResult> DeleteWorkflowAsync(string id);
    Task<ActionResult> ExecuteWorkflowAsync(string id);
    Task<int> ProcessTriggerAsync(TriggerType triggerType, string contextValue);

    /// <summary>Call when the PC is charging: battery rules may run again after the next discharge.</summary>
    void ResetBatteryTriggers();

    ProfileType CurrentProfile { get; }

    /// <summary>A rule ran, or the list changed.</summary>
    event Action? WorkflowsChanged;
}

public class AutomationEngineService : IAutomationEngineService
{
    private static readonly TimeSpan ScriptTimeout = TimeSpan.FromMinutes(10);

    private readonly object _lock = new();
    private readonly List<WorkflowRule> _workflows;
    private readonly HashSet<string> _running = new();
    private readonly HashSet<string> _batteryRulesDone = new();

    private readonly IEventBus? _eventBus;
    private readonly IAutomationRuleStore? _store;
    private readonly IProfileService? _profiles;
    private readonly ISystemCleaner? _cleaner;
    private readonly IProcessManager? _processes;
    private readonly ICommandRunner? _commands;

    public ProfileType CurrentProfile => _profiles?.Current ?? ProfileType.Balanced;

    public event Action? WorkflowsChanged;

    public AutomationEngineService(
        IEventBus? eventBus = null,
        IAutomationRuleStore? store = null,
        IProfileService? profiles = null,
        ISystemCleaner? cleaner = null,
        IProcessManager? processes = null,
        ICommandRunner? commands = null)
    {
        _eventBus = eventBus;
        _store = store;
        _profiles = profiles;
        _cleaner = cleaner;
        _processes = processes;
        _commands = commands;

        var saved = store?.Load();
        _workflows = (saved ?? GetBuiltInWorkflows()).ToList();
        if (saved == null)
        {
            foreach (var rule in _workflows) store?.Save(rule);
        }
    }

    private static IEnumerable<WorkflowRule> GetBuiltInWorkflows()
    {
        yield return new WorkflowRule
        {
            Id = "rule-battery-saver",
            Name = "Low Battery Power Optimization",
            Description = "Switches Windows to power saving when the battery drops to 20%.",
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
        };

        yield return new WorkflowRule
        {
            Id = "rule-gaming-tuner",
            Name = "Game Launch Focus Mode",
            Description = "Switches Windows to best performance when Steam starts. It stays on until you change the profile.",
            IsEnabled = false,
            Trigger = new TriggerDefinition { Type = TriggerType.ProcessStarted, TargetValue = "steam.exe" },
            Conditions = new List<ConditionDefinition>(),
            Actions = new List<ActionDefinition>
            {
                new() { Type = ActionType.SwitchProfile, ParameterValue = "Gaming" },
                new() { Type = ActionType.ShowNotification, ParameterValue = "Gaming profile enabled." }
            }
        };

        yield return new WorkflowRule
        {
            Id = "rule-dev-cache-cleaner",
            Name = "Evening Developer Cache Cleaner",
            Description = "Deletes temporary files older than a day at 18:00, without asking. The Recycle Bin is not emptied.",
            IsEnabled = false,
            Trigger = new TriggerDefinition { Type = TriggerType.TimeSchedule, TargetValue = "18:00" },
            Conditions = new List<ConditionDefinition>
            {
                new() { Type = ConditionType.ProfileActive, ExpectedValue = "Developer" }
            },
            Actions = new List<ActionDefinition>
            {
                new() { Type = ActionType.PurgeTempCache, ParameterValue = "Safe" },
                new() { Type = ActionType.ShowNotification, ParameterValue = "Old temporary files were deleted." }
            }
        };
    }

    public IReadOnlyList<WorkflowRule> GetWorkflows()
    {
        lock (_lock) return _workflows.ToList();
    }

    public Task<ActionResult> AddWorkflowAsync(WorkflowRule rule)
    {
        if (rule == null || string.IsNullOrWhiteSpace(rule.Name))
        {
            return Task.FromResult(ActionResult.Fail("Workflow must have a valid name."));
        }

        var problem = FindProblem(rule.Trigger) ?? rule.Actions.Select(FindProblem).FirstOrDefault(p => p != null);
        if (problem != null) return Task.FromResult(ActionResult.Fail(problem));

        lock (_lock) _workflows.Add(rule);
        _store?.Save(rule);
        WorkflowsChanged?.Invoke();
        return Task.FromResult(ActionResult.Ok($"Added workflow '{rule.Name}'."));
    }

    private static string? FindProblem(TriggerDefinition trigger) => trigger.Type switch
    {
        TriggerType.ProcessStarted or TriggerType.ProcessExited when string.IsNullOrWhiteSpace(trigger.TargetValue) =>
            "Enter the program to watch, for example steam.exe.",
        TriggerType.BatteryThreshold when !int.TryParse(trigger.TargetValue, out var percent) || percent is < 1 or > 99 =>
            "Enter a battery level from 1 to 99.",
        TriggerType.TimeSchedule when !TimeOnly.TryParse(trigger.TargetValue, out _) =>
            "Enter a time such as 18:00.",
        _ => null
    };

    private static string? FindProblem(ActionDefinition action) => action.Type switch
    {
        ActionType.SwitchProfile when !Enum.TryParse<ProfileType>(action.ParameterValue, true, out var p) || !Enum.IsDefined(p) || p == ProfileType.Custom =>
            "Enter a profile: Balanced, Performance, Battery, Gaming, Developer or Recording.",
        ActionType.LaunchApplication when string.IsNullOrWhiteSpace(action.ParameterValue) => "Enter the program to open.",
        ActionType.RunPowerShellScript when FindScriptProblem(action.ParameterValue) is { } problem => problem,
        ActionType.ShowNotification when string.IsNullOrWhiteSpace(action.ParameterValue) => "Enter the text to show.",
        ActionType.KillProcess when string.IsNullOrWhiteSpace(action.ParameterValue) => "Enter the program to close.",
        ActionType.KillProcess when IsWinForge(action.ParameterValue) => "WinForge cannot close itself.",
        _ => null
    };

    private static string? FindScriptProblem(string path)
    {
        path = path.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(path) || !path.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) return "Enter the full path of a .ps1 script.";
        return File.Exists(path) ? null : $"The script {path} does not exist.";
    }

    public Task<ActionResult> ToggleWorkflowAsync(string id)
    {
        WorkflowRule? rule;
        lock (_lock)
        {
            rule = _workflows.FirstOrDefault(w => w.Id == id);
            if (rule == null) return Task.FromResult(ActionResult.Fail("Workflow not found."));
            rule.IsEnabled = !rule.IsEnabled;
            _batteryRulesDone.Remove(id);
        }

        _store?.Save(rule);
        WorkflowsChanged?.Invoke();
        return Task.FromResult(ActionResult.Ok($"Workflow '{rule.Name}' is now {(rule.IsEnabled ? "Active" : "Disabled")}."));
    }

    public Task<ActionResult> DeleteWorkflowAsync(string id)
    {
        lock (_lock)
        {
            if (_workflows.RemoveAll(w => w.Id == id) == 0) return Task.FromResult(ActionResult.Fail("Workflow not found."));
            // Inside the lock, so a run that is just ending cannot save the rule again.
            _store?.Delete(id);
        }
        WorkflowsChanged?.Invoke();
        return Task.FromResult(ActionResult.Ok("Workflow deleted."));
    }

    public async Task<ActionResult> ExecuteWorkflowAsync(string id)
    {
        WorkflowRule? rule;
        lock (_lock) rule = _workflows.FirstOrDefault(w => w.Id == id);
        if (rule == null) return ActionResult.Fail("Workflow not found.");

        return await RunRuleAsync(rule) ?? ActionResult.Fail($"Workflow '{rule.Name}' is still running.");
    }

    public async Task<int> ProcessTriggerAsync(TriggerType triggerType, string contextValue)
    {
        int executedCount = 0;

        foreach (var rule in GetWorkflows().Where(w => w.IsEnabled && w.Trigger.Type == triggerType))
        {
            var matched = IsTriggerMatched(rule.Trigger, contextValue);
            if (triggerType == TriggerType.BatteryThreshold && !IsFirstTimeBelow(rule, matched)) continue;
            if (!matched || !AreConditionsSatisfied(rule.Conditions)) continue;

            var result = await RunRuleAsync(rule);
            if (result == null) continue;
            if (result.Success)
            {
                executedCount++;
            }
            else
            {
                _eventBus?.Publish(new NotificationRequestedEvent($"Automation: {rule.Name}", result.Message, "Warning"));
            }
        }

        return executedCount;
    }

    public void ResetBatteryTriggers()
    {
        lock (_lock) _batteryRulesDone.Clear();
    }

    // The level is reported every few seconds, but a rule should run once per discharge.
    private bool IsFirstTimeBelow(WorkflowRule rule, bool isBelow)
    {
        lock (_lock)
        {
            if (isBelow) return _batteryRulesDone.Add(rule.Id);
            _batteryRulesDone.Remove(rule.Id);
            return false;
        }
    }

    private static bool IsTriggerMatched(TriggerDefinition trigger, string context)
    {
        return trigger.Type switch
        {
            TriggerType.ProcessStarted or TriggerType.ProcessExited =>
                !string.IsNullOrWhiteSpace(trigger.TargetValue) &&
                ProgramName(context).Equals(ProgramName(trigger.TargetValue), StringComparison.OrdinalIgnoreCase),
            TriggerType.BatteryThreshold =>
                int.TryParse(context, out var currentBat) &&
                int.TryParse(trigger.TargetValue, out var threshold) &&
                currentBat <= threshold,
            TriggerType.TimeSchedule =>
                TimeOnly.TryParse(context, out var now) &&
                TimeOnly.TryParse(trigger.TargetValue, out var wanted) &&
                now.Hour == wanted.Hour && now.Minute == wanted.Minute,
            TriggerType.NetworkConnected =>
                string.IsNullOrWhiteSpace(trigger.TargetValue) ||
                context.Equals(trigger.TargetValue.Trim(), StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    /// <summary>"C:\Games\steam.exe", "steam.exe" and "steam" are the same program.</summary>
    private static string ProgramName(string value)
    {
        var name = value.Trim().Trim('"');
        name = name[(name.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    private static bool IsWinForge(string program) => ProgramName(program).StartsWith("WinForge.", StringComparison.OrdinalIgnoreCase);

    private bool AreConditionsSatisfied(IEnumerable<ConditionDefinition> conditions)
    {
        return conditions.All(condition => condition.Type switch
        {
            ConditionType.ProfileActive => CurrentProfile.ToString().Equals(condition.ExpectedValue, StringComparison.OrdinalIgnoreCase),
            ConditionType.TimeWindow => IsWithinTimeWindow(condition.ExpectedValue, TimeOnly.FromDateTime(DateTime.Now)),
            ConditionType.FullScreenAppRunning => IsFullScreenAppRunning(),
            _ => false
        });
    }

    /// <summary>"22:00-06:00" spans midnight. A window that cannot be read is never open.</summary>
    public static bool IsWithinTimeWindow(string window, TimeOnly now)
    {
        var parts = window.Split('-');
        if (parts.Length != 2 || !TimeOnly.TryParse(parts[0], out var start) || !TimeOnly.TryParse(parts[1], out var end)) return false;
        return start <= end ? now >= start && now <= end : now >= start || now <= end;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    private static bool IsFullScreenAppRunning()
    {
        const int busy = 2, fullScreenGame = 3, presentation = 4;
        return OperatingSystem.IsWindows() && SHQueryUserNotificationState(out var state) == 0 && state is busy or fullScreenGame or presentation;
    }

    /// <summary>Null if the rule is already running.</summary>
    private async Task<ActionResult?> RunRuleAsync(WorkflowRule rule)
    {
        lock (_lock)
        {
            if (!_running.Add(rule.Id)) return null;
        }

        try
        {
            var done = new List<string>();
            var failed = new List<string>();
            foreach (var action in rule.Actions)
            {
                // "Old files were deleted" must not be shown when deleting them failed.
                if (action.Type == ActionType.ShowNotification && failed.Count > 0) continue;

                ActionResult result;
                try { result = await RunActionAsync(rule, action); }
                catch (Exception ex) { result = ActionResult.Fail($"{action.DisplayText}: {ex.Message}"); }
                (result.Success ? done : failed).Add(result.Message);
            }

            lock (_lock)
            {
                rule.LastTriggeredAt = DateTime.UtcNow;
                rule.ExecutionCount++;
                rule.LastResult = failed.Count > 0 ? string.Join(" ", failed) : string.Join(" ", done);
                if (_workflows.Contains(rule)) _store?.Save(rule);
            }

            _eventBus?.Publish(new AuditLoggedEvent(new AuditEntry
            {
                ModuleId = "Automation",
                ActionId = "WorkflowExecution",
                Target = rule.Name,
                RiskLevel = rule.IsRisky ? ActionRisk.Review : ActionRisk.Safe,
                DetailsJson = JsonSerializer.Serialize(new { done, failed }),
                IsUndoable = false,
                Status = failed.Count == 0 ? "Success" : "Failed"
            }));

            return failed.Count == 0
                ? ActionResult.Ok(done.Count > 0 ? string.Join(" ", done) : $"Workflow '{rule.Name}' has no actions.", affectedCount: done.Count)
                : ActionResult.Fail(string.Join(" ", failed));
        }
        finally
        {
            lock (_lock) _running.Remove(rule.Id);
            WorkflowsChanged?.Invoke();
        }
    }

    private async Task<ActionResult> RunActionAsync(WorkflowRule rule, ActionDefinition action)
    {
        if (FindProblem(action) is { } problem) return ActionResult.Fail(problem);

        switch (action.Type)
        {
            case ActionType.SwitchProfile:
                return _profiles?.Activate(Enum.Parse<ProfileType>(action.ParameterValue, true)) ?? NotAvailable(action);

            case ActionType.LaunchApplication:
                Process.Start(new ProcessStartInfo(action.ParameterValue.Trim().Trim('"')) { UseShellExecute = true })?.Dispose();
                return ActionResult.Ok($"Opened {action.ParameterValue}.");

            case ActionType.ShowNotification:
                if (_eventBus == null) return NotAvailable(action);
                _eventBus.Publish(new NotificationRequestedEvent(rule.Name, action.ParameterValue, "Info"));
                return ActionResult.Ok("Showed the notification.");

            case ActionType.PurgeTempCache:
                return _cleaner == null ? NotAvailable(action) : await CleanTemporaryFilesAsync(_cleaner);

            case ActionType.KillProcess:
                return _processes == null ? NotAvailable(action) : await CloseProgramAsync(_processes, ProgramName(action.ParameterValue));

            case ActionType.RunPowerShellScript:
                return _commands == null ? NotAvailable(action) : await RunScriptAsync(_commands, action.ParameterValue.Trim().Trim('"'));

            default:
                return NotAvailable(action);
        }
    }

    private static ActionResult NotAvailable(ActionDefinition action) => ActionResult.Fail($"{action.DisplayText}: not available.");

    private static async Task<ActionResult> CleanTemporaryFilesAsync(ISystemCleaner cleaner)
    {
        // Only what is ticked by default, which never includes the Recycle Bin.
        var categories = (await cleaner.ScanJunkAsync()).Where(c => c.IsSelected && c.FileCount > 0).ToList();
        if (categories.Count == 0) return ActionResult.Ok("There were no old temporary files.");
        var result = await cleaner.CleanJunkAsync(categories);
        return result.RemovedAnything ? ActionResult.Ok(result.Summary, result.TotalFilesDeleted) : ActionResult.Fail(result.Summary);
    }

    private static async Task<ActionResult> CloseProgramAsync(IProcessManager manager, string name)
    {
        var ids = new List<int>();
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process) ids.Add(process.Id);
        }
        if (ids.Count == 0) return ActionResult.Ok($"{name} was not running.");

        string? failure = null;
        foreach (var id in ids)
        {
            var result = await manager.TerminateProcessAsync(id);
            // Closing one also closes those it started, so the rest may be gone already.
            if (!result.Success) failure = result.Message;
        }

        var left = Process.GetProcessesByName(name);
        foreach (var process in left) process.Dispose();
        return left.Length == 0 || failure == null ? ActionResult.Ok($"Closed {name}.", ids.Count) : ActionResult.Fail(failure);
    }

    private static async Task<ActionResult> RunScriptAsync(ICommandRunner commands, string script)
    {
        var powerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        // RemoteSigned: the user's own scripts run, unsigned ones marked as downloaded do not.
        var (exitCode, output) = await commands.RunAsync(powerShell,
            new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned", "-File", script }, ScriptTimeout);
        if (exitCode == 0) return ActionResult.Ok($"Ran {Path.GetFileName(script)}.");

        var text = output.Trim();
        return ActionResult.Fail($"{Path.GetFileName(script)} ended with error {exitCode}. {(text.Length > 200 ? text[..200] + "…" : text)}".TrimEnd());
    }
}
