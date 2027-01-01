using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace WinForge.Core.Hardware;

public interface IDeviceHealthService
{
    Task<BatteryHealthInfo> GetBatteryHealthAsync(CancellationToken ct = default);
    Task<IReadOnlyList<DriveSmartHealthInfo>> GetDrivesHealthAsync(CancellationToken ct = default);
    Task<RamTopologyInfo> GetRamTopologyAsync(CancellationToken ct = default);
    Task<CpuThermalInfo> GetCpuThermalsAsync(CancellationToken ct = default);
    Task<string> GenerateBatteryReportAsync(CancellationToken ct = default);
    Task<FullDeviceHealthReport> GetFullHealthReportAsync(CancellationToken ct = default);
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class DeviceHealthService : IDeviceHealthService
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MEMORYSTATUSEX
    {
        public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    public async Task<BatteryHealthInfo> GetBatteryHealthAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                int designCapacity = 0;
                int fullCapacity = 0;
                int currentCapacity = 0;
                string chemistry = "Unknown";
                string powerState = "AC Connected";
                bool isCharging = false;
                int? cycleCount = null;
                int? remainingMinutes = null;
                bool hasBattery = false;

                // 1. Check Win32_Battery
                using (var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_Battery"))
                {
                    foreach (var obj in searcher.Get())
                    {
                        hasBattery = true;
                        chemistry = obj["Chemistry"]?.ToString() switch
                        {
                            "3" => "Lead acid",
                            "4" => "NiCd",
                            "5" => "NiMH",
                            "6" => "Li-ion",
                            "7" => "Zinc-air",
                            "8" => "Li-polymer",
                            _ => "Unknown"
                        };

                        if (obj["EstimatedRunTime"] != null && int.TryParse(obj["EstimatedRunTime"].ToString(), out var mins) && mins < 71582)
                        {
                            remainingMinutes = mins;
                        }

                        if (obj["BatteryStatus"] != null && ushort.TryParse(obj["BatteryStatus"].ToString(), out var status))
                        {
                            // Status: 1 = Discharging, 2 = On AC power, 3 = Fully Charged, 4 = Low, 5 = Critical, 6 = Charging, 7 = Charging and High, 8 = Charging and Low, 9 = Undefined, 10 = Partially Charged
                            if (status is 6 or 7 or 8)
                            {
                                isCharging = true;
                                powerState = "Charging";
                            }
                            else if (status is 3)
                            {
                                powerState = "Fully Charged (AC Connected)";
                            }
                            else if (status is 1 or 4 or 5)
                            {
                                powerState = "Discharging";
                            }
                        }

                        if (obj["DesignCapacity"] != null && int.TryParse(obj["DesignCapacity"].ToString(), out var dc) && dc > 0)
                        {
                            designCapacity = dc;
                        }

                        if (obj["FullChargeCapacity"] != null && int.TryParse(obj["FullChargeCapacity"].ToString(), out var fc) && fc > 0)
                        {
                            fullCapacity = fc;
                        }
                    }
                }

                if (!hasBattery)
                {
                    return new BatteryHealthInfo
                    {
                        HasBattery = false,
                        Rating = HealthRating.Unknown,
                        FriendlyStatus = "Desktop PC — running on direct AC power (no battery installed)."
                    };
                }

                // 2. Query root\wmi for high-accuracy BatteryStaticData and BatteryFullChargedCapacity
                try
                {
                    using var staticSearcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM BatteryStaticData");
                    foreach (var obj in staticSearcher.Get())
                    {
                        if (obj["DesignedCapacity"] != null && int.TryParse(obj["DesignedCapacity"].ToString(), out var des) && des > 0)
                        {
                            designCapacity = des;
                        }
                    }

                    using var fullSearcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM BatteryFullChargedCapacity");
                    foreach (var obj in fullSearcher.Get())
                    {
                        if (obj["FullChargedCapacity"] != null && int.TryParse(obj["FullChargedCapacity"].ToString(), out var fcc) && fcc > 0)
                        {
                            fullCapacity = fcc;
                        }
                    }

                    using var statusSearcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM BatteryStatus");
                    foreach (var obj in statusSearcher.Get())
                    {
                        if (obj["RemainingCapacity"] != null && int.TryParse(obj["RemainingCapacity"].ToString(), out var rem) && rem > 0)
                        {
                            currentCapacity = rem;
                        }
                        if (obj["Charging"] != null && bool.TryParse(obj["Charging"].ToString(), out var chg))
                        {
                            isCharging = chg;
                            if (isCharging) powerState = "Charging";
                        }
                    }

                    using var cycleSearcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM BatteryCycleCount");
                    foreach (var obj in cycleSearcher.Get())
                    {
                        if (obj["CycleCount"] != null && int.TryParse(obj["CycleCount"].ToString(), out var cc) && cc > 0)
                        {
                            cycleCount = cc;
                        }
                    }
                }
                catch
                {
                    // WMI root\wmi might not be supported on all OEM firmware; fallback values remain
                }

                // Calculate wear and health
                double healthPct = 0;
                double wearPct = 0.0;
                HealthRating rating = HealthRating.Unknown;
                string friendlyDesc;

                if (designCapacity > 0 && fullCapacity > 0)
                {
                    healthPct = Math.Clamp(((double)fullCapacity / designCapacity) * 100.0, 0, 100.0);
                    wearPct = Math.Max(0, 100.0 - healthPct);

                    if (healthPct >= 90.0)
                    {
                        rating = HealthRating.Excellent;
                        friendlyDesc = $"🟢 Battery is in excellent condition ({healthPct:F1}% capacity remaining). Minimal wear.";
                    }
                    else if (healthPct >= 75.0)
                    {
                        rating = HealthRating.Good;
                        friendlyDesc = $"🟢 Battery is in good health ({healthPct:F1}% capacity). Normal wear for daily usage.";
                    }
                    else if (healthPct >= 55.0)
                    {
                        rating = HealthRating.Degraded;
                        friendlyDesc = $"🟡 Battery shows noticeable wear ({wearPct:F1}% wear level). Expected runtime is reduced.";
                    }
                    else
                    {
                        rating = HealthRating.ReplaceSoon;
                        friendlyDesc = $"🔴 Battery has degraded significantly ({wearPct:F1}% wear level). Consider replacing soon.";
                    }
                }
                else
                {
                    friendlyDesc = "This battery does not report its capacity, so its wear is unknown.";
                }

                return new BatteryHealthInfo
                {
                    HasBattery = true,
                    DesignCapacityMWh = designCapacity,
                    FullChargeCapacityMWh = fullCapacity,
                    CurrentCapacityMWh = currentCapacity,
                    BatteryHealthPercent = healthPct,
                    WearLevelPercent = wearPct,
                    CycleCount = cycleCount,
                    PowerState = powerState,
                    IsCharging = isCharging,
                    Chemistry = chemistry,
                    EstimatedRemainingMinutes = remainingMinutes,
                    Rating = rating,
                    FriendlyStatus = friendlyDesc
                };
            }
            catch (Exception ex)
            {
                return new BatteryHealthInfo
                {
                    HasBattery = false,
                    Rating = HealthRating.Unknown,
                    FriendlyStatus = $"Unable to read battery metrics: {ex.Message}"
                };
            }
        }, ct);
    }

    public async Task<IReadOnlyList<DriveSmartHealthInfo>> GetDrivesHealthAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var results = new List<DriveSmartHealthInfo>();

            try
            {
                // What the drive itself predicts. Windows lists it by hardware id.
                var predictions = new List<(string Instance, bool WillFail)>();
                try
                {
                    using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus");
                    foreach (var obj in searcher.Get())
                    {
                        if (obj["PredictFailure"] is bool willFail) predictions.Add((obj["InstanceName"]?.ToString() ?? string.Empty, willFail));
                    }
                }
                catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException) { } // Needs administrator rights, and many NVMe drives do not have it

                // What Windows thinks of each drive, by drive number.
                var windowsHealth = new Dictionary<string, int>();
                try
                {
                    using var searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, HealthStatus FROM MSFT_PhysicalDisk");
                    foreach (var obj in searcher.Get())
                    {
                        if (obj["DeviceId"]?.ToString() is { } id && obj["HealthStatus"] != null) windowsHealth[id] = Convert.ToInt32(obj["HealthStatus"]);
                    }
                }
                catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException) { }

                using var driveSearcher = new ManagementObjectSearcher("SELECT * FROM Win32_DiskDrive");
                foreach (var obj in driveSearcher.Get())
                {
                    var index = Convert.ToInt32(obj["Index"] ?? results.Count);
                    var hardwareId = obj["PNPDeviceID"]?.ToString();
                    bool? willFail = null;
                    foreach (var prediction in predictions)
                    {
                        if (!string.IsNullOrEmpty(hardwareId) && prediction.Instance.StartsWith(hardwareId, StringComparison.OrdinalIgnoreCase)) willFail = prediction.WillFail;
                    }

                    var (status, rating, friendly) = RateDrive(
                        obj["Status"]?.ToString(),
                        windowsHealth.TryGetValue(index.ToString(), out var health) ? health : null,
                        willFail);

                    results.Add(new DriveSmartHealthInfo
                    {
                        DriveIndex = index,
                        DeviceName = obj["DeviceID"]?.ToString() ?? string.Empty,
                        Model = obj["Model"]?.ToString()?.Trim() ?? $"Disk #{index}",
                        InterfaceType = obj["InterfaceType"]?.ToString() ?? "Unknown",
                        SizeGb = ulong.TryParse(obj["Size"]?.ToString(), out var bytes) ? Math.Round(bytes / (1024.0 * 1024 * 1024), 1) : 0,
                        SmartStatus = status,
                        Rating = rating,
                        FriendlyStatus = friendly
                    });
                }
            }
            catch (Exception ex)
            {
                results.Add(new DriveSmartHealthInfo
                {
                    DriveIndex = 0,
                    Model = "System Drive",
                    SmartStatus = "Unknown",
                    Rating = HealthRating.Unknown,
                    FriendlyStatus = $"Diagnostic query: {ex.Message}"
                });
            }

            return (IReadOnlyList<DriveSmartHealthInfo>)results;
        }, ct);
    }

    /// <summary>Only says "Healthy" if Windows or the drive said so.</summary>
    /// <param name="basicStatus">Win32_DiskDrive.Status</param>
    /// <param name="windowsHealth">MSFT_PhysicalDisk.HealthStatus: 0 healthy, 1 warning, 2 unhealthy</param>
    /// <param name="willFail">The drive's own failure prediction</param>
    public static (string Status, HealthRating Rating, string Explanation) RateDrive(string? basicStatus, int? windowsHealth, bool? willFail)
    {
        if (willFail == true || windowsHealth == 2 || string.Equals(basicStatus, "Pred Fail", StringComparison.OrdinalIgnoreCase))
            return ("Failing", HealthRating.Critical, "🔴 This drive may fail soon. Back up your files now.");
        if (windowsHealth == 1)
            return ("Warning", HealthRating.Warning, "🟡 Windows reports a problem with this drive. Back up your files.");
        if (windowsHealth == 0 || willFail == false)
            return ("Healthy", HealthRating.Good, "🟢 Windows reports no problems with this drive.");
        return ("Unknown", HealthRating.Unknown, "Windows does not report the health of this drive.");
    }

    public async Task<RamTopologyInfo> GetRamTopologyAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var sticks = new List<RamStickInfo>();
            double totalPhysGb = 0;
            double availPhysGb = 0;

            // 1. Get exact memory figures via GlobalMemoryStatusEx
            var memStatus = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(memStatus))
            {
                totalPhysGb = Math.Round((double)memStatus.ullTotalPhys / (1024 * 1024 * 1024), 2);
                availPhysGb = Math.Round((double)memStatus.ullAvailPhys / (1024 * 1024 * 1024), 2);
            }

            // 2. Query Win32_PhysicalMemory for physical sticks
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_PhysicalMemory");
                int stickIdx = 1;
                foreach (var obj in searcher.Get())
                {
                    var slot = obj["DeviceLocator"]?.ToString() ?? obj["BankLabel"]?.ToString() ?? $"DIMM {stickIdx}";
                    var mfg = obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown maker";
                    var part = obj["PartNumber"]?.ToString()?.Trim() ?? string.Empty;
                    double capGb = 0;
                    int speed = 0;

                    if (obj["Capacity"] != null && ulong.TryParse(obj["Capacity"].ToString(), out var bytes))
                    {
                        capGb = Math.Round((double)bytes / (1024 * 1024 * 1024), 1);
                    }

                    if (obj["Speed"] != null && int.TryParse(obj["Speed"].ToString(), out var spd))
                    {
                        speed = spd;
                    }

                    string memType = "Unknown type";
                    if (obj["SMBIOSMemoryType"] != null && int.TryParse(obj["SMBIOSMemoryType"].ToString(), out var smbiosType))
                    {
                        memType = smbiosType switch
                        {
                            24 => "DDR3",
                            26 => "DDR4",
                            27 => "LPDDR",
                            28 => "LPDDR2",
                            29 => "LPDDR3",
                            30 => "LPDDR4",
                            34 => "DDR5",
                            35 => "LPDDR5",
                            _ => "Unknown type"
                        };
                    }

                    sticks.Add(new RamStickInfo
                    {
                        Slot = slot,
                        CapacityGb = capGb,
                        SpeedMhz = speed,
                        Manufacturer = mfg,
                        PartNumber = part,
                        MemoryType = memType
                    });
                    stickIdx++;
                }
            }
            catch { }

            int totalSlots = 0;
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray");
                foreach (var obj in searcher.Get()) totalSlots += Convert.ToInt32(obj["MemoryDevices"] ?? 0);
            }
            catch { }

            return new RamTopologyInfo
            {
                TotalPhysicalGb = totalPhysGb,
                AvailableGb = availPhysGb,
                InstalledSticks = sticks,
                TotalSlots = totalSlots,
                Rating = HealthRating.Unknown,
                FriendlyStatus = sticks.Count == 0 ? "This PC does not report its memory modules." : $"{sticks.Count} memory module(s) installed."
            };
        }, ct);
    }

    public async Task<CpuThermalInfo> GetCpuThermalsAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            string cpuName = "Unknown processor";
            int physCores = 0;
            int logCores = Environment.ProcessorCount;
            double baseGhz = 0;
            double curGhz = 0;
            int? tempC = null;
            bool isThrottling = false;

            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_Processor");
                foreach (var obj in searcher.Get())
                {
                    cpuName = obj["Name"]?.ToString()?.Trim() ?? cpuName;
                    if (obj["NumberOfCores"] != null && int.TryParse(obj["NumberOfCores"].ToString(), out var c))
                        physCores = c;
                    if (obj["NumberOfLogicalProcessors"] != null && int.TryParse(obj["NumberOfLogicalProcessors"].ToString(), out var lc))
                        logCores = lc;
                    if (obj["MaxClockSpeed"] != null && double.TryParse(obj["MaxClockSpeed"].ToString(), out var mcs))
                        baseGhz = Math.Round(mcs / 1000.0, 2);
                    if (obj["CurrentClockSpeed"] != null && double.TryParse(obj["CurrentClockSpeed"].ToString(), out var ccs))
                        curGhz = Math.Round(ccs / 1000.0, 2);
                }
            }
            catch { }

            // Attempt ACPI thermal zone query
            try
            {
                using var thermalSearcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM MSAcpi_ThermalZoneTemperature");
                foreach (var obj in thermalSearcher.Get())
                {
                    if (obj["CurrentTemperature"] != null && double.TryParse(obj["CurrentTemperature"].ToString(), out var kelvinTenths))
                    {
                        var celsius = (int)Math.Round((kelvinTenths / 10.0) - 273.15);
                        if (celsius is > 10 and < 120)
                        {
                            tempC = celsius;
                        }
                    }
                }
            }
            catch { }

            HealthRating rating = HealthRating.Unknown;
            string status = "This PC does not report its temperature.";

            if (tempC.HasValue)
            {
                if (tempC.Value >= 90)
                {
                    rating = HealthRating.Critical;
                    isThrottling = true;
                    status = $"🔴 CPU is running very hot ({tempC.Value}°C). Cooling fans should be checked.";
                }
                else if (tempC.Value >= 78)
                {
                    rating = HealthRating.Warning;
                    status = $"🟡 CPU is warm ({tempC.Value}°C).";
                }
                else
                {
                    rating = HealthRating.Good;
                    status = $"🟢 CPU temperature is normal ({tempC.Value}°C).";
                }
            }

            return new CpuThermalInfo
            {
                CpuName = cpuName,
                PhysicalCores = physCores,
                LogicalCores = logCores,
                BaseClockGhz = baseGhz,
                CurrentClockGhz = curGhz > 0 ? curGhz : baseGhz,
                TemperatureCelsius = tempC,
                IsThrottling = isThrottling,
                Rating = rating,
                FriendlyStatus = status
            };
        }, ct);
    }

    public async Task<string> GenerateBatteryReportAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var tempPath = Path.Combine(Path.GetTempPath(), "WinForge_Battery_Report.html");

            var psi = new ProcessStartInfo
            {
                FileName = "powercfg.exe",
                Arguments = $"/batteryreport /output \"{tempPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            proc?.WaitForExit(10000);

            if (File.Exists(tempPath))
            {
                return tempPath;
            }

            throw new InvalidOperationException("Failed to generate Windows battery report. The device may not have a battery.");
        }, ct);
    }

    public async Task<FullDeviceHealthReport> GetFullHealthReportAsync(CancellationToken ct = default)
    {
        var batteryTask = GetBatteryHealthAsync(ct);
        var drivesTask = GetDrivesHealthAsync(ct);
        var ramTask = GetRamTopologyAsync(ct);
        var cpuTask = GetCpuThermalsAsync(ct);

        await Task.WhenAll(batteryTask, drivesTask, ramTask, cpuTask);

        var battery = await batteryTask;
        var drives = await drivesTask;
        var ram = await ramTask;
        var cpu = await cpuTask;

        int score = 100;
        if (battery.HasBattery && battery.Rating == HealthRating.Degraded) score -= 15;
        if (battery.HasBattery && battery.Rating == HealthRating.ReplaceSoon) score -= 30;
        if (drives.Any(d => d.Rating == HealthRating.Critical)) score -= 40;
        if (cpu.Rating == HealthRating.Critical) score -= 20;

        HealthRating overallRating = score switch
        {
            >= 85 => HealthRating.Excellent,
            >= 70 => HealthRating.Good,
            >= 50 => HealthRating.Degraded,
            _ => HealthRating.Critical
        };

        string headline = overallRating switch
        {
            HealthRating.Excellent => "🟢 No hardware problems were reported.",
            HealthRating.Good => "🟢 Hardware is operating normally with minor expected wear.",
            HealthRating.Degraded => "🟡 Hardware shows signs of wear or elevated load.",
            _ => "🔴 Critical hardware condition detected! Immediate attention recommended."
        };

        return new FullDeviceHealthReport
        {
            Timestamp = DateTime.UtcNow,
            OverallHealthScore = Math.Clamp(score, 0, 100),
            OverallRating = overallRating,
            SummaryHeadline = headline,
            Battery = battery,
            Drives = drives,
            Ram = ram,
            Cpu = cpu
        };
    }
}
