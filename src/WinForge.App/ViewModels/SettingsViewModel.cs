using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Shell;
using WinForge.Core.Startup;
using WinForge.Settings;

namespace WinForge.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsManager _settingsManager;
    private readonly IStartupManagerService _startupManager;
    private readonly IExplorerContextMenuManager _contextMenuManager;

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

    [ObservableProperty]
    private bool _confirmDangerousActions;

    [ObservableProperty]
    private bool _createUndoSnapshots;

    [ObservableProperty]
    private string _universalSearchHotkey;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public SettingsViewModel(
        ISettingsManager settingsManager,
        IStartupManagerService startupManager,
        IExplorerContextMenuManager contextMenuManager)
    {
        _settingsManager = settingsManager;
        _startupManager = startupManager;
        _contextMenuManager = contextMenuManager;

        _startWithWindows = _startupManager.IsStartupEnabled();
        _minimizeToTray = _settingsManager.General.MinimizeToTray;
        _enableExplorerContextMenu = _contextMenuManager.IsRegistered();
        _useMicaBackdrop = _settingsManager.Appearance.UseMicaBackdrop;
        _theme = _settingsManager.Appearance.Theme;
        _confirmDangerousActions = _settingsManager.Safety.ConfirmDangerousActions;
        _createUndoSnapshots = _settingsManager.Safety.CreateUndoSnapshotByDefault;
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
            ConfirmDangerousActions = ConfirmDangerousActions,
            CreateUndoSnapshotByDefault = CreateUndoSnapshots
        });

        _settingsManager.UpdateHotkeys(h => h with
        {
            UniversalSearchHotkey = UniversalSearchHotkey
        });

        // Apply Windows OS integrations
        if (StartWithWindows)
        {
            _startupManager.EnableStartup(delayed: true);
        }
        else
        {
            _startupManager.DisableStartup();
        }

        if (EnableExplorerContextMenu)
        {
            _contextMenuManager.Register();
        }
        else
        {
            _contextMenuManager.Unregister();
        }

        StatusMessage = "Preferences and Windows integrations saved successfully.";
    }
}
