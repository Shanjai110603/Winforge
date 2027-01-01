using System;
using System.Collections.Generic;
using WinForge.Core.Hardware;
using WinForge.Core.Logging;
using WinForge.Core.Network;
using WinForge.Core.Security;
using WinForge.Core.Virtualization;
using Xunit;

namespace WinForge.Core.Tests;

public class DeviceHealthAndNetworkVmTests
{
    [Fact]
    public void BatteryHealthInfo_CalculatesWearAndFormatsProperly()
    {
        var bat = new BatteryHealthInfo
        {
            HasBattery = true,
            DesignCapacityMWh = 50000,
            FullChargeCapacityMWh = 45000,
            BatteryHealthPercent = 90.0,
            WearLevelPercent = 10.0,
            Rating = HealthRating.Excellent
        };

        Assert.Equal("10.0% Wear", bat.FormattedWearLevel);
        Assert.Equal("90.0% Health", bat.FormattedHealthPercent);
        Assert.Equal(HealthRating.Excellent, bat.Rating);
    }

    [Fact]
    public void RamTopology_ReportsSlotsAndUse()
    {
        var sticks = new List<RamStickInfo>
        {
            new() { Slot = "DIMM 1", CapacityGb = 16, SpeedMhz = 5600, Manufacturer = "Crucial", MemoryType = "DDR5" },
            new() { Slot = "DIMM 2", CapacityGb = 16, SpeedMhz = 5600, Manufacturer = "Crucial", MemoryType = "DDR5" }
        };

        var topo = new RamTopologyInfo
        {
            TotalPhysicalGb = 32,
            AvailableGb = 16,
            InstalledSticks = sticks,
            TotalSlots = 4
        };

        Assert.Equal(2, topo.SlotsUsed);
        Assert.Equal("2 of 4 slots used", topo.FormattedSlots);
        Assert.Equal(50.0, topo.UsedPercent);
        Assert.Equal("16 GB DDR5 @ 5600 MHz (Crucial)", sticks[0].FormattedSummary);
    }

    [Fact]
    public void DriveSmartHealth_HealthyRating_FormatsProperly()
    {
        var drive = new DriveSmartHealthInfo
        {
            DriveIndex = 0,
            Model = "Samsung SSD 980 PRO 1TB",
            SizeGb = 1000.0,
            TemperatureCelsius = 38,
            SmartStatus = "Healthy",
            Rating = HealthRating.Good
        };

        Assert.Equal("38°C", drive.FormattedTemperature);
        Assert.Equal("Healthy", drive.SmartStatus);
        Assert.Equal(HealthRating.Good, drive.Rating);
    }

    [Fact]
    public void SecurityShieldStatus_Score_CalculatesAccurately()
    {
        var shield = new SecurityShieldStatus
        {
            OverallScorePercent = 80,
            PassedChecksCount = 4,
            TotalChecksCount = 5,
            OverallRating = HealthRating.Excellent,
            IsAntivirusActive = true,
            IsFirewallActive = true,
            IsUacOptimal = true,
            IsBitLockerActive = true,
            IsUsbAutorunDisabled = false
        };

        Assert.Equal("80% Protected", shield.ScoreBadge);
        Assert.Equal(HealthRating.Excellent, shield.OverallRating);
    }

    [Fact]
    public void SmartLogItem_Severity_MapsIconsCorrectly()
    {
        var crashLog = new SmartLogItem
        {
            Title = "Discord Crash",
            EventId = 1000,
            Category = SmartLogCategory.AppCrash,
            Severity = HealthRating.Warning
        };

        var bsodLog = new SmartLogItem
        {
            Title = "BSOD Recovery",
            EventId = 1001,
            Category = SmartLogCategory.SystemHardware,
            Severity = HealthRating.Critical
        };

        Assert.Equal("🟡", crashLog.SeverityIcon);
        Assert.Equal("App Crash", crashLog.CategoryDisplayName);

        Assert.Equal("🔴", bsodLog.SeverityIcon);
        Assert.Equal("System & Hardware", bsodLog.CategoryDisplayName);
    }

    [Fact]
    public void VirtualizationEnvironmentStatus_SummaryText_ProvidesClearStatus()
    {
        var ready = new VirtualizationEnvironmentStatus
        {
            IsWindowsSandboxEnabled = true,
            IsWslInstalled = true,
            IsHyperVEnabled = true
        };

        var sandboxOnly = new VirtualizationEnvironmentStatus
        {
            IsWindowsSandboxEnabled = true,
            IsWslInstalled = false,
            IsHyperVEnabled = false
        };

        Assert.Equal("Available: Windows Sandbox, Linux (WSL), Hyper-V.", ready.SummaryText);
        Assert.Equal("Available: Windows Sandbox.", sandboxOnly.SummaryText);
        Assert.Contains("BIOS", new VirtualizationEnvironmentStatus { IsHardwareVirtualizationEnabled = false }.SummaryText);
        Assert.DoesNotContain("BIOS", new VirtualizationEnvironmentStatus().SummaryText); // Windows did not say
    }

    [Fact]
    public void NetworkPing_LatencyRating_LabelsConnectionCorrectly()
    {
        var fastPing = new PingResultItem { Host = "1.1.1.1", LatencyMs = 15 };
        var normalPing = new PingResultItem { Host = "8.8.8.8", LatencyMs = 45 };
        var laggyPing = new PingResultItem { Host = "custom.server", LatencyMs = 180 };

        Assert.Equal("⚡ Super Fast", fastPing.LatencyRating);
        Assert.Equal("🟢 Normal / Good", normalPing.LatencyRating);
        Assert.Equal("🔴 High Latency / Laggy", laggyPing.LatencyRating);
    }
}
