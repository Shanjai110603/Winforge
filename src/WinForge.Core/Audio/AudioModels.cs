using System.ComponentModel;

namespace WinForge.Core.Audio;

public enum AudioDeviceFlow
{
    Playback,
    Recording
}

public class AudioDeviceItem
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public AudioDeviceFlow Flow { get; init; }
    public bool IsDefault { get; set; }
    public string Status { get; init; } = "Active";
    public string FlowDisplay => Flow == AudioDeviceFlow.Playback ? "Output (Speaker/Headphone)" : "Input (Microphone)";
}

public class AudioSessionItem : INotifyPropertyChanged
{
    private double _volumePercent;
    private bool _isMuted;

    public event PropertyChangedEventHandler? PropertyChanged;

    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;

    public double VolumePercent
    {
        get => _volumePercent;
        set
        {
            if (value == _volumePercent) return;
            _volumePercent = value;
            Changed(nameof(VolumePercent));
            Changed(nameof(FormattedVolume));
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (value == _isMuted) return;
            _isMuted = value;
            Changed(nameof(IsMuted));
            Changed(nameof(MuteLabel));
        }
    }

    public string FormattedVolume => $"{VolumePercent:F0}%";
    public string MuteLabel => IsMuted ? "Unmute" : "Mute";

    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
