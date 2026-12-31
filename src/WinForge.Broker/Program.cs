using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using WinForge.Common.IPC;

namespace WinForge.Broker;

public static class Program
{
    private const string PipeName = "WinForge_PrivilegedBroker";
    private static readonly CancellationTokenSource ShutdownCts = new();
    private static readonly Regex SafeServiceNameRegex = new(@"^[a-zA-Z0-9_\-\. ]+$", RegexOptions.Compiled);

    public static async Task Main(string[] args)
    {
        // Mutex to ensure single instance
        using var mutex = new Mutex(true, @"Global\WinForge_Broker_Mutex", out bool createdNew);
        if (!createdNew)
        {
            return; // Another instance is already running
        }

        // Auto-terminate after 15 minutes of inactivity
        using var inactivityTimer = new Timer(_ => ShutdownCts.Cancel(), null, TimeSpan.FromMinutes(15), Timeout.InfiniteTimeSpan);

        while (!ShutdownCts.IsCancellationRequested)
        {
            try
            {
                var pipeSecurity = new PipeSecurity();
                var currentUser = WindowsIdentity.GetCurrent().User;
                if (currentUser != null)
                {
                    pipeSecurity.AddAccessRule(new PipeAccessRule(currentUser, PipeAccessRights.ReadWrite, AccessControlType.Allow));
                }
                pipeSecurity.AddAccessRule(new PipeAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    PipeAccessRights.ReadWrite, AccessControlType.Allow));

                using var server = NamedPipeServerStreamAcl.Create(
                    PipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    inBufferSize: 0,
                    outBufferSize: 0,
                    pipeSecurity);

                await server.WaitForConnectionAsync(ShutdownCts.Token);

                // Reset inactivity timer on each connection
                inactivityTimer.Change(TimeSpan.FromMinutes(15), Timeout.InfiniteTimeSpan);

                using var reader = new StreamReader(server);
                using var writer = new StreamWriter(server) { AutoFlush = true };

                string? line;
                while ((line = await reader.ReadLineAsync()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    BrokerRequest? request = null;
                    try
                    {
                        request = JsonSerializer.Deserialize<BrokerRequest>(line);
                    }
                    catch { }

                    if (request == null)
                    {
                        var fail = BrokerResponse.Fail("unknown", "Invalid JSON request payload.");
                        await writer.WriteLineAsync(JsonSerializer.Serialize(fail));
                        continue;
                    }

                    var response = await ProcessRequestAsync(request);
                    await writer.WriteLineAsync(JsonSerializer.Serialize(response));
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Wait briefly before re-creating pipe server
                await Task.Delay(500);
            }
        }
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
                FileName = exe,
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
            proc.Kill(entireProcessTree: true);
            return BrokerResponse.Ok(req.Id, $"Terminated elevated process {p.ProcessId}.");
        }
        catch (Exception ex)
        {
            return BrokerResponse.Fail(req.Id, ex.Message);
        }
    }
}
