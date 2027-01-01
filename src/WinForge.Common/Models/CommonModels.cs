using WinForge.Common.Enums;

namespace WinForge.Common.Models;

/// <summary>
/// Result returned after executing any WinForge standardized action.
/// </summary>
public record ActionResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
    public int AffectedCount { get; init; }
    public bool IsUndoable { get; init; }
    public string? UndoPayloadJson { get; init; }
    public DateTime ExecutedAt { get; init; } = DateTime.UtcNow;

    public static ActionResult Ok(string message, int affectedCount = 0, bool isUndoable = false, string? undoPayload = null) =>
        new() { Success = true, Message = message, AffectedCount = affectedCount, IsUndoable = isUndoable, UndoPayloadJson = undoPayload };

    public static ActionResult Fail(string errorMessage) =>
        new() { Success = false, Message = errorMessage, ErrorMessage = errorMessage };
}

/// <summary>
/// Preview presented to the user before executing any potentially destructive action.
/// Follows WinForge Rule: Detect -> Analyze -> Explain -> Preview -> User Selection -> Execute.
/// </summary>
public record ActionPreview
{
    public string Title { get; init; } = string.Empty;
    public string Explanation { get; init; } = string.Empty;
    public ActionRisk Risk { get; init; } = ActionRisk.Safe;
    public bool IsReversible { get; init; } = true;
    public IReadOnlyList<string> AffectedItems { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public long PotentialSpaceFreedBytes { get; init; }
}

/// <summary>
/// Audit log entry for tracking every change made in WinForge.
/// </summary>
public record AuditEntry
{
    public long Id { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public string ModuleId { get; init; } = string.Empty;
    public string ActionId { get; init; } = string.Empty;
    public string Target { get; init; } = string.Empty;
    public string DetailsJson { get; init; } = "{}";
    public ActionRisk RiskLevel { get; init; }
    public bool IsUndoable { get; init; }
    public string? UndoDataJson { get; init; }
    public string Status { get; init; } = "Success";

    public string FormattedTimestamp => Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
    public string ShortTime => Timestamp.ToString("HH:mm:ss");
}

/// <summary>
/// Snapshot of live system metrics.
/// </summary>
public record SystemMetrics
{
    public double CpuPercent { get; init; }
    public double RamUsedGb { get; init; }
    public double RamTotalGb { get; init; }
    public double RamPercent => RamTotalGb > 0 ? (RamUsedGb / RamTotalGb) * 100 : 0;
    /// <summary>Null if this PC does not report it.</summary>
    public double? GpuPercent { get; init; }
    public double DiskActivePercent { get; init; }
    public double DiskUsedGb { get; init; }
    public double DiskTotalGb { get; init; }
    public double DiskPercent => DiskTotalGb > 0 ? (DiskUsedGb / DiskTotalGb) * 100 : 0;
    public double NetworkDownloadMbps { get; init; }
    public double NetworkUploadMbps { get; init; }
    public double NetworkDownloadBytesPerSec { get; init; }
    public double NetworkUploadBytesPerSec { get; init; }
    public string NetworkSpeedFormatted { get; init; } = "0 B/s ↓  0 B/s ↑";
    public string ActiveNetworkAdapterName { get; init; } = "Wi-Fi / Ethernet";
    public int BatteryPercent { get; init; } = 100;
    public bool IsCharging { get; init; } = true;
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Smart recommendation that explains WHY an action is suggested.
/// </summary>
public record RecommendedAction
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = string.Empty;
    public string WhyExplanation { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public ActionRisk Risk { get; init; } = ActionRisk.Safe;
    public string ActionCommand { get; init; } = string.Empty;
    public string ActionButtonText { get; init; } = "Review";
    public long PotentialSavingBytes { get; init; }
}
