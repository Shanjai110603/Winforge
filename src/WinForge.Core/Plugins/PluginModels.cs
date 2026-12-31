using WinForge.Common.Enums;

namespace WinForge.Core.Plugins;

public class PluginManifest
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Version { get; init; } = "1.0.0";
    public string Author { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public List<PermissionType> RequiredPermissions { get; init; } = new();
    public string HomepageUrl { get; init; } = string.Empty;
}

public enum PluginState
{
    Loaded,
    Disabled,
    FailedPermissionCheck
}

public class PluginItem
{
    public PluginManifest Manifest { get; init; } = new();
    public PluginState State { get; set; } = PluginState.Loaded;
    public string InstallDirectory { get; init; } = string.Empty;

    public string StatusBadge => State switch
    {
        PluginState.Loaded => "Active",
        PluginState.Disabled => "Disabled",
        PluginState.FailedPermissionCheck => "Permission Blocked",
        _ => "Unknown"
    };

    public string FormattedPermissions => Manifest.RequiredPermissions.Count > 0
        ? string.Join(", ", Manifest.RequiredPermissions)
        : "None (Fully Sandboxed)";
}

public interface IWinForgePlugin
{
    string Id { get; }
    string Name { get; }
    Task InitializeAsync(IServiceProvider services, CancellationToken ct);
    Task ShutdownAsync();
}
