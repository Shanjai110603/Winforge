using System;
using System.Collections.Generic;
using WinForge.Core.Hardware;

namespace WinForge.Core.Security;

public class SecurityShieldStatus
{
    public int OverallScorePercent { get; init; }
    public HealthRating OverallRating { get; init; } = HealthRating.Unknown;
    public string Headline { get; init; } = "Checking...";
    public bool IsAntivirusActive { get; init; }
    public string AntivirusName { get; init; } = string.Empty;
    public string AntivirusStatusMessage { get; init; } = string.Empty;
    public bool IsAntivirusUpToDate { get; init; }
    public bool IsFirewallActive { get; init; }
    public string FirewallStatusMessage { get; init; } = string.Empty;
    public bool IsUacOptimal { get; init; }
    public string UacStatusMessage { get; init; } = string.Empty;
    public bool IsBitLockerActive { get; init; }
    public string BitLockerStatusMessage { get; init; } = string.Empty;
    public bool IsUsbAutorunDisabled { get; init; }
    public string UsbStatusMessage { get; init; } = string.Empty;
    public int PassedChecksCount { get; init; }

    /// <summary>Checks Windows would answer. The others do not count towards the score.</summary>
    public int TotalChecksCount { get; init; } = 5;

    public string ScoreBadge => $"{OverallScorePercent}% Protected";
}

public class SuspiciousProcessItem
{
    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public bool IsRunningFromTemp { get; init; }
    public bool IsRunningFromAppData { get; init; }
    public bool IsUnsignedOrSuspicious { get; init; }
    public string Reason { get; init; } = string.Empty;
    public HealthRating RiskRating { get; init; } = HealthRating.Warning;
}

public class SecurityAuditReport
{
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public SecurityShieldStatus Shield { get; init; } = new();
    public IReadOnlyList<SuspiciousProcessItem> FlaggedProcesses { get; init; } = Array.Empty<SuspiciousProcessItem>();
    public IReadOnlyList<string> RecommendedActions { get; init; } = Array.Empty<string>();
}
