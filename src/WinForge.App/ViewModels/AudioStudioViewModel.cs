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
    private string _statusMessage = "Audio devices and per-app sessions loaded.";

    [RelayCommand]
    public void RefreshAll()
    {
        Devices.Clear();
        foreach (var dev in _audioService.GetDevices())
        {
            Devices.Add(dev);
        }

        Sessions.Clear();
        foreach (var sess in _audioService.GetActiveSessions())
        {
            Sessions.Add(sess);
        }

        StatusMessage = $"Found {Devices.Count} audio endpoints and {Sessions.Count} active application audio channels.";
    }

    [RelayCommand]
    public void ToggleMute(AudioSessionItem session)
    {
        if (session == null) return;
        var res = _audioService.ToggleSessionMute(session.ProcessId);
        StatusMessage = res.Message;
        RefreshSessions();
    }

    [RelayCommand]
    public void SetVolume((AudioSessionItem session, int volume) param)
    {
        if (param.session == null) return;
        var res = _audioService.SetSessionVolume(param.session.ProcessId, param.volume);
        StatusMessage = res.Message;
    }

    public void RefreshSessions()
    {
        Sessions.Clear();
        foreach (var sess in _audioService.GetActiveSessions())
        {
            Sessions.Add(sess);
        }
    }
}
