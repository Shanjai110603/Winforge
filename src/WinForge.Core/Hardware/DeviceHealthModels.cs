using System;
using System.Collections.Generic;

namespace WinForge.Core.Hardware;

public enum HealthRating
{
    Excellent,
    Good,
    Degraded,
    ReplaceSoon,
    Warning,
    Critical,
    Unknown
}

public class BatteryHealthInfo
{
    public bool HasBattery { get; init; }
    public int DesignCapacityMWh { get; init; }
    public int FullChargeCapacityMWh { get; init; }
    public int CurrentCapacityMWh { get; init; }
    public double BatteryHealthPercent { get; init; }
    public double WearLevelPercent { get; init; }
    public int? CycleCount { get; init; }
    public string PowerState { get; init; } = "AC Connected";
    public bool IsCharging { get; init; }
    public string Chemistry { get; init; } = "Li-ion";
    public int? EstimatedRemainingMinutes { get; init; }
    public double? DischargeRateWatts { get; init; }
    public HealthRating Rating { get; init; } = HealthRating.Unknown;
    public string FriendlyStatus { get; init; } = "No battery detected (Desktop system).";

    public string FormattedWearLevel => $"{WearLevelPercent:F1}% Wear";
    public string FormattedHealthPercent => $"{BatteryHealthPercent:F1}% Health";
}

public class DriveSmartHealthInfo
{
    public int DriveIndex { get; init; }
    public string DeviceName { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string InterfaceType { get; init; } = "NVMe / SATA";
    public double SizeGb { get; init; }
    public string SmartStatus { get; init; } = "Healthy";
    public int? TemperatureCelsius { get; init; }
    public int? LifeRemainingPercent { get; init; }
    public int? PowerOnHours { get; init; }
    public HealthRating Rating { get; init; } = HealthRating.Good;
    public string FriendlyStatus { get; init; } = "Healthy";
    public string FormattedTemperature => TemperatureCelsius.HasValue ? $"{TemperatureCelsius.Value}°C" : "N/A";
}

public class RamStickInfo
{
    public string Slot { get; init; } = string.Empty;
    public double CapacityGb { get; init; }
    public int SpeedMhz { get; init; }
    public string Manufacturer { get; init; } = string.Empty;
    public string PartNumber { get; init; } = string.Empty;
    public string MemoryType { get; init; } = "DDR4 / DDR5";

    public string FormattedSummary => $"{CapacityGb:F0} GB {MemoryType} @ {SpeedMhz} MHz ({Manufacturer})";
}

public class RamTopologyInfo
{
    public double TotalPhysicalGb { get; init; }
    public double AvailableGb { get; init; }
    public double UsedGb => Math.Max(0, TotalPhysicalGb - AvailableGb);
    public double UsedPercent => TotalPhysicalGb > 0 ? (UsedGb / TotalPhysicalGb) * 100.0 : 0;
    public IReadOnlyList<RamStickInfo> InstalledSticks { get; init; } = Array.Empty<RamStickInfo>();
    public int SlotsUsed => InstalledSticks.Count;
    public int TotalSlots { get; init; }
    public bool IsDualChannel { get; init; }
    public string ChannelMode => IsDualChannel ? "Dual Channel" : (SlotsUsed > 2 ? "Multi Channel" : "Single Channel");
    public HealthRating Rating { get; init; } = HealthRating.Good;
    public string FriendlyStatus { get; init; } = "Normal Memory Operation";
}

public class CpuThermalInfo
{
    public string CpuName { get; init; } = string.Empty;
    public int PhysicalCores { get; init; }
    public int LogicalCores { get; init; }
    public double BaseClockGhz { get; init; }
    public double CurrentClockGhz { get; init; }
    public int? TemperatureCelsius { get; init; }
    public bool IsThrottling { get; init; }
    public HealthRating Rating { get; init; } = HealthRating.Good;
    public string FriendlyStatus { get; init; } = "Normal Temperature";
    public string FormattedTemperature => TemperatureCelsius.HasValue ? $"{TemperatureCelsius.Value}°C" : "N/A";
}

public class FullDeviceHealthReport
{
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public int OverallHealthScore { get; init; } = 100;
    public HealthRating OverallRating { get; init; } = HealthRating.Good;
    public string SummaryHeadline { get; init; } = "All hardware components are performing well.";
    public BatteryHealthInfo Battery { get; init; } = new();
    public IReadOnlyList<DriveSmartHealthInfo> Drives { get; init; } = Array.Empty<DriveSmartHealthInfo>();
    public RamTopologyInfo Ram { get; init; } = new();
    public CpuThermalInfo Cpu { get; init; } = new();
}
