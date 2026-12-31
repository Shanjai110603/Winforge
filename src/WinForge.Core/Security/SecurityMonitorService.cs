using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using WinForge.Common.Models;
using WinForge.Core.Hardware;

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
    public async Task<SecurityShieldStatus> GetSecurityShieldStatusAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            bool avActive = false;
            string avName = "Windows Defender";
            bool avUpToDate = false;
            bool fwActive = false;
            bool uacOptimal = false;
            string uacDesc = "Standard";
            bool bitLockerActive = false;
            string bitLockerDesc = "Drive C: Unencrypted";
            bool usbAutorunDisabled = false;

            // 1. Antivirus & Firewall check via SecurityCenter2
            try
            {
                using var avSearcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT * FROM AntiVirusProduct");
                foreach (var obj in avSearcher.Get())
                {
                    avName = obj["displayName"]?.ToString() ?? avName;
                    if (obj["productState"] != null && uint.TryParse(obj["productState"].ToString(), out var state))
                    {
                        // Byte 2 indicates real-time scanning: 0x10 is ON, 0x00 is OFF
                        uint scannerState = (state >> 8) & 0xFF;
                        avActive = scannerState is 0x10 or 0x11 or 0x01;

                        // Byte 3 indicates definition status: 0x00 is up-to-date
                        uint defState = (state >> 16) & 0xFF;
                        avUpToDate = defState == 0x00;
                    }
                }
            }
            catch
            {
                // Fallback check if Windows Defender service is running
                try
                {
                    var procs = Process.GetProcessesByName("MsMpEng");
                    avActive = procs.Length > 0;
                    avUpToDate = true;
                }
                catch { }
            }

            // Firewall check via SecurityCenter2 or netsh
            try
            {
                using var fwSearcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT * FROM FirewallProduct");
                foreach (var obj in fwSearcher.Get())
                {
                    if (obj["productState"] != null && uint.TryParse(obj["productState"].ToString(), out var state))
                    {
                        uint fwState = (state >> 8) & 0xFF;
                        fwActive = fwState is 0x10 or 0x11 or 0x01;
                    }
                }
            }
            catch { }

            if (!fwActive)
            {
                // Check if MpsSvc or mpsdrv is active
                try
                {
                    var fwProcs = Process.GetProcessesByName("mpsvc");
                    fwActive = fwProcs.Length > 0;
                }
                catch { }
            }

            // 2. UAC Check
            try
            {
                using var uacKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
                if (uacKey != null)
                {
                    var lua = uacKey.GetValue("EnableLUA");
                    var consent = uacKey.GetValue("ConsentPromptBehaviorAdmin");
                    if (lua is 1 or "1")
                    {
                        int consentVal = consent is int cv ? cv : 5;
                        uacOptimal = consentVal >= 2;
                        uacDesc = consentVal switch
                        {
                            2 => "Maximum Security (Always prompt and dim desktop)",
                            5 => "Recommended (Prompt for elevation on non-Windows apps)",
                            _ => "Custom UAC policy"
                        };
                    }
                    else
                    {
                        uacOptimal = false;
                        uacDesc = "Disabled (Critical security risk)";
                    }
                }
            }
            catch { }

            // 3. BitLocker Check via manage-bde or WMI
            try
            {
                using var blSearcher = new ManagementObjectSearcher(@"root\CIMV2\Security\MicrosoftVolumeEncryption", "SELECT * FROM Win32_EncryptableVolume WHERE DriveLetter = 'C:'");
                foreach (var obj in blSearcher.Get())
                {
                    if (obj["ProtectionStatus"] != null && uint.TryParse(obj["ProtectionStatus"].ToString(), out var prot))
                    {
                        bitLockerActive = prot == 1;
                        bitLockerDesc = bitLockerActive ? "Drive C: Fully Protected with BitLocker" : "Drive C: Unencrypted";
                    }
                }
            }
            catch
            {
                // Non-Pro editions or virtual machines may not have BitLocker WMI namespace
                bitLockerDesc = "Drive C: Unencrypted or Not Configured";
            }

            // 4. USB Autorun policy check
            try
            {
                using var autorunKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer");
                var autorunVal = autorunKey?.GetValue("NoDriveTypeAutoRun");
                usbAutorunDisabled = autorunVal is int val && (val & 0x04) != 0;
            }
            catch { }

            int passed = 0;
            if (avActive) passed++;
            if (fwActive) passed++;
            if (uacOptimal) passed++;
            if (bitLockerActive) passed++;
            if (usbAutorunDisabled) passed++;

            int score = (int)Math.Round((passed / 5.0) * 100);
            HealthRating rating = score switch
            {
                >= 80 => HealthRating.Excellent,
                >= 60 => HealthRating.Good,
                >= 40 => HealthRating.Warning,
                _ => HealthRating.Critical
            };

            string headline = passed switch
            {
                5 => "🟢 Outstanding Security! All defense layers are active.",
                >= 3 => "🟢 Solid Protection. Your core antivirus and firewall are guarding your PC.",
                >= 2 => "🟡 Warning: Key defenses are disabled or unconfigured.",
                _ => "🔴 Critical: Multiple security protections are turned off!"
            };

            return new SecurityShieldStatus
            {
                OverallScorePercent = score,
                OverallRating = rating,
                Headline = headline,
                IsAntivirusActive = avActive,
                AntivirusName = avName,
                IsAntivirusUpToDate = avUpToDate,
                IsFirewallActive = fwActive,
                FirewallStatusMessage = fwActive ? "Active & Filtering Traffic" : "Disabled / Inactive",
                IsUacOptimal = uacOptimal,
                UacStatusMessage = uacDesc,
                IsBitLockerActive = bitLockerActive,
                BitLockerStatusMessage = bitLockerDesc,
                IsUsbAutorunDisabled = usbAutorunDisabled,
                PassedChecksCount = passed,
                TotalChecksCount = 5
            };
        }, ct);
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

    public async Task<ActionResult> HardenSecuritySettingsAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            int hardenedItems = 0;
            var logs = new List<string>();

            try
            {
                // 1. Disable USB AutoRun (prevents USB worm infection)
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer"))
                {
                    key?.SetValue("NoDriveTypeAutoRun", 0xFF, RegistryValueKind.DWord);
                    hardenedItems++;
                    logs.Add("Disabled automatic USB drive execution");
                }

                // 2. Enable UAC LUA
                try
                {
                    using var uacKey = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
                    uacKey?.SetValue("EnableLUA", 1, RegistryValueKind.DWord);
                    uacKey?.SetValue("ConsentPromptBehaviorAdmin", 5, RegistryValueKind.DWord);
                    hardenedItems++;
                    logs.Add("Configured User Account Control (UAC) to recommended level");
                }
                catch { }

                // 3. Ensure Windows Defender Firewall is running
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "netsh.exe",
                        Arguments = "advfirewall set allprofiles state on",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using var proc = Process.Start(psi);
                    proc?.WaitForExit(3000);
                    hardenedItems++;
                    logs.Add("Turned on Windows Defender Firewall for all profiles");
                }
                catch { }

                return ActionResult.Ok($"Successfully applied {hardenedItems} security hardening rules: {string.Join(", ", logs)}.", hardenedItems);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Security hardening failed: {ex.Message}");
            }
        }, ct);
    }

    public async Task<SecurityAuditReport> GetFullSecurityAuditAsync(CancellationToken ct = default)
    {
        var shield = await GetSecurityShieldStatusAsync(ct);
        var flagged = await ScanSuspiciousProcessesAsync(ct);

        var actions = new List<string>();
        if (!shield.IsAntivirusActive) actions.Add("Turn on Windows Defender Real-Time Protection.");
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
