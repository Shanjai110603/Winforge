using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Input;
using WinForge.Core.Shell;
using WinForge.Core.Startup;
using WinForge.Settings;

namespace WinForge.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsManager _settingsManager;
    private readonly IStartupManagerService _startupManager;
    private readonly IExplorerContextMenuManager _contextMenuManager;
    private readonly IGlobalHotkey _searchHotkey;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _minimizeToTray;

    [ObservableProperty]
    private bool _enableExplorerContextMenu;

    [ObservableProperty]
    private bool _useMicaBackdrop;

    [ObservableProperty]
    private string _theme;

    public IReadOnlyList<string> Themes { get; } = new[] { "System", "Light", "Dark" };

    [ObservableProperty]
    private bool _confirmDangerousActions;

    [ObservableProperty]
    private string _universalSearchHotkey;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public SettingsViewModel(
        ISettingsManager settingsManager,
        IStartupManagerService startupManager,
        IExplorerContextMenuManager contextMenuManager,
        IGlobalHotkey searchHotkey)
    {
        _searchHotkey = searchHotkey;
        _settingsManager = settingsManager;
        _startupManager = startupManager;
        _contextMenuManager = contextMenuManager;

        _startWithWindows = _startupManager.IsStartupEnabled();
        _minimizeToTray = _settingsManager.General.MinimizeToTray;
        _enableExplorerContextMenu = _contextMenuManager.IsRegistered();
        _useMicaBackdrop = _settingsManager.Appearance.UseMicaBackdrop;
        _theme = _settingsManager.Appearance.Theme;
        _confirmDangerousActions = _settingsManager.Safety.ConfirmDangerousActions;
        _universalSearchHotkey = _settingsManager.Hotkeys.UniversalSearchHotkey;
    }

    [RelayCommand]
    private void SaveSettings()
    {
        _settingsManager.UpdateGeneral(g => g with
        {
            StartWithWindows = StartWithWindows,
            MinimizeToTray = MinimizeToTray,
            EnableExplorerContextMenu = EnableExplorerContextMenu
        });

        _settingsManager.UpdateAppearance(a => a with
        {
            UseMicaBackdrop = UseMicaBackdrop,
            Theme = Theme
        });

        _settingsManager.UpdateSafety(s => s with
        {
            ConfirmDangerousActions = ConfirmDangerousActions
        });

        _settingsManager.UpdateHotkeys(h => h with
        {
            UniversalSearchHotkey = UniversalSearchHotkey
        });

        // Apply Windows OS integrations
        var problems = new List<string>();
        var startup = StartWithWindows ? _startupManager.EnableStartup(delayed: true) : _startupManager.DisableStartup();
        if (!startup.Success) problems.Add(startup.ErrorMessage ?? startup.Message);
        var menu = EnableExplorerContextMenu ? _contextMenuManager.Register() : _contextMenuManager.Unregister();
        if (!menu.Success) problems.Add(menu.ErrorMessage ?? menu.Message);

        var mainWindow = App.MainWindow as MainWindow;
        mainWindow?.ApplyAppearance(_settingsManager.Appearance);

        var shortcut = UniversalSearchHotkey.Trim();
        var result = _searchHotkey.Set(shortcut);
        mainWindow?.ShowSearchShortcut(result.Success ? shortcut : string.Empty);
        if (!result.Success) problems.Add($"The search shortcut does not work: {result.Message}");
        StatusMessage = problems.Count == 0 ? "Saved." : $"Saved, but: {string.Join(" ", problems)}";
    }
}
