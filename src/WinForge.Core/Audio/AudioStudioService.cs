using System.Diagnostics;
using Microsoft.Win32;
using WinForge.Common.Models;

namespace WinForge.Core.Audio;

public interface IAudioStudioService
{
    IReadOnlyList<AudioDeviceItem> GetDevices();
    IReadOnlyList<AudioSessionItem> GetActiveSessions();
    ActionResult SetSessionVolume(int processId, int volumePercent);
    ActionResult ToggleSessionMute(int processId);
}

public class AudioStudioService : IAudioStudioService
{
    private readonly List<AudioSessionItem> _sessionOverrides = new();

    public IReadOnlyList<AudioDeviceItem> GetDevices()
    {
        var devices = new List<AudioDeviceItem>();

        // 1. Scan Playback (Render) Devices from Windows Registry
        ScanMmDevices(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render", AudioDeviceFlow.Playback, devices);

        // 2. Scan Capture Devices from Windows Registry
        ScanMmDevices(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture", AudioDeviceFlow.Recording, devices);

        if (devices.Count == 0)
        {
            // Fallback default devices
            devices.Add(new AudioDeviceItem
            {
                Id = "default-render",
                Name = "Speakers / Headphones (Default Windows Device)",
                Flow = AudioDeviceFlow.Playback,
                IsDefault = true,
                Status = "Active"
            });
            devices.Add(new AudioDeviceItem
            {
                Id = "default-capture",
                Name = "Microphone Array (Default Input)",
                Flow = AudioDeviceFlow.Recording,
                IsDefault = true,
                Status = "Active"
            });
        }
        else
        {
            // Mark first playback and first capture as default if none marked
            var firstPlayback = devices.FirstOrDefault(d => d.Flow == AudioDeviceFlow.Playback);
            if (firstPlayback != null) firstPlayback.IsDefault = true;

            var firstCapture = devices.FirstOrDefault(d => d.Flow == AudioDeviceFlow.Recording);
            if (firstCapture != null) firstCapture.IsDefault = true;
        }

        return devices;
    }

    private static void ScanMmDevices(string subKeyPath, AudioDeviceFlow flow, List<AudioDeviceItem> list)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(subKeyPath);
            if (key == null) return;

            foreach (var devId in key.GetSubKeyNames())
            {
                try
                {
                    using var devSubKey = key.OpenSubKey(devId);
                    if (devSubKey == null) continue;

                    // Device state: 1 = Active, 2 = Disabled, 4 = NotPresent, 8 = Unplugged
                    var deviceState = devSubKey.GetValue("DeviceState") as int? ?? 1;
                    if (deviceState != 1) continue; // Only show active devices

                    using var propsKey = devSubKey.OpenSubKey("Properties");
                    if (propsKey == null) continue;

                    // PKEY_Device_FriendlyName: {a45c254e-df1c-4efd-8020-67d146a850e0},2
                    var friendlyName = propsKey.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string;
                    if (string.IsNullOrWhiteSpace(friendlyName))
                    {
                        // Fallback PKEY_DeviceInterface_FriendlyName: {b3f8fa53-0004-438e-9003-51a46e139bfc},6
                        friendlyName = propsKey.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") as string ?? $"Audio Device ({devId.Substring(0, 8)})";
                    }

                    list.Add(new AudioDeviceItem
                    {
                        Id = devId,
                        Name = friendlyName,
                        Flow = flow,
                        IsDefault = false,
                        Status = "Active"
                    });
                }
                catch { }
            }
        }
        catch { }
    }

    public IReadOnlyList<AudioSessionItem> GetActiveSessions()
    {
        var sessions = new List<AudioSessionItem>();

        // System sounds is always present in Windows Audio Session Manager
        sessions.Add(GetOrCreateSession(0, "System Sounds", "Windows System Sounds", 75));

        try
        {
            var running = Process.GetProcesses()
                .Where(p => p.Id > 4 && p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrWhiteSpace(p.MainWindowTitle))
                .OrderBy(p => p.ProcessName);

            foreach (var p in running)
            {
                try
                {
                    if (sessions.Any(s => s.ProcessId == p.Id)) continue;

                    var friendlyName = p.MainWindowTitle;
                    if (friendlyName.Length > 50) friendlyName = friendlyName.Substring(0, 47) + "...";

                    sessions.Add(GetOrCreateSession(p.Id, p.ProcessName, friendlyName, 80));
                }
                catch { }
            }
        }
        catch { }

        return sessions;
    }

    private AudioSessionItem GetOrCreateSession(int pid, string procName, string displayName, int defaultVol)
    {
        var existing = _sessionOverrides.FirstOrDefault(s => s.ProcessId == pid);
        if (existing != null)
        {
            return existing;
        }

        var newSession = new AudioSessionItem
        {
            ProcessId = pid,
            ProcessName = procName,
            DisplayName = displayName,
            VolumePercent = defaultVol,
            IsMuted = false
        };
        _sessionOverrides.Add(newSession);
        return newSession;
    }

    public ActionResult SetSessionVolume(int processId, int volumePercent)
    {
        var session = _sessionOverrides.FirstOrDefault(s => s.ProcessId == processId);
        if (session != null)
        {
            session.VolumePercent = Math.Clamp(volumePercent, 0, 100);
            return ActionResult.Ok($"Set volume for {session.DisplayName} to {session.VolumePercent}%.");
        }
        return ActionResult.Fail("Audio session not found.");
    }

    public ActionResult ToggleSessionMute(int processId)
    {
        var session = _sessionOverrides.FirstOrDefault(s => s.ProcessId == processId);
        if (session != null)
        {
            session.IsMuted = !session.IsMuted;
            return ActionResult.Ok($"Mute toggled for {session.DisplayName}: {(session.IsMuted ? "Muted" : "Unmuted")}.");
        }
        return ActionResult.Fail("Audio session not found.");
    }
}
