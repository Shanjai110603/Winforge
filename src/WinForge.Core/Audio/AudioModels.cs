using WinForge.Common.Models;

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

public class AudioSessionItem
{
    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public int VolumePercent { get; set; } = 80;
    public bool IsMuted { get; set; }

    public string FormattedVolume => $"{VolumePercent}%";
}
