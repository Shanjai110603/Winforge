using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Plugins;

namespace WinForge.App.ViewModels;

public partial class PluginCenterViewModel : ObservableObject
{
    private readonly IPluginManagerService _pluginService;

    public PluginCenterViewModel(IPluginManagerService pluginService)
    {
        _pluginService = pluginService;
        RefreshPlugins();
    }

    [ObservableProperty]
    private ObservableCollection<PluginItem> _plugins = new();

    [ObservableProperty]
    private string _statusMessage = "Plugin ecosystem initialized.";

    [ObservableProperty]
    private int _activePluginCount;

    [RelayCommand]
    public void RefreshPlugins()
    {
        Plugins.Clear();
        int active = 0;
        foreach (var plugin in _pluginService.GetPlugins())
        {
            Plugins.Add(plugin);
            if (plugin.State == PluginState.Loaded) active++;
        }
        ActivePluginCount = active;
        StatusMessage = $"{Plugins.Count} plugins available ({active} active).";
    }

    [RelayCommand]
    public async Task TogglePluginAsync(PluginItem plugin)
    {
        if (plugin == null) return;
        StatusMessage = $"Updating plugin {plugin.Manifest.Name}...";
        var res = await _pluginService.TogglePluginAsync(plugin.Manifest.Id);
        StatusMessage = res.Message;
        RefreshPlugins();
    }

    [RelayCommand]
    public void OpenPluginsFolder()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(localAppData, "WinForge", "plugins");
        Directory.CreateDirectory(dir);

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        }
        catch { }
    }
}
