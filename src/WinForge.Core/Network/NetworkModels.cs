using System;
using System.Collections.Generic;
using WinForge.Common.Models;

namespace WinForge.Core.Network;

public enum DnsPreset
{
    CloudflarePrivacy,  // 1.1.1.1, 1.0.0.1
    CloudflareFamily,   // 1.1.1.3, 1.0.0.3 (malware + adult content blocked)
    GooglePublic,       // 8.8.8.8, 8.8.4.4
    Quad9Security,      // 9.9.9.9, 149.112.112.112 (malware blocked)
    AutomaticDhcp       // Dynamic from router
}

public class SocketConnectionItem
{
    public string LocalAddress { get; init; } = string.Empty;
    public int LocalPort { get; init; }
    public string RemoteAddress { get; init; } = string.Empty;
    public int RemotePort { get; init; }
    public string State { get; init; } = string.Empty;
    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = string.Empty;

    public string LocalEndpoint => $"{LocalAddress}:{LocalPort}";
    public string RemoteEndpoint => RemotePort > 0 ? $"{RemoteAddress}:{RemotePort}" : "*:*";
    public bool IsActive => State == "Established";
}

public class PingResultItem
{
    public string Host { get; init; } = string.Empty;
    public long LatencyMs { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public string FormattedTime => Timestamp.ToString("HH:mm:ss");

    public string LatencyRating => LatencyMs switch
    {
        < 0 => "Unreachable",
        <= 30 => "⚡ Super Fast",
        <= 80 => "🟢 Normal / Good",
        <= 150 => "🟡 Moderate",
        _ => "🔴 High Latency / Laggy"
    };
}

public class DnsLookupResultItem
{
    public string Host { get; init; } = string.Empty;
    public IReadOnlyList<string> Addresses { get; init; } = Array.Empty<string>();
    public long ElapsedMs { get; init; }
    public string FormattedAddresses => string.Join(", ", Addresses);
}

public class NetworkAdapterDetails
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Status { get; init; } = "Connected";
    public string IpAddress { get; init; } = "0.0.0.0";
    public string SubnetMask { get; init; } = "255.255.255.0";
    public string Gateway { get; init; } = "None";
    public IReadOnlyList<string> DnsServers { get; init; } = Array.Empty<string>();
    public string MacAddress { get; init; } = string.Empty;
    public long SpeedMbps { get; init; }
    public bool IsDhcpEnabled { get; init; }
    public bool IsActive { get; init; }
    public string Type { get; init; } = "Ethernet";

    public string FormattedDns => DnsServers.Count > 0 ? string.Join(", ", DnsServers) : "Automatic (DHCP)";
    public string FormattedSpeed => SpeedMbps >= 1000 ? $"{SpeedMbps / 1000.0:F1} Gbps" : $"{SpeedMbps} Mbps";
}

public class SavedWifiProfile
{
    public string ProfileName { get; init; } = string.Empty;
    public string Authentication { get; init; } = "WPA2-Personal";
    public bool HasKey { get; init; } = true;
    public string? RevealedPassword { get; set; }
}

public class AppBandwidthItem
{
    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public long DownloadBytesPerSec { get; init; }
    public long UploadBytesPerSec { get; init; }
    public int ActiveSocketCount { get; init; }
    public double PercentageOfTotal { get; set; }

    public string FormattedDownload => FormatSpeed(DownloadBytesPerSec);
    public string FormattedUpload => FormatSpeed(UploadBytesPerSec);

    private static string FormatSpeed(long bytesPerSec)
    {
        if (bytesPerSec < 1024) return $"{bytesPerSec} B/s";
        if (bytesPerSec < 1024 * 1024) return $"{bytesPerSec / 1024.0:F1} KB/s";
        return $"{bytesPerSec / (1024.0 * 1024.0):F1} MB/s";
    }
}

public class NetworkDoctorResult
{
    public bool Success { get; init; }
    public IReadOnlyList<string> StepsCompleted { get; init; } = Array.Empty<string>();
    public long LatencyMs { get; init; }
    public string DiagnosticSummary { get; init; } = string.Empty;
    public string FriendlyAdvice { get; init; } = string.Empty;
}

public class PortScanResultItem
{
    public int Port { get; init; }
    public string ServiceName { get; init; } = string.Empty;
    public bool IsOpen { get; init; }
    public string Description { get; init; } = string.Empty;
}
