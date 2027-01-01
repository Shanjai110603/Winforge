using System.Diagnostics;
using System.Runtime.InteropServices;
using WinForge.Common.Models;

namespace WinForge.Core.Audio;

public interface IAudioStudioService
{
    IReadOnlyList<AudioDeviceItem> GetDevices();

    /// <summary>Programs that have sound open, as in the Windows volume mixer.</summary>
    IReadOnlyList<AudioSessionItem> GetActiveSessions();
    ActionResult SetSessionVolume(int processId, int volumePercent);
    ActionResult SetSessionMute(int processId, bool mute);
}

public class AudioStudioService : IAudioStudioService
{
    private const int Playback = 0, Recording = 1;
    private const int ActiveDevices = 1;
    private const int AllContexts = 23;
    private const int ExpiredSession = 2;
    private const ushort TextValue = 31;
    private static PropertyKey s_friendlyName = new() { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };

    public IReadOnlyList<AudioDeviceItem> GetDevices()
    {
        var list = new List<AudioDeviceItem>();
        if (!OperatingSystem.IsWindows()) return list;

        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        foreach (var flow in new[] { Playback, Recording })
        {
            string? defaultId = null;
            if (enumerator.GetDefaultAudioEndpoint(flow, 0, out var main) == 0) main.GetId(out defaultId);

            foreach (var device in GetDevices(enumerator, flow))
            {
                if (device.GetId(out var id) != 0) continue;
                list.Add(new AudioDeviceItem
                {
                    Id = id,
                    Name = GetName(device) ?? "Unnamed device",
                    Flow = flow == Playback ? AudioDeviceFlow.Playback : AudioDeviceFlow.Recording,
                    IsDefault = id == defaultId,
                    Status = id == defaultId ? "Default" : "Active"
                });
            }
        }
        return list;
    }

    public IReadOnlyList<AudioSessionItem> GetActiveSessions()
    {
        // A program may play on several devices, or open several streams. It is listed once.
        var list = new List<AudioSessionItem>();
        foreach (var (processId, volume) in GetSessions())
        {
            if (list.Any(s => s.ProcessId == processId)) continue;
            if (volume.GetMasterVolume(out var level) != 0 || volume.GetMute(out var isMuted) != 0) continue;
            var (name, title) = Describe(processId);
            list.Add(new AudioSessionItem
            {
                ProcessId = processId,
                ProcessName = name,
                DisplayName = title,
                VolumePercent = Math.Round(level * 100),
                IsMuted = isMuted
            });
        }
        return list.OrderBy(s => s.ProcessId == 0 ? 0 : 1).ThenBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public ActionResult SetSessionVolume(int processId, int volumePercent)
    {
        var percent = Math.Clamp(volumePercent, 0, 100);
        return Change(processId, (ISimpleAudioVolume v, ref Guid context) => v.SetMasterVolume(percent / 100f, ref context), $"Volume set to {percent}%.");
    }

    public ActionResult SetSessionMute(int processId, bool mute) =>
        Change(processId, (ISimpleAudioVolume v, ref Guid context) => v.SetMute(mute, ref context), mute ? "Muted." : "Sound is on again.");

    private delegate int VolumeChange(ISimpleAudioVolume volume, ref Guid context);

    private static ActionResult Change(int processId, VolumeChange change, string success)
    {
        int changed = 0, failed = 0;
        foreach (var (_, volume) in GetSessions().Where(s => s.ProcessId == processId))
        {
            var context = Guid.Empty;
            if (change(volume, ref context) == 0) changed++;
            else failed++;
        }
        if (failed > 0) return ActionResult.Fail("Windows did not accept the change.");
        return changed > 0 ? ActionResult.Ok(success, changed) : ActionResult.Fail("This program is no longer playing sound. Refresh the list.");
    }

    private static List<(int ProcessId, ISimpleAudioVolume Volume)> GetSessions()
    {
        var list = new List<(int, ISimpleAudioVolume)>();
        if (!OperatingSystem.IsWindows()) return list;

        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        foreach (var device in GetDevices(enumerator, Playback))
        {
            var managerId = typeof(IAudioSessionManager2).GUID;
            if (device.Activate(ref managerId, AllContexts, IntPtr.Zero, out var instance) != 0) continue;
            if (((IAudioSessionManager2)instance).GetSessionEnumerator(out var sessions) != 0 || sessions.GetCount(out var count) != 0) continue;
            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != 0) continue;
                var control = (IAudioSessionControl2)session;
                if (control.GetState(out var state) != 0 || state == ExpiredSession) continue;
                var isSystemSounds = control.IsSystemSoundsSession() == 0;
                control.GetProcessId(out var processId);
                list.Add((isSystemSounds ? 0 : (int)processId, (ISimpleAudioVolume)session));
            }
        }
        return list;
    }

    private static IEnumerable<IMMDevice> GetDevices(IMMDeviceEnumerator enumerator, int flow)
    {
        if (enumerator.EnumAudioEndpoints(flow, ActiveDevices, out var devices) != 0 || devices.GetCount(out var count) != 0) yield break;
        for (uint i = 0; i < count; i++)
        {
            if (devices.Item(i, out var device) == 0) yield return device;
        }
    }

    private static string? GetName(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var properties) != 0 || properties.GetValue(ref s_friendlyName, out var value) != 0) return null;
        try { return value.Type == TextValue ? Marshal.PtrToStringUni(value.Value) : null; }
        finally { PropVariant.PropVariantClear(ref value); }
    }

    private static (string Name, string Title) Describe(int processId)
    {
        if (processId == 0) return ("Windows", "System Sounds");
        try
        {
            using var process = Process.GetProcessById(processId);
            var title = process.MainWindowTitle;
            return (process.ProcessName, string.IsNullOrWhiteSpace(title) ? process.ProcessName : title);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return ($"Process {processId}", $"Process {processId}"); // It has just closed
        }
    }
}
