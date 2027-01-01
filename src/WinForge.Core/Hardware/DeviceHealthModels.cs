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

    /// <summary>False if the battery does not report its capacity, so wear cannot be worked out.</summary>
    public bool IsHealthKnown => DesignCapacityMWh > 0 && FullChargeCapacityMWh > 0;

    public string FormattedWearLevel => IsHealthKnown ? $"{WearLevelPercent:F1}% Wear" : "Wear not reported";
    public string FormattedHealthPercent => IsHealthKnown ? $"{BatteryHealthPercent:F1}% Health" : "Health not reported";
}

public class DriveSmartHealthInfo
{
    public int DriveIndex { get; init; }
    public string DeviceName { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string InterfaceType { get; init; } = "NVMe / SATA";
    public double SizeGb { get; init; }
    public string SmartStatus { get; init; } = "Unknown";
    public int? TemperatureCelsius { get; init; }
    public int? LifeRemainingPercent { get; init; }
    public int? PowerOnHours { get; init; }
    public HealthRating Rating { get; init; } = HealthRating.Unknown;
    public string FriendlyStatus { get; init; } = "Windows does not report the health of this drive.";
    public string FormattedTemperature => TemperatureCelsius.HasValue ? $"{TemperatureCelsius.Value}°C" : "N/A";
}

public class RamStickInfo
{
    public string Slot { get; init; } = string.Empty;
    public double CapacityGb { get; init; }
    public int SpeedMhz { get; init; }
    public string Manufacturer { get; init; } = string.Empty;
    public string PartNumber { get; init; } = string.Empty;
    public string MemoryType { get; init; } = "Unknown type";

    public string FormattedSummary => $"{CapacityGb:F0} GB {MemoryType}{(SpeedMhz > 0 ? $" @ {SpeedMhz} MHz" : string.Empty)} ({Manufacturer})";
}

public class RamTopologyInfo
{
    public double TotalPhysicalGb { get; init; }
    public double AvailableGb { get; init; }
    public double UsedGb => Math.Max(0, TotalPhysicalGb - AvailableGb);
    public double UsedPercent => TotalPhysicalGb > 0 ? (UsedGb / TotalPhysicalGb) * 100.0 : 0;
    public IReadOnlyList<RamStickInfo> InstalledSticks { get; init; } = Array.Empty<RamStickInfo>();
    public int SlotsUsed => InstalledSticks.Count;
    /// <summary>0 if the PC does not report it.</summary>
    public int TotalSlots { get; init; }
    public string FormattedSlots => SlotsUsed == 0 ? "modules not reported"
        : TotalSlots >= SlotsUsed ? $"{SlotsUsed} of {TotalSlots} slots used" : $"{SlotsUsed} module(s) installed";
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
    public HealthRating Rating { get; init; } = HealthRating.Unknown;
    public string FriendlyStatus { get; init; } = "This PC does not report its temperature.";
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
