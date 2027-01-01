using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using WinForge.Common.Enums;
using WinForge.Common.IPC;
using WinForge.Common.Models;
using WinForge.Core.IPC;

namespace WinForge.Core.Processes;

public class ProcessInfoItem
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public double CpuPercent { get; set; }
    public long WorkingSetBytes { get; init; }
    public long PrivateMemoryBytes { get; init; }
    public int ThreadCount { get; init; }
    public int HandleCount { get; init; }
    public DateTime? StartTime { get; init; }
    public string ExecutablePath { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Company { get; init; } = string.Empty;
    public bool IsSystemProcess { get; init; }
    public bool IsResponding { get; init; } = true;
    public ProcessPriorityClass Priority { get; init; } = ProcessPriorityClass.Normal;

    public string FormattedWorkingSet => FormatBytes(WorkingSetBytes);
    public string FormattedCpu => $"{CpuPercent:F1}%";

    private static string FormatBytes(long bytes)
    {
        string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
        int counter = 0;
        decimal number = bytes;
        while (Math.Round(number / 1024) >= 1)
        {
            number /= 1024;
            counter++;
        }
        return $"{number:n1} {suffixes[counter]}";
    }
}

public interface IProcessManager
{
    Task<IReadOnlyList<ProcessInfoItem>> GetProcessesAsync(CancellationToken cancellationToken = default);
    Task<ActionResult> TerminateProcessAsync(int processId, bool force = false);
    Task<ActionResult> SuspendProcessAsync(int processId);
    Task<ActionResult> ResumeProcessAsync(int processId);
    Task<ActionResult> SetPriorityAsync(int processId, ProcessPriorityClass priority);
    IReadOnlyList<ProcessInfoItem> GetResourceHogs(IReadOnlyList<ProcessInfoItem> processes, double cpuThresholdPercent = 15.0, long ramThresholdBytes = 1073741824);
}

public class ProcessManager : IProcessManager
{
    private readonly IBrokerClient? _brokerClient;

    public ProcessManager(IBrokerClient? brokerClient = null)
    {
        _brokerClient = brokerClient;
    }

    private static readonly HashSet<string> CriticalSystemProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "csrss", "smss", "wininit", "services", "lsass", "svchost", "winlogon",
        "system", "idle", "dwm", "fontdrvhost", "sihost", "explorer"
    };

    private readonly Dictionary<int, (TimeSpan totalCpu, DateTime sampleTime)> _cpuSnapshotCache = new();
    private readonly object _lock = new();

    [DllImport("ntdll.dll", SetLastError = true)]
    private static extern int NtSuspendProcess(IntPtr processHandle);

    [DllImport("ntdll.dll", SetLastError = true)]
    private static extern int NtResumeProcess(IntPtr processHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    private const uint PROCESS_SUSPEND_RESUME = 0x0800;

    public async Task<IReadOnlyList<ProcessInfoItem>> GetProcessesAsync(CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var result = new List<ProcessInfoItem>();

            // Processor use is a difference between two looks. The first time there is nothing to compare with.
            bool isFirstLook;
            lock (_lock) isFirstLook = _cpuSnapshotCache.Count == 0;
            if (isFirstLook)
            {
                foreach (var process in Process.GetProcesses())
                {
                    using (process)
                    {
                        try { lock (_lock) _cpuSnapshotCache[process.Id] = (process.TotalProcessorTime, DateTime.UtcNow); }
                        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
                    }
                }
                cancellationToken.WaitHandle.WaitOne(500);
            }

            int processorCount = Environment.ProcessorCount;

            var runningProcesses = Process.GetProcesses();

            foreach (var proc in runningProcesses)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    int pid = proc.Id;
                    string name = proc.ProcessName;
                    bool isSystem = CriticalSystemProcesses.Contains(name);

                    double cpuPercent = 0.0;
                    try
                    {
                        var totalCpu = proc.TotalProcessorTime;
                        var now = DateTime.UtcNow;
                        lock (_lock)
                        {
                            if (_cpuSnapshotCache.TryGetValue(pid, out var prev))
                            {
                                var timeDeltaMs = (now - prev.sampleTime).TotalMilliseconds;
                                var cpuDeltaMs = (totalCpu - prev.totalCpu).TotalMilliseconds;

                                if (timeDeltaMs > 100)
                                {
                                    cpuPercent = (cpuDeltaMs / (timeDeltaMs * processorCount)) * 100.0;
                                    cpuPercent = Math.Clamp(cpuPercent, 0.0, 100.0);
                                }
                            }
                            _cpuSnapshotCache[pid] = (totalCpu, now);
                        }
                    }
                    catch
                    {
                        // Some system processes do not allow querying CPU time
                    }

                    long workingSet = 0;
                    long privateMemory = 0;
                    int threads = 0;
                    int handles = 0;
                    DateTime? startTime = null;
                    string exePath = string.Empty;
                    string description = string.Empty;
                    string company = string.Empty;
                    bool isResponding = true;
                    ProcessPriorityClass priority = ProcessPriorityClass.Normal;

                    try { workingSet = proc.WorkingSet64; } catch { }
                    try { privateMemory = proc.PrivateMemorySize64; } catch { }
                    try { threads = proc.Threads.Count; } catch { }
                    try { handles = proc.HandleCount; } catch { }
                    try { startTime = proc.StartTime; } catch { }
                    try { isResponding = proc.Responding; } catch { }
                    try { priority = proc.PriorityClass; } catch { }

                    try
                    {
                        exePath = proc.MainModule?.FileName ?? string.Empty;
                        if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                        {
                            var vi = FileVersionInfo.GetVersionInfo(exePath);
                            description = vi.FileDescription ?? string.Empty;
                            company = vi.CompanyName ?? string.Empty;
                        }
                    }
                    catch
                    {
                        // Access denied on elevated modules
                    }

                    result.Add(new ProcessInfoItem
                    {
                        Id = pid,
                        Name = name,
                        CpuPercent = Math.Round(cpuPercent, 1),
                        WorkingSetBytes = workingSet,
                        PrivateMemoryBytes = privateMemory,
                        ThreadCount = threads,
                        HandleCount = handles,
                        StartTime = startTime,
                        ExecutablePath = exePath,
                        Description = description,
                        Company = company,
                        IsSystemProcess = isSystem,
                        IsResponding = isResponding,
                        Priority = priority
                    });
                }
                catch
                {
                    // Process exited during enumeration
                }
                finally
                {
                    proc.Dispose();
                }
            }

            // Cleanup dead PIDs from cache
            lock (_lock)
            {
                var activePids = new HashSet<int>(result.Select(p => p.Id));
                var stalePids = _cpuSnapshotCache.Keys.Where(k => !activePids.Contains(k)).ToList();
                foreach (var stale in stalePids) _cpuSnapshotCache.Remove(stale);
            }

            return (IReadOnlyList<ProcessInfoItem>)result.OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.WorkingSetBytes).ToList();
        }, cancellationToken);
    }

    public async Task<ActionResult> TerminateProcessAsync(int processId, bool force = false)
    {
        try
        {
            using var proc = Process.GetProcessById(processId);
            var name = proc.ProcessName;

            if (CriticalSystemProcesses.Contains(name) && !force)
            {
                return ActionResult.Fail($"Refusing to terminate critical Windows system process '{name}' (PID {processId}) to prevent system crash.");
            }

            try
            {
                proc.Kill(entireProcessTree: true);
                return ActionResult.Ok($"Successfully terminated process '{name}' (PID {processId}) and its process tree.", affectedCount: 1);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                if (_brokerClient != null)
                {
                    bool brokerAvailable = await _brokerClient.EnsureBrokerRunningAsync();
                    if (brokerAvailable)
                    {
                        var reqParam = JsonSerializer.Serialize(new TerminateProcessParams(processId, force));
                        var resp = await _brokerClient.SendRequestAsync(BrokerMethods.TerminateElevatedProcess, reqParam);
                        if (resp.Success)
                        {
                            return ActionResult.Ok($"Successfully terminated elevated process '{name}' (PID {processId}) via Privileged Broker.", affectedCount: 1);
                        }
                        return ActionResult.Fail($"Broker termination failed: {resp.ErrorMessage}");
                    }
                }
                return ActionResult.Fail($"Failed to terminate process {processId}: Access denied (Elevation required).");
            }
        }
        catch (ArgumentException)
        {
            return ActionResult.Fail($"Process with PID {processId} is no longer running.");
        }
        catch (Exception ex)
        {
            return ActionResult.Fail($"Failed to terminate process {processId}: {ex.Message}");
        }
    }

    public async Task<ActionResult> SuspendProcessAsync(int processId)
    {
        return await Task.Run(() =>
        {
            try
            {
                using var proc = Process.GetProcessById(processId);
                var name = proc.ProcessName;

                if (CriticalSystemProcesses.Contains(name))
                {
                    return ActionResult.Fail($"Cannot suspend critical Windows system process '{name}'.");
                }

                var hProcess = OpenProcess(PROCESS_SUSPEND_RESUME, false, processId);
                if (hProcess == IntPtr.Zero)
                {
                    return ActionResult.Fail($"Could not obtain handle to suspend process {processId}. Elevation may be required.");
                }

                try
                {
                    int status = NtSuspendProcess(hProcess);
                    if (status != 0)
                    {
                        return ActionResult.Fail($"NtSuspendProcess returned error code 0x{status:X8}.");
                    }
                    return ActionResult.Ok($"Suspended process '{name}' (PID {processId}).", affectedCount: 1);
                }
                finally
                {
                    CloseHandle(hProcess);
                }
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Failed to suspend process {processId}: {ex.Message}");
            }
        });
    }

    public async Task<ActionResult> ResumeProcessAsync(int processId)
    {
        return await Task.Run(() =>
        {
            try
            {
                using var proc = Process.GetProcessById(processId);
                var name = proc.ProcessName;

                var hProcess = OpenProcess(PROCESS_SUSPEND_RESUME, false, processId);
                if (hProcess == IntPtr.Zero)
                {
                    return ActionResult.Fail($"Could not obtain handle to resume process {processId}. Elevation may be required.");
                }

                try
                {
                    int status = NtResumeProcess(hProcess);
                    if (status != 0)
                    {
                        return ActionResult.Fail($"NtResumeProcess returned error code 0x{status:X8}.");
                    }
                    return ActionResult.Ok($"Resumed process '{name}' (PID {processId}).", affectedCount: 1);
                }
                finally
                {
                    CloseHandle(hProcess);
                }
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Failed to resume process {processId}: {ex.Message}");
            }
        });
    }

    public async Task<ActionResult> SetPriorityAsync(int processId, ProcessPriorityClass priority)
    {
        return await Task.Run(() =>
        {
            try
            {
                using var proc = Process.GetProcessById(processId);
                proc.PriorityClass = priority;
                return ActionResult.Ok($"Set process '{proc.ProcessName}' (PID {processId}) priority to {priority}.", affectedCount: 1);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Failed to adjust priority for PID {processId}: {ex.Message}");
            }
        });
    }

    public IReadOnlyList<ProcessInfoItem> GetResourceHogs(IReadOnlyList<ProcessInfoItem> processes, double cpuThresholdPercent = 15.0, long ramThresholdBytes = 1073741824)
    {
        return processes
            .Where(p => !p.IsSystemProcess && (p.CpuPercent >= cpuThresholdPercent || p.WorkingSetBytes >= ramThresholdBytes))
            .ToList();
    }
}
