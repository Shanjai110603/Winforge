using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Events;

namespace WinForge.Core.Actions;

public record ActionContext
{
    public string ModuleId { get; init; } = string.Empty;
    public string ActionId { get; init; } = string.Empty;
    public IDictionary<string, object> Parameters { get; init; } = new Dictionary<string, object>();
    public string UserIdentity { get; init; } = Environment.UserName;
}

public interface IAction
{
    string Id { get; }
    string Name { get; }
    string Description { get; }
    ActionRisk Risk { get; }
    bool IsUndoable { get; }

    Task<ActionPreview> PreviewAsync(ActionContext context);
    Task<ActionResult> ExecuteAsync(ActionContext context);
    Task<ActionResult> UndoAsync(string undoPayloadJson);
}

public interface IActionEngine
{
    void Register(IAction action);
    Task<ActionPreview> PreviewAsync(string actionId, ActionContext context);
    Task<ActionResult> ExecuteAsync(string actionId, ActionContext context);
    Task<ActionResult> UndoAsync(long auditLogId, string actionId, string undoPayloadJson);
}

public class ActionEngine : IActionEngine
{
    private readonly Dictionary<string, IAction> _actions = new(StringComparer.OrdinalIgnoreCase);
    private readonly IEventBus _eventBus;

    public ActionEngine(IEventBus eventBus)
    {
        _eventBus = eventBus;
    }

    public void Register(IAction action)
    {
        _actions[action.Id] = action;
    }

    public async Task<ActionPreview> PreviewAsync(string actionId, ActionContext context)
    {
        if (!_actions.TryGetValue(actionId, out var action))
        {
            return new ActionPreview
            {
                Title = "Unknown Action",
                Explanation = $"Action '{actionId}' is not registered.",
                Risk = ActionRisk.Dangerous,
                IsReversible = false
            };
        }

        return await action.PreviewAsync(context);
    }

    public async Task<ActionResult> ExecuteAsync(string actionId, ActionContext context)
    {
        if (!_actions.TryGetValue(actionId, out var action))
        {
            return ActionResult.Fail($"Action '{actionId}' not found.");
        }

        try
        {
            var result = await action.ExecuteAsync(context);

            var auditEntry = new AuditEntry
            {
                ModuleId = context.ModuleId,
                ActionId = actionId,
                Target = context.Parameters.TryGetValue("target", out var targetVal) ? targetVal?.ToString() ?? "" : "",
                DetailsJson = System.Text.Json.JsonSerializer.Serialize(context.Parameters),
                RiskLevel = action.Risk,
                IsUndoable = action.IsUndoable && result.IsUndoable,
                UndoDataJson = result.UndoPayloadJson,
                Status = result.Success ? "Success" : "Failed"
            };

            _eventBus.Publish(new AuditLoggedEvent(auditEntry));

            return result;
        }
        catch (Exception ex)
        {
            return ActionResult.Fail($"Execution failed: {ex.Message}");
        }
    }

    public async Task<ActionResult> UndoAsync(long auditLogId, string actionId, string undoPayloadJson)
    {
        if (!_actions.TryGetValue(actionId, out var action))
        {
            return ActionResult.Fail($"Action '{actionId}' not found for undo.");
        }

        if (!action.IsUndoable)
        {
            return ActionResult.Fail($"Action '{actionId}' cannot be undone.");
        }

        try
        {
            var result = await action.UndoAsync(undoPayloadJson);

            var auditEntry = new AuditEntry
            {
                ModuleId = "UndoSystem",
                ActionId = $"Undo_{actionId}",
                Target = $"AuditEntry #{auditLogId}",
                RiskLevel = ActionRisk.Review,
                IsUndoable = false,
                Status = result.Success ? "Success" : "Failed"
            };

            _eventBus.Publish(new AuditLoggedEvent(auditEntry));

            return result;
        }
        catch (Exception ex)
        {
            return ActionResult.Fail($"Undo failed: {ex.Message}");
        }
    }
}
