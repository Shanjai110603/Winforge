using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WinForge.Broker;

/// <summary>
/// Ties the broker to the one WinForge process that started it. Everything the broker does runs as
/// administrator, so no other program may talk to it.
/// </summary>
internal sealed class ClientGuard : IDisposable
{
    private const string ClientFileName = "WinForge.App.exe";
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint Synchronize = 0x00100000;
    private const uint TokenQuery = 0x0008;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder path, ref uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    // Held open for the broker's lifetime, so Windows cannot give the same id to another process.
    private readonly SafeProcessHandle _handle;
    private readonly int _processId;

    public SecurityIdentifier User { get; }

    private ClientGuard(SafeProcessHandle handle, int processId, SecurityIdentifier user)
    {
        _handle = handle;
        _processId = processId;
        User = user;
    }

    /// <summary>Returns null unless the process is the WinForge app installed beside this broker.</summary>
    public static ClientGuard? Create(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation | Synchronize, false, processId);
        if (handle.IsInvalid || !IsWinForge(handle) || !OpenProcessToken(handle, TokenQuery, out var token))
        {
            handle.Dispose();
            return null;
        }

        using (token)
        using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
        {
            if (identity.User is { } user) return new ClientGuard(handle, processId, user);
        }
        handle.Dispose();
        return null;
    }

    public bool IsClient(NamedPipeServerStream pipe) =>
        GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var id) && id == (uint)_processId;

    public async Task WaitForExitAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var process = Process.GetProcessById(_processId);
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // Already gone
        }
    }

    private static bool IsWinForge(SafeProcessHandle process)
    {
        var buffer = new StringBuilder(32768);
        var length = (uint)buffer.Capacity;
        if (!QueryFullProcessImageNameW(process, 0, buffer, ref length)) return false;
        var path = buffer.ToString();
#if DEBUG
        // In a development build the two programs are in different output folders.
        return Path.GetFileName(path).Equals(ClientFileName, StringComparison.OrdinalIgnoreCase);
#else
        var expected = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ClientFileName));
        return Path.GetFullPath(path).Equals(expected, StringComparison.OrdinalIgnoreCase);
#endif
    }

    public void Dispose() => _handle.Dispose();
}
