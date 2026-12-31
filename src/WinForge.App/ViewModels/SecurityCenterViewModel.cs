using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Security;

namespace WinForge.App.ViewModels;

public partial class SecurityCenterViewModel : ObservableObject
{
    private readonly ISecurityMonitorService _securityService;

    public SecurityCenterViewModel(ISecurityMonitorService securityService)
    {
        _securityService = securityService;
        _ = RefreshSecurityAuditAsync();
    }

    [ObservableProperty]
    private SecurityShieldStatus _shieldStatus = new();

    [ObservableProperty]
    private ObservableCollection<SuspiciousProcessItem> _flaggedProcesses = new();

    [ObservableProperty]
    private ObservableCollection<string> _recommendedActions = new();

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _statusMessage = "Loading security audit...";

    [RelayCommand]
    public async Task RefreshSecurityAuditAsync()
    {
        IsScanning = true;
        StatusMessage = "Auditing Windows Defender, Firewall, and process integrity...";

        try
        {
            var audit = await _securityService.GetFullSecurityAuditAsync();
            ShieldStatus = audit.Shield;

            FlaggedProcesses.Clear();
            foreach (var p in audit.FlaggedProcesses) FlaggedProcesses.Add(p);

            RecommendedActions.Clear();
            foreach (var a in audit.RecommendedActions) RecommendedActions.Add(a);

            StatusMessage = $"Security Audit Complete: {ShieldStatus.PassedChecksCount} of {ShieldStatus.TotalChecksCount} defenses verified.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Audit error: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    public async Task HardenSecurityAsync()
    {
        StatusMessage = "Applying recommended security hardening rules...";
        var res = await _securityService.HardenSecuritySettingsAsync();
        StatusMessage = res.Message;
        await RefreshSecurityAuditAsync();
    }

    [RelayCommand]
    public void TerminateProcess(SuspiciousProcessItem? item)
    {
        if (item == null) return;
        try
        {
            var p = Process.GetProcessById(item.ProcessId);
            p.Kill();
            FlaggedProcesses.Remove(item);
            StatusMessage = $"Terminated process {item.ProcessName} (PID {item.ProcessId}).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not end process: {ex.Message}";
        }
    }
}
