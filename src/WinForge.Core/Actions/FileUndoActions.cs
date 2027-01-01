using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Files;

namespace WinForge.Core.Actions;

/// <summary>Lets the Audit Log reverse something a page already did.</summary>
public class UndoAction : IAction
{
    private readonly Func<string, Task<ActionResult>> _undo;

    public UndoAction(string id, string name, Func<string, Task<ActionResult>> undo)
    {
        Id = id;
        Name = name;
        _undo = undo;
    }

    public string Id { get; }
    public string Name { get; }
    public string Description => Name;
    public ActionRisk Risk => ActionRisk.Review;
    public bool IsUndoable => true;

    public Task<ActionPreview> PreviewAsync(ActionContext context) =>
        Task.FromResult(new ActionPreview { Title = Name, Explanation = "Start this from its own page.", Risk = Risk });

    public Task<ActionResult> ExecuteAsync(ActionContext context) =>
        Task.FromResult(ActionResult.Fail("Start this from its own page."));

    public Task<ActionResult> UndoAsync(string undoPayloadJson) => _undo(undoPayloadJson);
}

public static class FileUndoActions
{
    // The ids the Files page writes to the audit log
    public const string Rename = "rename_execute";
    public const string Organize = "organize_execute";

    public static void Register(IActionEngine engine, IBulkRenameEngine rename, IFileOrganizerService organizer)
    {
        engine.Register(new UndoAction(Rename, "Rename files", manifest => rename.UndoRenameAsync(manifest)));
        engine.Register(new UndoAction(Organize, "Organize files", manifestPath => organizer.UndoOrganizationAsync(manifestPath)));
    }
}
