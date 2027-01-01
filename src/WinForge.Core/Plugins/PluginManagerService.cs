using System.Text.Json;
using System.Text.Json.Serialization;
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

/// <summary>
/// Lists plugins in the plugins folder. WinForge has nothing that can run them yet, so none is
/// ever shown as active and none gets permissions.
/// </summary>
public class PluginManagerService : IPluginManagerService
{
    private readonly List<PluginItem> _plugins = new();
    private readonly IPermissionManager _permissionManager;
    private readonly string _folder;

    public PluginManagerService(IPermissionManager permissionManager)
        : this(permissionManager, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinForge", "plugins"))
    {
    }

    public PluginManagerService(IPermissionManager permissionManager, string folder)
    {
        _permissionManager = permissionManager;
        _folder = folder;
    }

    public IReadOnlyList<PluginItem> GetPlugins()
    {
        if (!Directory.Exists(_folder)) return _plugins.ToList();
        foreach (var folder in Directory.GetDirectories(_folder))
        {
            try
            {
                var path = Path.Combine(folder, "plugin.json");
                if (!File.Exists(path)) continue;
                var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(path), ManifestJson);
                if (string.IsNullOrWhiteSpace(manifest?.Id) || _plugins.Any(p => p.Manifest.Id == manifest.Id)) continue;
                _plugins.Add(new PluginItem { Manifest = manifest, State = PluginState.Disabled, InstallDirectory = folder });
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { } // Not a readable plugin
        }
        return _plugins.ToList();
    }

    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public Task<ActionResult> TogglePluginAsync(string id)
    {
        var item = _plugins.FirstOrDefault(p => p.Manifest.Id == id);
        return Task.FromResult(ActionResult.Fail(item == null
            ? "Plugin not found."
            : $"WinForge cannot run plugins yet, so '{item.Manifest.Name}' was not turned on."));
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

        var dir = Path.Combine(_folder, manifest.Id);

        var item = new PluginItem
        {
            Manifest = manifest,
            State = PluginState.Disabled, // Installed disabled pending permission review
            InstallDirectory = dir
        };

        _plugins.Add(item);
        return Task.FromResult(ActionResult.Ok($"Added '{manifest.Name}' to the list. WinForge cannot run plugins yet."));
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
