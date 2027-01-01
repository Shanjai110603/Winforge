using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Audio;

namespace WinForge.App.ViewModels;

public partial class AudioStudioViewModel : ObservableObject
{
    private readonly IAudioStudioService _audioService;

    public AudioStudioViewModel(IAudioStudioService audioService)
    {
        _audioService = audioService;
        RefreshAll();
    }

    [ObservableProperty]
    private ObservableCollection<AudioDeviceItem> _devices = new();

    [ObservableProperty]
    private ObservableCollection<AudioSessionItem> _sessions = new();

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [RelayCommand]
    public void RefreshAll()
    {
        foreach (var session in Sessions) session.PropertyChanged -= OnSessionChanged;
        Devices.Clear();
        Sessions.Clear();
        try
        {
            foreach (var device in _audioService.GetDevices()) Devices.Add(device);
            foreach (var session in _audioService.GetActiveSessions())
            {
                session.PropertyChanged += OnSessionChanged;
                Sessions.Add(session);
            }
            StatusMessage = Devices.Count == 0
                ? "Windows reports no sound devices."
                : $"{Devices.Count} sound devices. {Sessions.Count} programs have sound open.";
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            StatusMessage = $"Windows sound could not be read: {ex.Message}";
        }
    }

    [RelayCommand]
    public void ToggleMute(AudioSessionItem session)
    {
        if (session == null) return;
        var mute = !session.IsMuted;
        var result = _audioService.SetSessionMute(session.ProcessId, mute);
        if (result.Success) session.IsMuted = mute;
        StatusMessage = $"{session.DisplayName}: {result.Message}";
    }

    private void OnSessionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AudioSessionItem.VolumePercent) || sender is not AudioSessionItem session) return;
        var result = _audioService.SetSessionVolume(session.ProcessId, (int)session.VolumePercent);
        StatusMessage = $"{session.DisplayName}: {result.Message}";
    }
}
