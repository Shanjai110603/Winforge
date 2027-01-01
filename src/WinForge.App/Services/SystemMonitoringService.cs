using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using WinForge.Common.Models;
using WinForge.Core.Events;
using WinForge.Core.Hardware;
using WinForge.Database.Repositories;

namespace WinForge.App.Services;

public interface ISystemMonitoringService
{
    SystemMetrics CurrentMetrics { get; }
    SystemMetrics SampleMetrics();
    void Start();
    void Stop();
}

public class SystemMonitoringService : ISystemMonitoringService, IDisposable
{
    private readonly IEventBus _eventBus;
    private readonly IResourceHistoryRepository _historyRepo;
    private readonly IGpuUsageReader _gpu;
    private Timer? _timer;
    private long _lastBytesReceived;
    private long _lastBytesSent;
    private DateTime _lastNetworkSample = DateTime.UtcNow;

    // CPU calculation via GetSystemTimes
    private long _prevIdleTime;
    private long _prevKernelTime;
    private long _prevUserTime;

    private DateTime _lastStorageAlertTime = DateTime.MinValue;
    private DateTime _lastBatteryAlertTime = DateTime.MinValue;
    private DateTime _lastPruneTime = DateTime.MinValue;

    public SystemMetrics CurrentMetrics { get; private set; } = new();

    public SystemMonitoringService(IEventBus eventBus, IResourceHistoryRepository historyRepo, IGpuUsageReader gpu)
    {
        _eventBus = eventBus;
        _historyRepo = historyRepo;
        _gpu = gpu;
        InitBaseline();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long lpIdleTime, out long lpKernelTime, out long lpUserTime);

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

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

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

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    private void InitBaseline()
    {
        GetSystemTimes(out _prevIdleTime, out _prevKernelTime, out _prevUserTime);
        SampleNetwork(out _lastBytesReceived, out _lastBytesSent, out _);
        _lastNetworkSample = DateTime.UtcNow;
        CurrentMetrics = SampleMetrics();
    }

    public void Start()
    {
        // Prune stale metrics on startup in background
        Task.Run(() =>
        {
            try { _historyRepo.PruneOldSamples(TimeSpan.FromDays(7)); } catch { }
        });

        _timer = new Timer(OnTick, null, 1000, 2000); // Sample every 2 seconds
    }

    public void Stop()
    {
        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
    }

    private void OnTick(object? state)
    {
        try
        {
            var metrics = SampleMetrics();
            CurrentMetrics = metrics;

            _eventBus.Publish(new MetricsUpdatedEvent(metrics));
            _historyRepo.InsertSample(metrics);

            // Prune metrics older than 7 days every 6 hours
            if ((DateTime.UtcNow - _lastPruneTime).TotalHours >= 6)
            {
                _lastPruneTime = DateTime.UtcNow;
                Task.Run(() =>
                {
                    try { _historyRepo.PruneOldSamples(TimeSpan.FromDays(7)); } catch { }
                });
            }

            // Storage Guardian Capacity Alert (When primary disk is >= 85% full)
            if (metrics.DiskPercent >= 85.0 && (DateTime.UtcNow - _lastStorageAlertTime).TotalMinutes >= 30)
            {
                _lastStorageAlertTime = DateTime.UtcNow;
                var freeBytes = (long)((metrics.DiskTotalGb - metrics.DiskUsedGb) * 1024 * 1024 * 1024);
                _eventBus.Publish(new StorageThresholdAlertEvent("C:", metrics.DiskPercent, freeBytes));
            }

            // Low Battery Alert (When discharging and <= 20%)
            if (metrics.BatteryPercent > 0 && metrics.BatteryPercent <= 20 && !metrics.IsCharging && (DateTime.UtcNow - _lastBatteryAlertTime).TotalMinutes >= 15)
            {
                _lastBatteryAlertTime = DateTime.UtcNow;
                _eventBus.Publish(new NotificationRequestedEvent("Low Battery Warning", $"Battery is at {metrics.BatteryPercent}% (discharging). WinForge recommends switching to Battery Saver profile.", "Warning"));
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SystemMonitoringService] Error sampling: {ex.Message}");
        }
    }

    public SystemMetrics SampleMetrics()
    {
        var cpu = CalculateCpuPercent();
        var (ramUsed, ramTotal) = CalculateRamUsage();
        var (downMbps, upMbps, downBps, upBps, formattedSpeed, adapterName) = CalculateNetworkUsage();
        var (diskPct, diskUsed, diskTotal) = CalculateDiskUsage();
        var (batteryPct, isCharging) = CalculateBatteryStatus();

        return new SystemMetrics
        {
            CpuPercent = Math.Round(cpu, 1),
            RamUsedGb = Math.Round(ramUsed, 2),
            RamTotalGb = Math.Round(ramTotal, 2),
            GpuPercent = _gpu.Read() is { } gpu ? Math.Round(gpu, 1) : null,
            DiskActivePercent = Math.Round(diskPct, 1),
            DiskUsedGb = Math.Round(diskUsed, 1),
            DiskTotalGb = Math.Round(diskTotal, 1),
            NetworkDownloadMbps = Math.Round(downMbps, 2),
            NetworkUploadMbps = Math.Round(upMbps, 2),
            NetworkDownloadBytesPerSec = Math.Round(downBps, 1),
            NetworkUploadBytesPerSec = Math.Round(upBps, 1),
            NetworkSpeedFormatted = formattedSpeed,
            ActiveNetworkAdapterName = adapterName,
            BatteryPercent = batteryPct,
            IsCharging = isCharging,
            Timestamp = DateTime.UtcNow
        };
    }

    private static (int percent, bool isCharging) CalculateBatteryStatus()
    {
        try
        {
            if (GetSystemPowerStatus(out var status) && status.BatteryLifePercent != 255)
            {
                var pct = Math.Clamp((int)status.BatteryLifePercent, 0, 100);
                var isCharging = status.ACLineStatus == 1;
                return (pct, isCharging);
            }
        }
        catch { }

        return (100, true);
    }

    private double CalculateCpuPercent()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return 0;
        }

        var idleDiff = idle - _prevIdleTime;
        var kernelDiff = kernel - _prevKernelTime;
        var userDiff = user - _prevUserTime;

        _prevIdleTime = idle;
        _prevKernelTime = kernel;
        _prevUserTime = user;

        var total = kernelDiff + userDiff;
        if (total <= 0) return 0;

        var cpu = (double)(total - idleDiff) * 100.0 / total;
        return Math.Clamp(cpu, 0.0, 100.0);
    }

    private (double usedGb, double totalGb) CalculateRamUsage()
    {
        var mem = new MEMORYSTATUSEX();
        if (GlobalMemoryStatusEx(mem))
        {
            var totalGb = (double)mem.ullTotalPhys / (1024 * 1024 * 1024);
            var availGb = (double)mem.ullAvailPhys / (1024 * 1024 * 1024);
            return (totalGb - availGb, totalGb);
        }

        return (0, 0);
    }

    private (double downMbps, double upMbps, double downBps, double upBps, string formatted, string adapterName) CalculateNetworkUsage()
    {
        SampleNetwork(out var curRecv, out var curSent, out var adapterName);
        var now = DateTime.UtcNow;
        var elapsedSec = (now - _lastNetworkSample).TotalSeconds;
        _lastNetworkSample = now;

        if (elapsedSec <= 0.05)
        {
            return (0, 0, 0, 0, "0 B/s ↓  0 B/s ↑", adapterName);
        }

        // Handle counter reset or interface disconnect
        if (curRecv < _lastBytesReceived || curSent < _lastBytesSent)
        {
            _lastBytesReceived = curRecv;
            _lastBytesSent = curSent;
            return (0, 0, 0, 0, "0 B/s ↓  0 B/s ↑", adapterName);
        }

        var downDiff = curRecv - _lastBytesReceived;
        var upDiff = curSent - _lastBytesSent;

        _lastBytesReceived = curRecv;
        _lastBytesSent = curSent;

        var downBps = downDiff / elapsedSec;
        var upBps = upDiff / elapsedSec;

        var downMbps = (downDiff * 8.0) / (elapsedSec * 1_000_000.0);
        var upMbps = (upDiff * 8.0) / (elapsedSec * 1_000_000.0);

        var formatted = $"{FormatSpeed(downBps)} ↓  {FormatSpeed(upBps)} ↑";
        return (downMbps, upMbps, downBps, upBps, formatted, adapterName);
    }

    public static string FormatSpeed(double bytesPerSec)
    {
        if (bytesPerSec <= 0) return "0 B/s";
        if (bytesPerSec < 1024) return $"{bytesPerSec:F0} B/s";
        if (bytesPerSec < 1024 * 1024) return $"{bytesPerSec / 1024.0:F1} KB/s";
        if (bytesPerSec < 1024 * 1024 * 1024) return $"{bytesPerSec / (1024.0 * 1024.0):F1} MB/s";
        return $"{bytesPerSec / (1024.0 * 1024.0 * 1024.0):F2} GB/s";
    }

    private static void SampleNetwork(out long totalRecv, out long totalSent, out string primaryAdapterName)
    {
        totalRecv = 0;
        totalSent = 0;
        primaryAdapterName = "Ethernet / Wi-Fi Active";

        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces();
            var candidateNics = new List<(NetworkInterface nic, bool hasGateway, bool isPhysical)>();

            foreach (var ni in interfaces)
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var desc = ni.Description.ToLowerInvariant();
                var name = ni.Name.ToLowerInvariant();

                // Exclude virtual/pseudo adapters
                bool isVirtual = desc.Contains("virtual") || desc.Contains("hyper-v") ||
                                 desc.Contains("wsl") || desc.Contains("vmware") ||
                                 desc.Contains("virtualbox") || desc.Contains("teredo") ||
                                 desc.Contains("wi-fi direct") || name.Contains("wsl") ||
                                 name.Contains("vethernet");

                bool hasGateway = false;
                try
                {
                    var ipProps = ni.GetIPProperties();
                    hasGateway = ipProps.GatewayAddresses.Any(g =>
                        g.Address != null &&
                        !g.Address.Equals(System.Net.IPAddress.Any) &&
                        !g.Address.Equals(System.Net.IPAddress.IPv6Any) &&
                        !g.Address.ToString().StartsWith("0."));
                }
                catch { }

                candidateNics.Add((ni, hasGateway, !isVirtual));
            }

            // Prefer physical adapters with default gateways
            var chosen = candidateNics.Where(c => c.isPhysical && c.hasGateway).ToList();
            if (chosen.Count == 0)
            {
                chosen = candidateNics.Where(c => c.isPhysical).ToList();
            }
            if (chosen.Count == 0)
            {
                chosen = candidateNics;
            }

            foreach (var item in chosen)
            {
                var stats = item.nic.GetIPStatistics();
                totalRecv += stats.BytesReceived;
                totalSent += stats.BytesSent;
            }

            if (chosen.Count > 0)
            {
                var primary = chosen[0].nic;
                primaryAdapterName = primary.Name;
            }
        }
        catch
        {
            // Ignore permissions/interface reading failures
        }
    }

    private static (double percent, double usedGb, double totalGb) CalculateDiskUsage()
    {
        try
        {
            var drive = new DriveInfo("C");
            if (drive.IsReady)
            {
                var totalBytes = drive.TotalSize;
                var freeBytes = drive.AvailableFreeSpace;
                var usedBytes = totalBytes - freeBytes;
                var totalGb = (double)totalBytes / (1024.0 * 1024 * 1024);
                var usedGb = (double)usedBytes / (1024.0 * 1024 * 1024);
                var pct = totalBytes > 0 ? ((double)usedBytes / totalBytes) * 100.0 : 0.0;
                return (pct, usedGb, totalGb);
            }
        }
        catch { }

        return (0.0, 0.0, 0.0);
    }

    public void Dispose()
    {
        _timer?.Dispose();
    }
}
