using WinForge.Common.Enums;
using WinForge.Common.Models;

namespace WinForge.Core.Events;

public record MetricsUpdatedEvent(SystemMetrics Metrics) : IEvent
{
    public DateTime Timestamp { get; } = DateTime.UtcNow;
}

public record ProcessStateChangedEvent(int ProcessId, string ProcessName, string Action) : IEvent
{
    public DateTime Timestamp { get; } = DateTime.UtcNow;
}

public record DeviceConnectedEvent(string DeviceId, string DeviceName, string DeviceType) : IEvent
{
    public DateTime Timestamp { get; } = DateTime.UtcNow;
}

public record DeviceDisconnectedEvent(string DeviceId, string DeviceName) : IEvent
{
    public DateTime Timestamp { get; } = DateTime.UtcNow;
}

public record ProfileActivatedEvent(string ProfileId, ProfileType ProfileType, string ProfileName) : IEvent
{
    public DateTime Timestamp { get; } = DateTime.UtcNow;
}

public record StorageThresholdAlertEvent(string DriveLetter, double UsedPercent, long FreeSpaceBytes) : IEvent
{
    public DateTime Timestamp { get; } = DateTime.UtcNow;
}

public record AuditLoggedEvent(AuditEntry Entry) : IEvent
{
    public DateTime Timestamp { get; } = DateTime.UtcNow;
}

public record OperationProgressEvent(string OperationId, string Title, double ProgressPercentage, string StatusMessage) : IEvent
{
    public DateTime Timestamp { get; } = DateTime.UtcNow;
}

public record NotificationRequestedEvent(string Title, string Message, string Severity = "Info", string? Tag = null) : IEvent
{
    public DateTime Timestamp { get; } = DateTime.UtcNow;
}

