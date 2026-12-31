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
    public string StatusBadge => IsRunning ? "🟢 Running" : "⚪ Stopped";
}

public class HyperVvmItem
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string State { get; init; } = "Off";
    public int CpuUsagePercent { get; init; }
    public long MemoryAssignedMb { get; init; }
    public string Uptime { get; init; } = "00:00:00";
    public string Status { get; init; } = "Operating normally";

    public bool IsRunning => State.Equals("Running", StringComparison.OrdinalIgnoreCase);
    public string StateBadge => IsRunning ? "🟢 Running" : "⚪ Off";
}

public class VirtualizationEnvironmentStatus
{
    public bool IsWindowsSandboxEnabled { get; init; }
    public bool IsWslInstalled { get; init; }
    public bool IsHyperVEnabled { get; init; }
    public bool IsHardwareVirtualizationEnabled { get; init; } = true;

    public string SummaryText => (IsWindowsSandboxEnabled, IsWslInstalled, IsHyperVEnabled) switch
    {
        (true, true, true) => "🟢 Full Virtualization Suite Ready (Sandbox, WSL, Hyper-V active)",
        (true, _, _) => "🟢 Windows Sandbox is ready to use",
        (_, true, _) => "🟢 WSL Linux Subsystem is ready to use",
        _ => "ℹ️ Sandbox / Hyper-V features available for activation"
    };
}
