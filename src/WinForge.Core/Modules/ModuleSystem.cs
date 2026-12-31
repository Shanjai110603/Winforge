using WinForge.Common.Enums;
using WinForge.Common.Models;

namespace WinForge.Core.Modules;

public record ModuleManifest
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Version { get; init; } = "1.0.0";
    public string IconGlyph { get; init; } = "\uE700"; // Segoe Fluent Icons default
    public ModuleCategory Category { get; init; } = ModuleCategory.Dashboard;
    public IReadOnlyList<PermissionType> RequiredPermissions { get; init; } = Array.Empty<PermissionType>();
    public bool IsEnabledByDefault { get; init; } = true;
}

public record ModuleCommand
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string SearchKeywords { get; init; } = string.Empty;
    public string IconGlyph { get; init; } = "\uE768";
    public ActionRisk Risk { get; init; } = ActionRisk.Safe;
    public Func<Task<ActionResult>> ExecuteAsync { get; init; } = () => Task.FromResult(ActionResult.Ok("Executed"));
}

public interface IModule
{
    ModuleManifest Manifest { get; }
    bool IsActive { get; }
    Task InitializeAsync();
    Task ActivateAsync();
    Task DeactivateAsync();
    IReadOnlyList<ModuleCommand> GetCommands();
}

public abstract class ModuleBase : IModule
{
    public abstract ModuleManifest Manifest { get; }
    public bool IsActive { get; private set; }

    public virtual Task InitializeAsync() => Task.CompletedTask;

    public virtual Task ActivateAsync()
    {
        IsActive = true;
        return Task.CompletedTask;
    }

    public virtual Task DeactivateAsync()
    {
        IsActive = false;
        return Task.CompletedTask;
    }

    public virtual IReadOnlyList<ModuleCommand> GetCommands() => Array.Empty<ModuleCommand>();
}

public interface IModuleRegistry
{
    void Register(IModule module);
    IReadOnlyList<IModule> GetAllModules();
    IModule? GetModule(string id);
    IReadOnlyList<ModuleCommand> GetAllCommands();
}

public class ModuleRegistry : IModuleRegistry
{
    private readonly Dictionary<string, IModule> _modules = new(StringComparer.OrdinalIgnoreCase);

    public void Register(IModule module)
    {
        _modules[module.Manifest.Id] = module;
    }

    public IReadOnlyList<IModule> GetAllModules() => _modules.Values.ToList();

    public IModule? GetModule(string id) => _modules.TryGetValue(id, out var mod) ? mod : null;

    public IReadOnlyList<ModuleCommand> GetAllCommands()
    {
        return _modules.Values
            .SelectMany(m => m.GetCommands())
            .ToList();
    }
}
