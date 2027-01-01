using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Windows;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class WindowWorkspaceViewModel : ObservableObject
{
    private readonly IWindowManagerService _windowManager;
    private readonly IAuditRepository _auditRepository;
    private readonly IWorkspaceStore _workspaces;

    public WindowWorkspaceViewModel(IWindowManagerService windowManager, IAuditRepository auditRepository, IWorkspaceStore workspaces)
    {
        _workspaces = workspaces;
        foreach (var saved in workspaces.Load()) SavedWorkspaces.Add(saved);
        _windowManager = windowManager;
        _auditRepository = auditRepository;

        // Load monitors and layouts
        var monitors = _windowManager.GetMonitors();
        foreach (var m in monitors) Monitors.Add(m);
        SelectedMonitor = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();

        var layouts = _windowManager.GetDefaultLayouts();
        foreach (var l in layouts) Layouts.Add(l);
        SelectedLayout = layouts.FirstOrDefault();
    }

    [ObservableProperty]
    private ObservableCollection<DisplayMonitorInfo> _monitors = new();

    [ObservableProperty]
    private DisplayMonitorInfo? _selectedMonitor;

    [ObservableProperty]
    private ObservableCollection<ZoneLayout> _layouts = new();

    [ObservableProperty]
    private ZoneLayout? _selectedLayout;

    [ObservableProperty]
    private ObservableCollection<CapturedWindowItem> _openWindows = new();

    [ObservableProperty]
    private ObservableCollection<WorkspaceSnapshot> _savedWorkspaces = new();

    [ObservableProperty]
    private string _newWorkspaceName = string.Empty;

    [ObservableProperty]
    private string _statusMessage = "Ready to manage windows and workspaces.";

    [ObservableProperty]
    private bool _isBusy;

    [RelayCommand]
    public void RefreshWindows()
    {
        IsBusy = true;
        StatusMessage = "Enumerating visible application windows...";

        try
        {
            var list = _windowManager.GetOpenWindows();
            OpenWindows.Clear();
            foreach (var win in list) OpenWindows.Add(win);

            StatusMessage = $"Found {list.Count} active application window(s).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task ToggleAlwaysOnTopAsync(CapturedWindowItem item)
    {
        if (item == null) return;

        bool newState = !item.IsAlwaysOnTop;
        var result = await _windowManager.SetAlwaysOnTopAsync(item.Handle, newState);

        if (result.Success)
        {
            item.IsAlwaysOnTop = newState;
            StatusMessage = $"{item.DisplayName}: {(newState ? "Pinned TopMost" : "Unpinned")}.";

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "window_studio",
                ActionId = "toggle_topmost",
                Target = item.DisplayName,
                DetailsJson = $"{{\"topmost\": {newState.ToString().ToLower()}}}",
                RiskLevel = ActionRisk.Safe,
                Status = "Success"
            });

            RefreshWindows();
        }
        else
        {
            StatusMessage = result.ErrorMessage ?? "Failed to toggle Always On Top.";
        }
    }

    [RelayCommand]
    public async Task SnapToZoneAsync(Tuple<CapturedWindowItem, ZoneRect> args)
    {
        if (args == null || SelectedMonitor == null) return;

        var win = args.Item1;
        var zone = args.Item2;

        var result = await _windowManager.SnapWindowToZoneAsync(win.Handle, zone, SelectedMonitor);
        StatusMessage = result.Success ? result.Message : result.ErrorMessage ?? "Failed to snap window.";
    }

    [RelayCommand]
    public async Task CaptureWorkspaceAsync()
    {
        IsBusy = true;
        StatusMessage = "Capturing workspace layout snapshot...";

        try
        {
            var snap = await _windowManager.CaptureCurrentWorkspaceAsync(NewWorkspaceName);
            SavedWorkspaces.Add(snap);
            _workspaces.Save(SavedWorkspaces.ToList());
            NewWorkspaceName = string.Empty;

            StatusMessage = $"Captured '{snap.Name}' with {snap.WindowCount} window positions.";

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "window_workspace",
                ActionId = "capture_workspace",
                Target = snap.Name,
                DetailsJson = $"{{\"windows\": {snap.WindowCount}}}",
                RiskLevel = ActionRisk.Safe,
                Status = "Success"
            });
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error capturing: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task RestoreWorkspaceAsync(WorkspaceSnapshot snapshot)
    {
        if (snapshot == null) return;

        IsBusy = true;
        StatusMessage = $"Restoring workspace '{snapshot.Name}'...";

        try
        {
            var result = await _windowManager.RestoreWorkspaceAsync(snapshot);
            var message = result.Message;

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "window_workspace",
                ActionId = "restore_workspace",
                Target = snapshot.Name,
                DetailsJson = $"{{\"restored\": {result.AffectedCount}}}",
                RiskLevel = ActionRisk.Review,
                Status = result.Success ? "Success" : "Failed"
            });

            RefreshWindows();
            StatusMessage = message;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error restoring: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void DeleteWorkspace(WorkspaceSnapshot snapshot)
    {
        if (snapshot == null || !SavedWorkspaces.Remove(snapshot)) return;
        try
        {
            _workspaces.Save(SavedWorkspaces.ToList());
            StatusMessage = $"Removed the layout '{snapshot.Name}'.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"The change could not be saved: {ex.Message}";
        }
    }
}
