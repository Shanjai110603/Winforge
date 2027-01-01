using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WinForge.Common.IPC;

namespace WinForge.Core.IPC;

public interface IBrokerClient
{
    Task<bool> IsBrokerRunningAsync();
    Task<bool> EnsureBrokerRunningAsync();

    /// <summary>Cancelling closes the connection, which also stops the work in the broker.</summary>
    Task<BrokerResponse> SendRequestAsync(string method, string? parametersJson = null, CancellationToken cancellationToken = default, IProgress<string>? progress = null);
}

public class BrokerClient : IBrokerClient
{
    private const int DefaultTimeoutMs = 15000;

    // Each app run uses its own pipe and its own broker, which accepts only this process.
    private readonly string _pipeName = $"WinForge_Broker_{Guid.NewGuid():N}";
    private readonly SemaphoreSlim _starting = new(1, 1);
    private int _brokerProcessId;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    public async Task<bool> IsBrokerRunningAsync()
    {
        try
        {
            using var client = await ConnectAsync(300, CancellationToken.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task<NamedPipeClientStream> ConnectAsync(int timeoutMs, CancellationToken cancellationToken)
    {
        if (_brokerProcessId == 0) throw new IOException("The privileged broker is not running.");

        var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await client.ConnectAsync(timeoutMs, cancellationToken);
            // Another program could have created a pipe with this name.
            if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out var id) || id != (uint)_brokerProcessId)
                throw new IOException("The privileged broker could not be verified.");
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public async Task<bool> EnsureBrokerRunningAsync()
    {
        await _starting.WaitAsync();
        try
        {
            if (await IsBrokerRunningAsync()) return true;

            var brokerPath = Path.Combine(AppContext.BaseDirectory, "WinForge.Broker.exe");
#if DEBUG
            if (!File.Exists(brokerPath))
                brokerPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\WinForge.Broker\bin\Debug\net8.0-windows10.0.26100.0\WinForge.Broker.exe"));
#endif
            if (!File.Exists(brokerPath)) return false;

            using var broker = Process.Start(new ProcessStartInfo(brokerPath, $"--pipe {_pipeName} --client {Environment.ProcessId}")
            {
                UseShellExecute = true,
                Verb = "runas" // Windows asks the user for permission
            });
            if (broker == null) return false;
            _brokerProcessId = broker.Id;

            for (int i = 0; i < 20; i++)
            {
                await Task.Delay(500);
                if (await IsBrokerRunningAsync()) return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false; // The user declined, or it could not start
        }
        finally
        {
            _starting.Release();
        }
    }

    public async Task<BrokerResponse> SendRequestAsync(
        string method, string? parametersJson = null, CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        var request = new BrokerRequest { Method = method, ParametersJson = parametersJson };

        try
        {
            using var client = await ConnectAsync(DefaultTimeoutMs, cancellationToken);
            using var reader = new StreamReader(client, leaveOpen: true);
            await client.WriteAsync(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request) + "\n"), cancellationToken);

            while (true)
            {
                var line = await reader.ReadLineAsync(cancellationToken);
                if (string.IsNullOrEmpty(line)) return BrokerResponse.Fail(request.Id, "The privileged broker closed the connection.");

                var response = JsonSerializer.Deserialize<BrokerResponse>(line);
                if (response == null) return BrokerResponse.Fail(request.Id, "The privileged broker sent an unreadable answer.");
                if (response.Progress == null) return response;
                progress?.Report(response.Progress);
            }
        }
        catch (TimeoutException)
        {
            return BrokerResponse.Fail(request.Id, "Connection to Privileged Broker timed out.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return BrokerResponse.Fail(request.Id, $"Broker IPC Error: {ex.Message}");
        }
    }
}
