namespace WinForge.Core.Automation;

public interface IAutomationRuleStore
{
    /// <summary>Null if nothing was ever saved, so the built-in rules are still to be added.</summary>
    IReadOnlyList<WorkflowRule>? Load();
    void Save(WorkflowRule rule);
    void Delete(string id);
}
