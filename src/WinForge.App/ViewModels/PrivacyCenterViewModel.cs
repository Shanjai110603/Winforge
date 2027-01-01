using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Privacy;

namespace WinForge.App.ViewModels;

public partial class PrivacyCenterViewModel : ObservableObject
{
    private readonly IPrivacyService _privacyService;

    public PrivacyCenterViewModel(IPrivacyService privacyService)
    {
        _privacyService = privacyService;
        RefreshSettings();
    }

    [ObservableProperty]
    private ObservableCollection<PrivacySettingItem> _privacySettings = new();

    [ObservableProperty]
    private string _statusMessage = "Local privacy audit loaded.";

    [ObservableProperty]
    private int _protectedCount;

    [ObservableProperty]
    private int _totalCount;

    [RelayCommand]
    public void RefreshSettings()
    {
        PrivacySettings.Clear();
        int count = 0;
        var items = _privacyService.GetPrivacySettings();
        foreach (var item in items)
        {
            PrivacySettings.Add(item);
            if (item.IsPrivate) count++;
        }
        ProtectedCount = count;
        TotalCount = items.Count;
        StatusMessage = $"Privacy Audit: {ProtectedCount} of {TotalCount} settings protected.";
    }

    [RelayCommand]
    public async Task ToggleSettingAsync(PrivacySettingItem item)
    {
        if (item == null) return;
        StatusMessage = $"Updating {item.Title}...";
        var res = await _privacyService.ToggleSettingAsync(item.Id);
        RefreshSettings();
        StatusMessage = res.Message;
    }

    [RelayCommand]
    public async Task ApplyAllRecommendedAsync()
    {
        StatusMessage = "Applying all recommended privacy protections...";
        var res = await _privacyService.ApplyAllRecommendationsAsync();
        RefreshSettings();
        StatusMessage = res.Message;
    }
}
