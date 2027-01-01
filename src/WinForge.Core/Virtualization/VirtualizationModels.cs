using System;
using System.Collections.Generic;

namespace WinForge.Core.Virtualization;

public class SandboxConfig
{
    public string VGpu { get; set; } = "Enable";
    public string Networking { get; set; } = "Default";
    public int MemoryInMB { get; set; } = 4096;
    public string? MappedHostFolder { get; set; }
    public bool IsReadOnlyFolder { get; set; } = true;
    public string? LogonCommand { get; set; }
}

public class WslDistroItem
{
    public string Name { get; init; } = string.Empty;
    public string State { get; init; } = "Stopped";
    public int Version { get; init; } = 2;
    public bool IsDefault { get; init; }

    public bool IsRunning => State.Equals("Running", StringComparison.OrdinalIgnoreCase);
    public string StatusBadge => IsRunning ? "🟢 Running" : $"⚪ {State}";
}

public class HyperVvmItem
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string State { get; init; } = "Off";
    public string Uptime { get; init; } = string.Empty;

    public bool IsRunning => State.Equals("Running", StringComparison.OrdinalIgnoreCase);
    public string StateBadge => IsRunning ? "🟢 Running" : $"⚪ {State}";
}

public class VirtualizationEnvironmentStatus
{
    public bool IsWindowsSandboxEnabled { get; init; }
    public bool IsWslInstalled { get; init; }
    public bool IsHyperVEnabled { get; init; }
    /// <summary>Null if Windows does not say.</summary>
    public bool? IsHardwareVirtualizationEnabled { get; init; }

    public string SummaryText
    {
        get
        {
            var ready = new List<string>();
            if (IsWindowsSandboxEnabled) ready.Add("Windows Sandbox");
            if (IsWslInstalled) ready.Add("Linux (WSL)");
            if (IsHyperVEnabled) ready.Add("Hyper-V");
            if (ready.Count > 0) return $"Available: {string.Join(", ", ready)}.";
            return IsHardwareVirtualizationEnabled == false
                ? "Nothing is available. Virtualization is turned off in the BIOS of this PC."
                : "Nothing is available. Sandbox and Hyper-V can be turned on in Windows Features. They need Windows Pro.";
        }
    }
}
