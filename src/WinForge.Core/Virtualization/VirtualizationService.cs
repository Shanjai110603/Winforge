using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinForge.Common.Models;
using WinForge.Core.Storage;

namespace WinForge.Core.Virtualization;

public interface IVirtualizationService
{
    Task<VirtualizationEnvironmentStatus> GetEnvironmentStatusAsync(CancellationToken ct = default);
    Task<ActionResult> LaunchSandboxAsync(SandboxConfig? config = null, CancellationToken ct = default);
    Task<IReadOnlyList<WslDistroItem>> GetWslDistrosAsync(CancellationToken ct = default);
    Task<ActionResult> StartWslDistroAsync(string distroName, CancellationToken ct = default);
    Task<ActionResult> TerminateWslDistroAsync(string distroName, CancellationToken ct = default);
    Task<ActionResult> ShutdownAllWslAsync(CancellationToken ct = default);
    Task<IReadOnlyList<HyperVvmItem>> GetHyperVvmsAsync(CancellationToken ct = default);
    Task<ActionResult> SetHyperVvmStateAsync(string vmName, string action, CancellationToken ct = default);
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class VirtualizationService : IVirtualizationService
{
    public async Task<VirtualizationEnvironmentStatus> GetEnvironmentStatusAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            bool hasSandbox = false;
            bool hasWsl = false;
            bool hasHyperV = false;

            // Check if WindowsSandbox.exe exists in System32
            var sysPath = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var sandboxExe = Path.Combine(sysPath, "WindowsSandbox.exe");
            hasSandbox = File.Exists(sandboxExe);

            // Check if wsl.exe exists
            var wslExe = Path.Combine(sysPath, "wsl.exe");
            hasWsl = File.Exists(wslExe);

            // Check Hyper-V WMI namespace
            try
            {
                using var searcher = new ManagementObjectSearcher(@"root\virtualization\v2", "SELECT Name FROM Msvm_ComputerSystem");
                using var answer = searcher.Get();
                _ = answer.Count; // Only now Windows is really asked
                hasHyperV = true;
            }
            catch
            {
                hasHyperV = false;
            }

            return new VirtualizationEnvironmentStatus
            {
                IsWindowsSandboxEnabled = hasSandbox,
                IsWslInstalled = hasWsl,
                IsHyperVEnabled = hasHyperV,
                IsHardwareVirtualizationEnabled = ReadHardwareVirtualization()
            };
        }, ct);
    }

    private static bool? ReadHardwareVirtualization()
    {
        try
        {
            // Once Windows runs its own hypervisor, the processor no longer reports the setting.
            using var computer = new ManagementObjectSearcher("SELECT HypervisorPresent FROM Win32_ComputerSystem");
            foreach (var item in computer.Get()) if (item["HypervisorPresent"] is true) return true;
            using var processor = new ManagementObjectSearcher("SELECT VirtualizationFirmwareEnabled FROM Win32_Processor");
            foreach (var item in processor.Get()) return item["VirtualizationFirmwareEnabled"] as bool?;
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }
        return null;
    }

    public async Task<ActionResult> LaunchSandboxAsync(SandboxConfig? config = null, CancellationToken ct = default)
    {
        config ??= new SandboxConfig();

        return await Task.Run(() =>
        {
            try
            {
                var sysPath = Environment.GetFolderPath(Environment.SpecialFolder.System);
                var sandboxExe = Path.Combine(sysPath, "WindowsSandbox.exe");
                if (!File.Exists(sandboxExe))
                {
                    return ActionResult.Fail("Windows Sandbox is not enabled on this computer. You can enable it in Windows Features (Windows Pro, Enterprise, or Education required).");
                }

                // Generate .wsb XML configuration
                var sb = new StringBuilder();
                sb.AppendLine("<Configuration>");
                sb.AppendLine($"  <VGpu>{config.VGpu}</VGpu>");
                sb.AppendLine($"  <Networking>{config.Networking}</Networking>");
                sb.AppendLine($"  <MemoryInMB>{config.MemoryInMB}</MemoryInMB>");

                if (!string.IsNullOrEmpty(config.MappedHostFolder) && !Directory.Exists(config.MappedHostFolder)) return ActionResult.Fail($"The shared folder '{config.MappedHostFolder}' does not exist.");
                if (!string.IsNullOrEmpty(config.MappedHostFolder) && Directory.Exists(config.MappedHostFolder))
                {
                    sb.AppendLine("  <MappedFolders>");
                    sb.AppendLine("    <MappedFolder>");
                    sb.AppendLine($"      <HostFolder>{System.Security.SecurityElement.Escape(config.MappedHostFolder)}</HostFolder>");
                    sb.AppendLine("      <SandboxFolder>C:\\Users\\WDAGUtilityAccount\\Desktop\\SharedFolder</SandboxFolder>");
                    sb.AppendLine($"      <ReadOnly>{(config.IsReadOnlyFolder ? "true" : "false")}</ReadOnly>");
                    sb.AppendLine("    </MappedFolder>");
                    sb.AppendLine("  </MappedFolders>");
                }

                if (!string.IsNullOrEmpty(config.LogonCommand))
                {
                    sb.AppendLine("  <LogonCommand>");
                    sb.AppendLine($"    <Command>{System.Security.SecurityElement.Escape(config.LogonCommand)}</Command>");
                    sb.AppendLine("  </LogonCommand>");
                }

                sb.AppendLine("</Configuration>");

                var wsbFile = Path.Combine(Path.GetTempPath(), "WinForge_Disposable_Sandbox.wsb");
                File.WriteAllText(wsbFile, sb.ToString());

                var psi = new ProcessStartInfo
                {
                    FileName = wsbFile,
                    UseShellExecute = true
                };

                Process.Start(psi);
                return ActionResult.Ok($"Launched Windows Sandbox with {config.MemoryInMB} MB RAM. All activities inside are completely disposable.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Failed to launch Sandbox: {ex.Message}");
            }
        }, ct);
    }

    public async Task<IReadOnlyList<WslDistroItem>> GetWslDistrosAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var distros = new List<WslDistroItem>();
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "wsl.exe",
                    Arguments = "-l -v",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.Unicode
                };

                using var proc = Process.Start(psi);
                var output = proc?.StandardOutput.ReadToEnd() ?? string.Empty;
                distros.AddRange(ReadDistros(output));
            }
            catch { }

            return (IReadOnlyList<WslDistroItem>)distros;
        }, ct);
    }

    /// <summary>Reads the table of "wsl -l -v". Its headings and messages are in the language of Windows.</summary>
    public static IReadOnlyList<WslDistroItem> ReadDistros(string output)
    {
        var distros = new List<WslDistroItem>();
        foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            // Name, state and version, two or more spaces apart. Other lines are headings or messages.
            var match = System.Text.RegularExpressions.Regex.Match(line.Trim('\uFEFF'), @"^(\*?)\s*(\S.*?)\s{2,}(\S.*?)\s{2,}([12])\s*$");
            if (!match.Success) continue;
            distros.Add(new WslDistroItem
            {
                Name = match.Groups[2].Value,
                State = match.Groups[3].Value,
                Version = int.Parse(match.Groups[4].Value),
                IsDefault = match.Groups[1].Value == "*"
            });
        }
        return distros;
    }

    private static string Wsl => Path.Combine(Environment.SystemDirectory, "wsl.exe");

    public Task<ActionResult> StartWslDistroAsync(string distroName, CancellationToken ct = default) => Task.Run(() =>
    {
        try
        {
            var start = new ProcessStartInfo(Wsl) { UseShellExecute = true };
            start.ArgumentList.Add("-d");
            start.ArgumentList.Add(distroName);
            using var process = Process.Start(start);
            return ActionResult.Ok($"Opened '{distroName}' in a new window.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return ActionResult.Fail($"'{distroName}' could not be started: {ex.Message}");
        }
    }, ct);

    public Task<ActionResult> TerminateWslDistroAsync(string distroName, CancellationToken ct = default) =>
        RunWslAsync(new[] { "-t", distroName }, $"Stopped '{distroName}'.", ct);

    public Task<ActionResult> ShutdownAllWslAsync(CancellationToken ct = default) =>
        RunWslAsync(new[] { "--shutdown" }, "Stopped Linux and freed its memory.", ct);

    private static async Task<ActionResult> RunWslAsync(string[] arguments, string success, CancellationToken ct)
    {
        try
        {
            var (exitCode, _) = await new CommandRunner().RunAsync(Wsl, arguments, TimeSpan.FromSeconds(60), ct);
            return exitCode == 0 ? ActionResult.Ok(success) : ActionResult.Fail("Linux did not accept the command. It may not be installed.");
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            return ActionResult.Fail($"Linux could not be stopped: {ex.Message}");
        }
    }

    public async Task<IReadOnlyList<HyperVvmItem>> GetHyperVvmsAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var list = new List<HyperVvmItem>();
            try
            {
                using var searcher = new ManagementObjectSearcher(@"root\virtualization\v2", "SELECT * FROM Msvm_ComputerSystem WHERE Caption = 'Virtual Machine'");
                foreach (var obj in searcher.Get())
                {
                    var id = obj["Name"]?.ToString() ?? Guid.NewGuid().ToString();
                    var name = obj["ElementName"]?.ToString() ?? "Virtual Machine";
                    int enabledState = obj["EnabledState"] != null && int.TryParse(obj["EnabledState"].ToString(), out var es) ? es : 3;

                    // EnabledState: 2 = Enabled/Running, 3 = Disabled/Off, 32768 = Paused, 32769 = Suspended
                    string state = enabledState switch
                    {
                        2 => "Running",
                        3 => "Off",
                        32768 => "Paused",
                        32769 => "Saved",
                        _ => "Unknown"
                    };

                    list.Add(new HyperVvmItem
                    {
                        Id = id,
                        Name = name,
                        State = state,
                        Uptime = state == "Running" && ulong.TryParse(obj["OnTimeInMilliseconds"]?.ToString(), out var on)
                            ? $"On for {TimeSpan.FromMilliseconds(on):d\\.hh\\:mm}" : string.Empty
                    });
                }
            }
            catch { }

            return (IReadOnlyList<HyperVvmItem>)list;
        }, ct);
    }

    public async Task<ActionResult> SetHyperVvmStateAsync(string vmName, string action, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                var name = vmName.Replace("'", "''").Replace("\"", string.Empty);
                string psCommand = action.ToLowerInvariant() switch
                {
                    "start" => $"Start-VM -Name '{name}'",
                    "stop" => $"Stop-VM -Name '{name}' -Force",
                    "save" => $"Save-VM -Name '{name}'",
                    _ => throw new ArgumentException($"Unsupported VM action: {action}")
                };

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -NonInteractive -Command \"{psCommand} -ErrorAction Stop\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true
                };

                using var proc = Process.Start(psi);
                proc?.WaitForExit(60000);

                if (proc is { HasExited: false }) return ActionResult.Fail($"'{vmName}' did not answer in time.");
                if (proc?.ExitCode == 0)
                {
                    return ActionResult.Ok($"Executed {action} on VM '{vmName}'.");
                }

                var err = proc?.StandardError.ReadToEnd();
                return ActionResult.Fail($"Hyper-V action failed: {err}");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"VM error: {ex.Message}");
            }
        }, ct);
    }
}
