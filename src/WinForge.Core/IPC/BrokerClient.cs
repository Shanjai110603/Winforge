using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using WinForge.Common.IPC;

namespace WinForge.Core.IPC;

public interface IBrokerClient
{
    Task<bool> IsBrokerRunningAsync();
    Task<bool> EnsureBrokerRunningAsync();
    Task<BrokerResponse> SendRequestAsync(string method, string? parametersJson = null, CancellationToken cancellationToken = default);
}

public class BrokerClient : IBrokerClient
{
    private const string PipeName = "WinForge_PrivilegedBroker";
    private const int DefaultTimeoutMs = 15000;

    public async Task<bool> IsBrokerRunningAsync()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
            await client.ConnectAsync(300);
            return client.IsConnected;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> EnsureBrokerRunningAsync()
    {
        if (await IsBrokerRunningAsync()) return true;

        try
        {
            // Find broker executable in app base directory or parallel bin directory
            var baseDir = AppContext.BaseDirectory;
            var brokerPath = Path.Combine(baseDir, "WinForge.Broker.exe");

            if (!File.Exists(brokerPath))
            {
                // Fallback for dev debug directories
                var devPath = Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\WinForge.Broker\bin\Debug\net8.0-windows10.0.26100.0\WinForge.Broker.exe"));
                if (File.Exists(devPath)) brokerPath = devPath;
            }

            if (!File.Exists(brokerPath)) return false;

            var psi = new ProcessStartInfo
            {
                FileName = brokerPath,
                UseShellExecute = true,
                Verb = "runas" // Request UAC elevation
            };

            Process.Start(psi);

            // Wait up to 5 seconds for pipe server to come online
            for (int i = 0; i < 10; i++)
            {
                await Task.Delay(500);
                if (await IsBrokerRunningAsync()) return true;
            }

            return false;
        }
        catch
        {
            return false; // User cancelled UAC prompt or failed
        }
    }

    public async Task<BrokerResponse> SendRequestAsync(string method, string? parametersJson = null, CancellationToken cancellationToken = default)
    {
        var request = new BrokerRequest
        {
            Method = method,
            ParametersJson = parametersJson
        };

        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
            await client.ConnectAsync(DefaultTimeoutMs, cancellationToken);

            using var writer = new StreamWriter(client) { AutoFlush = true };
            using var reader = new StreamReader(client);

            var reqJson = JsonSerializer.Serialize(request);
            await writer.WriteLineAsync(reqJson);

            var respJson = await reader.ReadLineAsync();
            if (string.IsNullOrEmpty(respJson))
            {
                return BrokerResponse.Fail(request.Id, "Received empty response from Privileged Broker.");
            }

            var response = JsonSerializer.Deserialize<BrokerResponse>(respJson);
            return response ?? BrokerResponse.Fail(request.Id, "Failed to deserialize broker response.");
        }
        catch (TimeoutException)
        {
            return BrokerResponse.Fail(request.Id, "Connection to Privileged Broker timed out.");
        }
        catch (Exception ex)
        {
            return BrokerResponse.Fail(request.Id, $"Broker IPC Error: {ex.Message}");
        }
    }
}
