using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Applications;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class AppManagerViewModel : ObservableObject
{
    private readonly IAppManagerService _appService;
    private readonly IAuditRepository _auditRepository;
    private List<InstalledAppItem> _allApps = new();

    public AppManagerViewModel(IAppManagerService appService, IAuditRepository auditRepository)
    {
        _appService = appService;
        _auditRepository = auditRepository;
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

        IsBusy = true;
        StatusMessage = "Purging residual leftover files to Recycle Bin...";

        try
        {
            var result = await _appService.PurgeLeftoversAsync(Leftovers.ToList());
            StatusMessage = result.Message;

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "app_manager",
                ActionId = "purge_leftovers",
                Target = SelectedApp.DisplayName,
                DetailsJson = $"{{\"purged\": {result.AffectedCount}}}",
                RiskLevel = ActionRisk.Review,
                Status = "Success"
            });

            Leftovers.Clear();
            HasLeftovers = false;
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

        var result = await _appService.RunUninstallAsync(SelectedApp);
        StatusMessage = result.Success ? result.Message : result.ErrorMessage ?? "Uninstall failed.";

        if (result.Success)
        {
            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "app_manager",
                ActionId = "run_uninstall",
                Target = SelectedApp.DisplayName,
                DetailsJson = "{}",
                RiskLevel = ActionRisk.Dangerous,
                Status = "Success"
            });
        }
    }
}
