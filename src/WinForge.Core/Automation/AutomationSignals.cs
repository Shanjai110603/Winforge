using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WinForge.Core.Automation;

/// <summary>The state of the PC that automation rules react to.</summary>
public interface IAutomationSignals
{
    /// <summary>Names of running programs, without ".exe".</summary>
    IReadOnlySet<string> GetProcessNames();

    /// <summary>Charge in percent and whether it is being used up. Null without a battery.</summary>
    (int Percent, bool Discharging)? GetBattery();

    /// <summary>Name of the connected network, or null when offline.</summary>
    string? GetNetworkName();
}

public class WindowsAutomationSignals : IAutomationSignals
{
    private readonly Func<string?> _networkName;

    /// <param name="networkName">Supplied by the app, because only it can use the Windows network API.</param>
    public WindowsAutomationSignals(Func<string?> networkName)
    {
        _networkName = networkName;
    }

    public IReadOnlySet<string> GetProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try { names.Add(process.ProcessName); }
                catch (InvalidOperationException) { } // It has just closed
            }
        }
        return names;
    }

    public (int Percent, bool Discharging)? GetBattery()
    {
        if (!OperatingSystem.IsWindows() || !GetSystemPowerStatus(out var status)) return null;
        const byte noBattery = 128, unknown = 255;
        if (status.BatteryLifePercent == unknown || status.BatteryFlag == unknown || (status.BatteryFlag & noBattery) != 0) return null;
        return (Math.Min((int)status.BatteryLifePercent, 100), status.ACLineStatus == 0);
    }

    public string? GetNetworkName() => _networkName();

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
}
