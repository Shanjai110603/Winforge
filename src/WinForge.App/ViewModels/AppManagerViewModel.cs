using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.App.Services;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Applications;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class AppManagerViewModel : ObservableObject
{
    private readonly IAppManagerService _appService;
    private readonly IAuditRepository _auditRepository;
    private readonly IConfirmationService _confirmation;
    private List<InstalledAppItem> _allApps = new();

    public AppManagerViewModel(IAppManagerService appService, IAuditRepository auditRepository, IConfirmationService confirmation)
    {
        _appService = appService;
        _auditRepository = auditRepository;
        _confirmation = confirmation;
    }

    [ObservableProperty]
    private ObservableCollection<InstalledAppItem> _filteredApps = new();

    [ObservableProperty]
    private ObservableCollection<LeftoverItem> _leftovers = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedApp))]
    private InstalledAppItem? _selectedApp;

    public bool HasSelectedApp => SelectedApp != null;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Loading installed applications...";

    [ObservableProperty]
    private int _totalAppsCount;

    [ObservableProperty]
    private bool _hasLeftovers;

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    [RelayCommand]
    public async Task RefreshAppsAsync()
    {
        IsBusy = true;
        StatusMessage = "Enumerating installed software from Registry and Package Managers...";
        Leftovers.Clear();
        HasLeftovers = false;

        try
        {
            var apps = await _appService.GetInstalledAppsAsync();
            _allApps = apps.ToList();
            TotalAppsCount = _allApps.Count;

            ApplyFilter();
            StatusMessage = $"Discovered {TotalAppsCount} installed applications.";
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

    private void ApplyFilter()
    {
        var q = SearchQuery?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(q)
            ? _allApps
            : _allApps.Where(a => a.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                  a.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase));

        FilteredApps.Clear();
        foreach (var app in filtered) FilterApps(app);
    }

    private void FilterApps(InstalledAppItem app) => FilteredApps.Add(app);

    [RelayCommand]
    public async Task ScanLeftoversAsync()
    {
        if (SelectedApp == null) return;

        IsBusy = true;
        StatusMessage = $"Scanning residual folders & registry keys for '{SelectedApp.DisplayName}'...";
        Leftovers.Clear();
        HasLeftovers = false;

        try
        {
            if (await _appService.IsInstalledAsync(SelectedApp))
            {
                StatusMessage = $"'{SelectedApp.DisplayName}' is still installed, so its files are in use. Uninstall it first, then scan for leftovers.";
                return;
            }

            var items = await _appService.ScanLeftoversAsync(SelectedApp);
            Leftovers.Clear();
            foreach (var item in items) Leftovers.Add(item);

            HasLeftovers = items.Count > 0;
            StatusMessage = items.Count > 0
                ? $"Found {items.Count} residual folder(s) and registry key(s)."
                : $"No residual traces found on disk for '{SelectedApp.DisplayName}'.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Leftover scan error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task PurgeLeftoversAsync()
    {
        if (Leftovers.Count == 0 || SelectedApp == null) return;

        var app = SelectedApp;
        var items = Leftovers.ToList();
        var confirmed = await _confirmation.ConfirmAsync(new ActionPreview
        {
            Title = $"Remove leftovers of {app.DisplayName}?",
            Explanation = "These folders and registry keys will be removed. They may contain the app's settings and saved data.",
            Risk = ActionRisk.Dangerous,
            AffectedItems = items.Select(i => string.IsNullOrEmpty(i.FormattedSize) ? i.Path : $"{i.Path} ({i.FormattedSize})").ToList(),
            Warnings = new[] { "Folders go to the Recycle Bin. Registry keys are backed up to a file first." }
        }, "Remove");
        if (!confirmed)
        {
            StatusMessage = "Cancelled. Nothing was removed.";
            return;
        }

        IsBusy = true;
        StatusMessage = "Removing leftovers...";

        try
        {
            var result = await _appService.PurgeLeftoversAsync(items);

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "app_manager",
                ActionId = "purge_leftovers",
                Target = app.DisplayName,
                DetailsJson = $"{{\"purged\": {result.AffectedCount}}}",
                RiskLevel = ActionRisk.Review,
                Status = result.Success ? "Success" : "Failed"
            });

            Leftovers.Clear();
            foreach (var item in await _appService.ScanLeftoversAsync(app)) Leftovers.Add(item);
            HasLeftovers = Leftovers.Count > 0;
            StatusMessage = result.Message;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Purge error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task UninstallAppAsync()
    {
        if (SelectedApp == null) return;

        var app = SelectedApp;
        var confirmed = await _confirmation.ConfirmAsync(new ActionPreview
        {
            Title = $"Uninstall {app.DisplayName}?",
            Explanation = "This starts the app's own uninstaller. Some uninstallers begin removing files immediately.",
            Risk = ActionRisk.Dangerous,
            IsReversible = false
        }, "Uninstall");
        if (!confirmed)
        {
            StatusMessage = "Cancelled.";
            return;
        }

        var result = await _appService.RunUninstallAsync(app);
        StatusMessage = result.Success ? result.Message : result.ErrorMessage ?? "Uninstall failed.";

        if (result.Success)
        {
            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "app_manager",
                ActionId = "run_uninstall",
                Target = app.DisplayName,
                DetailsJson = "{}",
                RiskLevel = ActionRisk.Dangerous,
                Status = "Success"
            });
        }
    }
}
