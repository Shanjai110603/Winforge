using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Security;

namespace WinForge.Core.Plugins;

public interface IPluginManagerService
{
    IReadOnlyList<PluginItem> GetPlugins();
    Task<ActionResult> TogglePluginAsync(string id);
    Task<ActionResult> InstallPluginAsync(PluginManifest manifest);
    ActionResult VerifyPermissions(string pluginId);
}

public class PluginManagerService : IPluginManagerService
{
    private readonly List<PluginItem> _plugins = new();
    private readonly IPermissionManager _permissionManager;

    public PluginManagerService(IPermissionManager permissionManager)
    {
        _permissionManager = permissionManager;
        InitializeDefaultPlugins();
    }

    private void InitializeDefaultPlugins()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pluginsBaseDir = Path.Combine(localAppData, "WinForge", "plugins");

        // 1. Git Assistant Plugin
        _plugins.Add(new PluginItem
        {
            Manifest = new PluginManifest
            {
                Id = "plugin-git-helper",
                Name = "Git Repo Quick Actions",
                Version = "1.2.0",
                Author = "WinForge Community",
                Description = "Adds Git repository branch status, quick commits, and dirty-tree badges to the command palette.",
                RequiredPermissions = new List<PermissionType> { PermissionType.FileRead, PermissionType.ProcessRead },
                HomepageUrl = "https://github.com/winforge/plugin-git-helper"
            },
            State = PluginState.Loaded,
            InstallDirectory = Path.Combine(pluginsBaseDir, "git-helper")
        });

        // 2. Windows Terminal Accent Sync
        _plugins.Add(new PluginItem
        {
            Manifest = new PluginManifest
            {
                Id = "plugin-terminal-sync",
                Name = "Windows Terminal Theme Sync",
                Version = "2.0.1",
                Author = "WinForge Core",
                Description = "Synchronizes your active Windows 11 accent color and dark/light mode with Windows Terminal profiles.",
                RequiredPermissions = new List<PermissionType> { PermissionType.FileWrite },
                HomepageUrl = "https://github.com/winforge/plugin-terminal-sync"
            },
            State = PluginState.Loaded,
            InstallDirectory = Path.Combine(pluginsBaseDir, "terminal-sync")
        });

        // 3. OBS Studio Broadcast Bridge
        _plugins.Add(new PluginItem
        {
            Manifest = new PluginManifest
            {
                Id = "plugin-obs-bridge",
                Name = "OBS Studio Broadcast Bridge",
                Version = "1.0.4",
                Author = "MediaMods",
                Description = "Enables OBS WebSocket connectivity to trigger scene changes and stream mute directly from hotkeys.",
                RequiredPermissions = new List<PermissionType> { PermissionType.NetworkAccess, PermissionType.ProcessControl },
                HomepageUrl = "https://github.com/winforge/plugin-obs-bridge"
            },
            State = PluginState.Loaded,
            InstallDirectory = Path.Combine(pluginsBaseDir, "obs-bridge")
        });

        // 4. Scan disk for installed custom plugins from %LocalAppData%\WinForge\plugins
        try
        {
            Directory.CreateDirectory(pluginsBaseDir);
            foreach (var subDir in Directory.GetDirectories(pluginsBaseDir))
            {
                var manifestPath = Path.Combine(subDir, "plugin.json");
                if (File.Exists(manifestPath))
                {
                    try
                    {
                        var json = File.ReadAllText(manifestPath);
                        var manifest = System.Text.Json.JsonSerializer.Deserialize<PluginManifest>(json);
                        if (manifest != null && !_plugins.Any(p => p.Manifest.Id == manifest.Id))
                        {
                            _plugins.Add(new PluginItem
                            {
                                Manifest = manifest,
                                State = PluginState.Disabled,
                                InstallDirectory = subDir
                            });
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }

        // Register default grants for built-in plugins in permission manager
        foreach (var p in _plugins)
        {
            foreach (var perm in p.Manifest.RequiredPermissions)
            {
                _permissionManager.GrantPermission(p.Manifest.Id, perm);
            }
        }
    }

    public IReadOnlyList<PluginItem> GetPlugins() => _plugins.ToList();

    public Task<ActionResult> TogglePluginAsync(string id)
    {
        var item = _plugins.FirstOrDefault(p => p.Manifest.Id == id);
        if (item == null) return Task.FromResult(ActionResult.Fail("Plugin not found."));

        if (item.State == PluginState.Loaded)
        {
            item.State = PluginState.Disabled;
            return Task.FromResult(ActionResult.Ok($"Disabled plugin '{item.Manifest.Name}'."));
        }
        else
        {
            // Verify permissions before enabling
            var permCheck = VerifyPermissions(id);
            if (!permCheck.Success)
            {
                item.State = PluginState.FailedPermissionCheck;
                return Task.FromResult(permCheck);
            }

            item.State = PluginState.Loaded;
            return Task.FromResult(ActionResult.Ok($"Enabled plugin '{item.Manifest.Name}'."));
        }
    }

    public Task<ActionResult> InstallPluginAsync(PluginManifest manifest)
    {
        if (manifest == null || string.IsNullOrWhiteSpace(manifest.Id))
        {
            return Task.FromResult(ActionResult.Fail("Invalid plugin manifest."));
        }

        if (_plugins.Any(p => p.Manifest.Id == manifest.Id))
        {
            return Task.FromResult(ActionResult.Fail($"Plugin with ID '{manifest.Id}' is already installed."));
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(localAppData, "WinForge", "plugins", manifest.Id);

        var item = new PluginItem
        {
            Manifest = manifest,
            State = PluginState.Disabled, // Installed disabled pending permission review
            InstallDirectory = dir
        };

        _plugins.Add(item);
        return Task.FromResult(ActionResult.Ok($"Installed plugin '{manifest.Name}'. Enable it after reviewing permissions."));
    }

    public ActionResult VerifyPermissions(string pluginId)
    {
        var item = _plugins.FirstOrDefault(p => p.Manifest.Id == pluginId);
        if (item == null) return ActionResult.Fail("Plugin not found.");

        foreach (var perm in item.Manifest.RequiredPermissions)
        {
            if (!_permissionManager.HasPermission(pluginId, perm))
            {
                return ActionResult.Fail($"Plugin requires permission '{perm}' which has not been granted by user security policy.");
            }
        }

        return ActionResult.Ok("All permissions verified.");
    }
}
