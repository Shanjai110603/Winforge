using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WinForge.Common.IPC;
using WinForge.Core.Storage;

namespace WinForge.Broker;

public static class Program
{
    private static readonly CancellationTokenSource ShutdownCts = new();
    private static readonly Regex SafeServiceNameRegex = new(@"^[a-zA-Z0-9_\-\. ]+$", RegexOptions.Compiled);
    private static readonly Regex PipeNameRegex = new("^WinForge_Broker_[0-9a-f]{32}$", RegexOptions.Compiled);

    /// <summary>Usage: WinForge.Broker.exe --pipe NAME --client PROCESS_ID</summary>
    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 4 || args[0] != "--pipe" || args[2] != "--client" ||
            !PipeNameRegex.IsMatch(args[1]) || !int.TryParse(args[3], out var clientId))
        {
            return 1;
        }

        using var client = ClientGuard.Create(clientId);
        if (client == null) return 2; // Not started by WinForge

        // Ends with the app, or after 15 minutes without a request.
        _ = client.WaitForExitAsync(ShutdownCts.Token).ContinueWith(_ => ShutdownCts.Cancel());
        using var inactivityTimer = new Timer(_ => ShutdownCts.Cancel(), null, TimeSpan.FromMinutes(15), Timeout.InfiniteTimeSpan);

        var pipeSecurity = new PipeSecurity();
        pipeSecurity.AddAccessRule(new PipeAccessRule(client.User, PipeAccessRights.ReadWrite, AccessControlType.Allow));

        while (!ShutdownCts.IsCancellationRequested)
        {
            try
            {
                using var server = NamedPipeServerStreamAcl.Create(
                    args[1],
                    PipeDirection.InOut,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance,
                    inBufferSize: 0,
                    outBufferSize: 0,
                    pipeSecurity);

                await server.WaitForConnectionAsync(ShutdownCts.Token);
                if (!client.IsClient(server)) continue; // Any other program is disconnected unheard

                inactivityTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); // Long work is not inactivity
                try
                {
                    await ServeAsync(server);
                }
                finally
                {
                    inactivityTimer.Change(TimeSpan.FromMinutes(15), Timeout.InfiniteTimeSpan);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                // The app disconnected, for example because the user cancelled. Wait for the next request.
                await Task.Delay(100);
            }
        }
        return 0;
    }

    private static async Task ServeAsync(NamedPipeServerStream server)
    {
        using var reader = new StreamReader(server, leaveOpen: true);

        while (await reader.ReadLineAsync(ShutdownCts.Token) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;

            BrokerRequest? request = null;
            try
            {
                request = JsonSerializer.Deserialize<BrokerRequest>(line);
            }
            catch (JsonException) { }

            var response = request == null
                ? BrokerResponse.Fail("unknown", "Invalid JSON request payload.")
                : request.Method == BrokerMethods.ScanStorage
                    ? await ScanStorageAsync(request, server)
                    : await ProcessRequestAsync(request);
            await SendAsync(server, response);
        }
    }

    private static async Task SendAsync(NamedPipeServerStream server, BrokerResponse response) =>
        await server.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response) + "\n"), ShutdownCts.Token);

    private static async Task<BrokerResponse> ScanStorageAsync(BrokerRequest request, NamedPipeServerStream server)
    {
        StorageScanParams? parameters = null;
        try { parameters = JsonSerializer.Deserialize<StorageScanParams>(request.ParametersJson ?? "null"); }
        catch (JsonException) { }
        if (parameters == null || !Path.IsPathFullyQualified(parameters.RootPath) || !Directory.Exists(parameters.RootPath))
            return BrokerResponse.Fail(request.Id, "The folder to scan does not exist.");

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ShutdownCts.Token);
        var latest = $"Scanning {parameters.RootPath}";
        var scan = new StorageAnalyzer().AnalyzeDirectoryAsync(parameters.RootPath, int.MaxValue,
            new LatestOnly(p => latest = $"Scanned {p.Files:N0} files... {p.Folder}"), stop.Token);
        try
        {
            while (await Task.WhenAny(scan, Task.Delay(300)) != scan)
            {
                // Sending fails once the app has disconnected, which ends the scan too.
                await SendAsync(server, new BrokerResponse { Id = request.Id, Progress = latest });
            }
            return BrokerResponse.Ok(request.Id, (await scan).ToJson());
        }
        catch (Exception ex) when (scan.IsFaulted)
        {
            return BrokerResponse.Fail(request.Id, ex.Message);
        }
        finally
        {
            stop.Cancel();
        }
    }

    private sealed class LatestOnly(Action<(int Files, string Folder)> report) : IProgress<(int scannedFiles, string currentPath)>
    {
        public void Report((int scannedFiles, string currentPath) value) => report(value);
    }

    private static async Task<BrokerResponse> ProcessRequestAsync(BrokerRequest req)
    {
        return req.Method switch
        {
            BrokerMethods.Ping => BrokerResponse.Ok(req.Id, "Pong"),

            BrokerMethods.RunSfc => await RunCliCommandAsync(req.Id, "sfc.exe", new[] { "/scannow" }),

            BrokerMethods.RunDism => await RunCliCommandAsync(req.Id, "dism.exe", new[] { "/Online", "/Cleanup-Image", "/RestoreHealth" }),

            BrokerMethods.SetServiceStartup => await SetServiceStartupAsync(req),

            BrokerMethods.RestartElevatedService => await RestartServiceAsync(req),

            BrokerMethods.TerminateElevatedProcess => TerminateProcess(req),

            _ => BrokerResponse.Fail(req.Id, $"Unknown method: {req.Method}")
        };
    }

    private static async Task<BrokerResponse> RunCliCommandAsync(string reqId, string exe, IEnumerable<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                // Full path, so a program planted beside the broker cannot run as administrator.
                FileName = Path.Combine(Environment.SystemDirectory, exe),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            foreach (var arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using var proc = Process.Start(psi);
            if (proc == null) return BrokerResponse.Fail(reqId, $"Failed to launch {exe}.");

            var outputTask = proc.StandardOutput.ReadToEndAsync();
            var errorTask = proc.StandardError.ReadToEndAsync();

            await proc.WaitForExitAsync();

            var output = await outputTask;
            var error = await errorTask;

            if (proc.ExitCode == 0)
            {
                return BrokerResponse.Ok(reqId, JsonSerializer.Serialize(new { ExitCode = 0, Output = output }));
            }
            else
            {
                return BrokerResponse.Fail(reqId, $"Process exited with code {proc.ExitCode}: {error}\n{output}");
            }
        }
        catch (Exception ex)
        {
            return BrokerResponse.Fail(reqId, ex.Message);
        }
    }

    private static async Task<BrokerResponse> SetServiceStartupAsync(BrokerRequest req)
    {
        if (string.IsNullOrEmpty(req.ParametersJson))
        {
            return BrokerResponse.Fail(req.Id, "Missing ServiceStartupParams");
        }

        try
        {
            var p = JsonSerializer.Deserialize<ServiceStartupParams>(req.ParametersJson);
            if (p == null) return BrokerResponse.Fail(req.Id, "Invalid parameters");

            if (!SafeServiceNameRegex.IsMatch(p.ServiceName))
            {
                return BrokerResponse.Fail(req.Id, $"Invalid service name: '{p.ServiceName}'.");
            }

            var validStartups = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "auto", "demand", "disabled", "delayed-auto" };
            if (!validStartups.Contains(p.StartupType))
            {
                return BrokerResponse.Fail(req.Id, $"Invalid startup type: '{p.StartupType}'. Must be auto, demand, disabled, or delayed-auto.");
            }

            return await RunCliCommandAsync(req.Id, "sc.exe", new[] { "config", p.ServiceName, $"start={p.StartupType.ToLowerInvariant()}" });
        }
        catch (Exception ex)
        {
            return BrokerResponse.Fail(req.Id, ex.Message);
        }
    }

    private static async Task<BrokerResponse> RestartServiceAsync(BrokerRequest req)
    {
        if (string.IsNullOrEmpty(req.ParametersJson))
        {
            return BrokerResponse.Fail(req.Id, "Missing ServiceRestartParams");
        }

        try
        {
            var p = JsonSerializer.Deserialize<ServiceRestartParams>(req.ParametersJson);
            if (p == null || string.IsNullOrWhiteSpace(p.ServiceName))
            {
                return BrokerResponse.Fail(req.Id, "Invalid parameters");
            }

            if (!SafeServiceNameRegex.IsMatch(p.ServiceName))
            {
                return BrokerResponse.Fail(req.Id, $"Invalid service name: '{p.ServiceName}'.");
            }

            // Stop service (may fail if not currently running, so proceed to start)
            await RunCliCommandAsync(req.Id, "net.exe", new[] { "stop", p.ServiceName });
            return await RunCliCommandAsync(req.Id, "net.exe", new[] { "start", p.ServiceName });
        }
        catch (Exception ex)
        {
            return BrokerResponse.Fail(req.Id, ex.Message);
        }
    }

    private static readonly HashSet<string> CriticalProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "csrss", "smss", "wininit", "services", "lsass", "svchost", "winlogon", "system", "idle", "dwm", "fontdrvhost"
    };

    private static BrokerResponse TerminateProcess(BrokerRequest req)
    {
        if (string.IsNullOrEmpty(req.ParametersJson))
        {
            return BrokerResponse.Fail(req.Id, "Missing TerminateProcessParams");
        }

        try
        {
            var p = JsonSerializer.Deserialize<TerminateProcessParams>(req.ParametersJson);
            if (p == null) return BrokerResponse.Fail(req.Id, "Invalid parameters");

            using var proc = Process.GetProcessById(p.ProcessId);
            if (CriticalProcesses.Contains(proc.ProcessName))
                return BrokerResponse.Fail(req.Id, $"'{proc.ProcessName}' is needed by Windows and cannot be ended.");
            proc.Kill(entireProcessTree: true);
            return BrokerResponse.Ok(req.Id, $"Terminated elevated process {p.ProcessId}.");
        }
        catch (Exception ex)
        {
            return BrokerResponse.Fail(req.Id, ex.Message);
        }
    }
}
