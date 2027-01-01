using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using WinForge.Common.Models;
using WinForge.Core.Hardware;
using WinForge.Core.Storage;

namespace WinForge.Core.Security;

public interface ISecurityMonitorService
{
    Task<SecurityShieldStatus> GetSecurityShieldStatusAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SuspiciousProcessItem>> ScanSuspiciousProcessesAsync(CancellationToken ct = default);
    Task<ActionResult> HardenSecuritySettingsAsync(CancellationToken ct = default);
    Task<SecurityAuditReport> GetFullSecurityAuditAsync(CancellationToken ct = default);
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class SecurityMonitorService : ISecurityMonitorService
{
    private const string UacKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
    private const string AutorunKey = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";

    private readonly ICommandRunner _commands;

    public SecurityMonitorService(ICommandRunner? commands = null)
    {
        _commands = commands ?? new CommandRunner();
    }

    public async Task<SecurityShieldStatus> GetSecurityShieldStatusAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var antivirus = ReadAntivirus();
            var firewall = ReadFirewall();
            var uac = ReadUac();
            var bitLocker = ReadBitLocker();
            var usb = ReadUsbAutorun();

            var checks = new[] { antivirus.IsOn, firewall.IsOn, uac.IsOn, bitLocker.IsOn, usb.IsOn }.Where(c => c != null).ToList();
            int passed = checks.Count(c => c == true);
            int score = checks.Count == 0 ? 0 : (int)Math.Round(100.0 * passed / checks.Count);
            bool coreIsOn = antivirus.IsOn == true && firewall.IsOn == true;

            var (rating, headline) = checks.Count == 0
                ? (HealthRating.Unknown, "Windows did not answer any of the security checks.")
                : antivirus.IsOn == false || firewall.IsOn == false
                    ? (HealthRating.Critical, "🔴 Your antivirus or firewall is off.")
                    : passed == checks.Count
                        ? (HealthRating.Excellent, "🟢 Every check passed.")
                        : coreIsOn
                            ? (HealthRating.Good, "🟢 Antivirus and firewall are on. Some other protection is off.")
                            : (HealthRating.Warning, "🟡 Some protection is off or could not be checked.");

            return new SecurityShieldStatus
            {
                OverallScorePercent = score,
                OverallRating = rating,
                Headline = headline,
                IsAntivirusActive = antivirus.IsOn == true,
                AntivirusName = antivirus.Name,
                AntivirusStatusMessage = antivirus.Message,
                IsAntivirusUpToDate = antivirus.IsUpToDate == true,
                IsFirewallActive = firewall.IsOn == true,
                FirewallStatusMessage = firewall.Message,
                IsUacOptimal = uac.IsOn == true,
                UacStatusMessage = uac.Message,
                IsBitLockerActive = bitLocker.IsOn == true,
                BitLockerStatusMessage = bitLocker.Message,
                IsUsbAutorunDisabled = usb.IsOn == true,
                UsbStatusMessage = usb.Message,
                PassedChecksCount = passed,
                TotalChecksCount = checks.Count
            };
        }, ct);
    }

    /// <summary>
    /// The state antivirus programs report to Windows, as 0xTTSSDD: what kind it is, whether
    /// scanning is on (1x) and whether its virus definitions are old (1x).
    /// </summary>
    public static (bool IsOn, bool IsUpToDate) ReadProductState(uint state) => ((state & 0xF000) == 0x1000, (state & 0x00F0) == 0);

    private static (bool? IsOn, string Name, bool? IsUpToDate, string Message) ReadAntivirus()
    {
        try
        {
            var products = new List<(string Name, bool IsOn, bool IsUpToDate)>();
            using var searcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct");
            foreach (var obj in searcher.Get())
            {
                if (!uint.TryParse(obj["productState"]?.ToString(), out var state)) continue;
                var (isOn, isUpToDate) = ReadProductState(state);
                products.Add((obj["displayName"]?.ToString() ?? "Antivirus", isOn, isUpToDate));
            }

            if (products.Count > 0)
            {
                // Defender stays listed, switched off, next to another antivirus.
                var best = products.OrderByDescending(p => p.IsOn).ThenByDescending(p => p.IsUpToDate).First();
                return (best.IsOn, best.Name, best.IsUpToDate, !best.IsOn ? "Real-time scanning is off."
                    : best.IsUpToDate ? "Real-time scanning is on and up to date."
                    : "Real-time scanning is on, but its virus definitions are old.");
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException) { } // Windows Server has no Security Center

        var defender = Process.GetProcessesByName("MsMpEng");
        foreach (var process in defender) process.Dispose();
        return defender.Length > 0
            ? (true, "Microsoft Defender", null, "Running. Windows does not report more.")
            : (null, "Unknown", null, "Windows does not report an antivirus.");
    }

    private static (bool? IsOn, string Message) ReadFirewall()
    {
        // Another firewall program takes over from the one in Windows.
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM FirewallProduct");
            foreach (var obj in searcher.Get())
            {
                if (uint.TryParse(obj["productState"]?.ToString(), out var state) && ReadProductState(state).IsOn) return (true, $"{obj["displayName"]} is on.");
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException) { }

        var off = new List<string>();
        foreach (var (key, name) in new[] { ("DomainProfile", "work"), ("StandardProfile", "private"), ("PublicProfile", "public") })
        {
            // A policy from an administrator wins over the normal setting.
            var value = ReadNumber(Registry.LocalMachine, $@"SOFTWARE\Policies\Microsoft\WindowsFirewall\{key}", "EnableFirewall")
                ?? ReadNumber(Registry.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\{key}", "EnableFirewall");
            if (value == null) return (null, "The firewall could not be checked.");
            if (value == 0) off.Add(name);
        }
        return off.Count == 0 ? (true, "On for all networks.") : (false, $"Off for {string.Join(" and ", off)} networks.");
    }

    private static (bool? IsOn, string Message) ReadUac()
    {
        var isOn = ReadNumber(Registry.LocalMachine, UacKey, "EnableLUA");
        if (isOn == null) return (null, "Could not be checked.");
        if (isOn == 0) return (false, "Off. Programs can change Windows without asking.");
        return ReadNumber(Registry.LocalMachine, UacKey, "ConsentPromptBehaviorAdmin") switch
        {
            0 => (false, "On, but it never asks."),
            1 or 2 => (true, "On, and it always asks."),
            _ => (true, "On. It asks when a program wants to change Windows.")
        };
    }

    private static (bool? IsOn, string Message) ReadBitLocker()
    {
        // The usual BitLocker query is for administrators only. Explorer's own property is not.
        int? protection = null;
        var thread = new Thread(() =>
        {
            try
            {
                var type = Type.GetTypeFromProgID("Shell.Application");
                if (type == null) return;
                dynamic shell = Activator.CreateInstance(type)!;
                var drive = Path.GetPathRoot(Environment.SystemDirectory)!;
                object? value = shell.NameSpace(drive)?.Self.ExtendedProperty("System.Volume.BitLockerProtection");
                if (value != null) protection = Convert.ToInt32(value);
            }
            catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException or FormatException) { }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(5));

        return protection switch
        {
            1 or 6 => (true, "The Windows drive is encrypted."),
            2 => (false, "The Windows drive is not encrypted."),
            3 => (false, "The Windows drive is being encrypted now."),
            4 => (false, "The Windows drive is being decrypted now."),
            5 => (false, "The Windows drive is encrypted, but protection is paused."),
            _ => (null, "Windows does not report whether the drive is encrypted.")
        };
    }

    private static (bool? IsOn, string Message) ReadUsbAutorun()
    {
        const int removableDrives = 0x04;
        var policy = ReadNumber(Registry.LocalMachine, AutorunKey, "NoDriveTypeAutoRun") ?? ReadNumber(Registry.CurrentUser, AutorunKey, "NoDriveTypeAutoRun");
        return policy is { } value && (value & removableDrives) != 0
            ? (true, "USB drives cannot start anything by themselves.")
            : (false, "Not blocked. Windows asks what to do when you connect a drive.");
    }

    private static int? ReadNumber(RegistryKey root, string path, string name)
    {
        try
        {
            using var key = root.OpenSubKey(path);
            return key?.GetValue(name) as int?;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<SuspiciousProcessItem>> ScanSuspiciousProcessesAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var suspiciousList = new List<SuspiciousProcessItem>();
            var tempDir = Path.GetTempPath().TrimEnd('\\');
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            try
            {
                var processes = Process.GetProcesses();
                foreach (var p in processes)
                {
                    try
                    {
                        if (p.Id <= 4) continue;
                        string? mainModulePath = null;
                        try { mainModulePath = p.MainModule?.FileName; }
                        catch { }

                        if (string.IsNullOrEmpty(mainModulePath)) continue;

                        bool isTemp = mainModulePath.StartsWith(tempDir, StringComparison.OrdinalIgnoreCase) ||
                                     mainModulePath.Contains(@"\AppData\Local\Temp\", StringComparison.OrdinalIgnoreCase);

                        bool isAppData = mainModulePath.StartsWith(localAppData, StringComparison.OrdinalIgnoreCase) &&
                                         !mainModulePath.Contains(@"\Programs\", StringComparison.OrdinalIgnoreCase) &&
                                         !mainModulePath.Contains(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);

                        if (isTemp || isAppData)
                        {
                            // Check digital signature
                            bool isSigned = false;
                            try
                            {
                                var cert = X509Certificate.CreateFromSignedFile(mainModulePath);
                                isSigned = cert != null;
                            }
                            catch
                            {
                                isSigned = false;
                            }

                            if (!isSigned)
                            {
                                suspiciousList.Add(new SuspiciousProcessItem
                                {
                                    ProcessId = p.Id,
                                    ProcessName = p.ProcessName,
                                    ExecutablePath = mainModulePath,
                                    IsRunningFromTemp = isTemp,
                                    IsRunningFromAppData = isAppData,
                                    IsUnsignedOrSuspicious = true,
                                    Reason = isTemp
                                        ? "Unsigned executable running from temporary directory (%TEMP%)."
                                        : "Unsigned background process running from AppData.",
                                    RiskRating = HealthRating.Warning
                                });
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }

            return (IReadOnlyList<SuspiciousProcessItem>)suspiciousList;
        }, ct);
    }

    /// <summary>What the "turn on" button would change. Only things that are off now: it never lowers a stricter setting.</summary>
    public static IReadOnlyList<(string Description, string Command)> GetHardeningSteps(SecurityShieldStatus status)
    {
        var steps = new List<(string, string)>();
        if (!status.IsFirewallActive) steps.Add(("Turn on the Windows firewall for all networks", "netsh.exe advfirewall set allprofiles state on"));
        if (!status.IsUacOptimal)
        {
            steps.Add(("Turn on User Account Control (needs a restart if it was off)", $@"reg.exe add 'HKLM\{UacKey}' /v EnableLUA /t REG_DWORD /d 1 /f"));
            steps.Add(("Let User Account Control ask before programs change Windows", $@"reg.exe add 'HKLM\{UacKey}' /v ConsentPromptBehaviorAdmin /t REG_DWORD /d 5 /f"));
        }
        if (!status.IsUsbAutorunDisabled) steps.Add(("Stop USB drives and discs from starting programs", $@"reg.exe add 'HKLM\{AutorunKey}' /v NoDriveTypeAutoRun /t REG_DWORD /d 255 /f"));
        return steps;
    }

    public async Task<ActionResult> HardenSecuritySettingsAsync(CancellationToken ct = default)
    {
        var before = await GetSecurityShieldStatusAsync(ct);
        var steps = GetHardeningSteps(before);
        if (steps.Count == 0) return ActionResult.Ok("Everything WinForge can turn on is already on.");

        try
        {
            // One administrator prompt for all of it. The text is fixed, so nothing can be slipped into it.
            var script = string.Join(" ", steps.Select(s => $"{s.Command}; if ($LASTEXITCODE -ne 0) {{ exit 1 }};"));
            var powerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            var exitCode = await _commands.RunElevatedAsync(powerShell, $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{script} exit 0\"", ct);
            if (exitCode == null) return ActionResult.Fail("Nothing was changed, because administrator permission was not given.");

            // Believe the settings, not the exit code.
            var left = GetHardeningSteps(await GetSecurityShieldStatusAsync(ct));
            return left.Count == 0
                ? ActionResult.Ok($"Done: {string.Join("; ", steps.Select(s => s.Description))}.", steps.Count)
                : ActionResult.Fail($"Windows did not accept this: {string.Join("; ", left.Select(s => s.Description))}.");
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            return ActionResult.Fail($"The settings could not be changed: {ex.Message}");
        }
    }

    public async Task<SecurityAuditReport> GetFullSecurityAuditAsync(CancellationToken ct = default)
    {
        var shield = await GetSecurityShieldStatusAsync(ct);
        var flagged = await ScanSuspiciousProcessesAsync(ct);

        var actions = new List<string>();
        if (!shield.IsAntivirusActive) actions.Add("Check that your antivirus is on.");
        if (!shield.IsFirewallActive) actions.Add("Turn on Windows Defender Firewall.");
        if (!shield.IsUacOptimal) actions.Add("Set UAC to prompt for application elevations.");
        if (!shield.IsUsbAutorunDisabled) actions.Add("Disable USB AutoRun to protect against infected flash drives.");
        if (flagged.Count > 0) actions.Add($"Review {flagged.Count} unsigned processes running from temporary locations.");

        return new SecurityAuditReport
        {
            Timestamp = DateTime.UtcNow,
            Shield = shield,
            FlaggedProcesses = flagged,
            RecommendedActions = actions
        };
    }
}
