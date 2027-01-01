namespace WinForge.Common.IPC;

public record BrokerRequest
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Method { get; init; } = string.Empty;
    public string? ParametersJson { get; init; }
    public DateTime SentAt { get; init; } = DateTime.UtcNow;
}

public record BrokerResponse
{
    public string Id { get; init; } = string.Empty;
    public bool Success { get; init; }
    public string? ResultJson { get; init; }
    public string? ErrorMessage { get; init; }

    /// <summary>Set on messages sent while work is still running. The final answer leaves it out.</summary>
    public string? Progress { get; init; }
    public DateTime CompletedAt { get; init; } = DateTime.UtcNow;

    public static BrokerResponse Ok(string id, string? resultJson = null) =>
        new() { Id = id, Success = true, ResultJson = resultJson };

    public static BrokerResponse Fail(string id, string errorMessage) =>
        new() { Id = id, Success = false, ErrorMessage = errorMessage };
}

public static class BrokerMethods
{
    public const string Ping = "Ping";
    public const string RunSfc = "RunSfc";
    public const string RunDism = "RunDism";
    public const string SetServiceStartup = "SetServiceStartup";
    public const string TerminateElevatedProcess = "TerminateElevatedProcess";
    public const string RestartElevatedService = "RestartElevatedService";
    public const string ScanStorage = "ScanStorage";
}

public record ServiceStartupParams(string ServiceName, string StartupType);
public record TerminateProcessParams(int ProcessId, bool Force);
public record ServiceRestartParams(string ServiceName);
public record StorageScanParams(string RootPath);

