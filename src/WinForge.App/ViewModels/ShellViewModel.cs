using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Common.Enums;
using WinForge.Core.Events;
using WinForge.Core.Modules;
using WinForge.Settings;

namespace WinForge.App.ViewModels;

public partial class ShellViewModel : ObservableObject
{
    private readonly IEventBus _eventBus;
    private readonly ISettingsManager _settingsManager;
    private readonly IModuleRegistry _moduleRegistry;

    [ObservableProperty]
    private string _currentProfile = "Balanced";

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private bool _isCommandPaletteOpen;

    public Microsoft.UI.Xaml.Visibility CommandPaletteVisibility =>
        IsCommandPaletteOpen ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    partial void OnIsCommandPaletteOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(CommandPaletteVisibility));
    }

    [ObservableProperty]
    private string _statusMessage = "Ready";

    [ObservableProperty]
    private int _notificationCount = 3;

    public ObservableCollection<string> AvailableProfiles { get; } = new()
    {
        "Balanced",
        "Performance",
        "Battery",
        "Gaming",
        "Developer",
        "Recording"
    };

    public ShellViewModel(IEventBus eventBus, ISettingsManager settingsManager, IModuleRegistry moduleRegistry)
    {
        _eventBus = eventBus;
        _settingsManager = settingsManager;
        _moduleRegistry = moduleRegistry;
    }

    [RelayCommand]
    private void SwitchProfile(string profile)
    {
        CurrentProfile = profile;
        StatusMessage = $"Profile switched to {profile}";
        if (Enum.TryParse<ProfileType>(profile, out var pType))
        {
            _eventBus.Publish(new ProfileActivatedEvent(profile.ToLowerInvariant(), pType, profile));
        }
    }

    [RelayCommand]
    private void ToggleCommandPalette()
    {
        IsCommandPaletteOpen = !IsCommandPaletteOpen;
    }

    public event Action<string>? NavigationRequested;

    public void RequestNavigation(string tag)
    {
        IsCommandPaletteOpen = false;
        NavigationRequested?.Invoke(tag);
    }

    public void NavigateTo(string tag) => RequestNavigation(tag);

    [RelayCommand]
    private void OpenSearch()
    {
        IsCommandPaletteOpen = true;
    }
}
