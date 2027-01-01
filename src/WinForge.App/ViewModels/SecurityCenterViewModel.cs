using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.App.Services;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Security;

namespace WinForge.App.ViewModels;

public partial class SecurityCenterViewModel : ObservableObject
{
    private readonly ISecurityMonitorService _securityService;

    private readonly IConfirmationService _confirmation;

    public SecurityCenterViewModel(ISecurityMonitorService securityService, IConfirmationService confirmation)
    {
        _confirmation = confirmation;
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
        StatusMessage = "Checking...";

        try
        {
            var audit = await _securityService.GetFullSecurityAuditAsync();
            ShieldStatus = audit.Shield;

            FlaggedProcesses.Clear();
            foreach (var p in audit.FlaggedProcesses) FlaggedProcesses.Add(p);

            RecommendedActions.Clear();
            foreach (var a in audit.RecommendedActions) RecommendedActions.Add(a);

            StatusMessage = $"{ShieldStatus.PassedChecksCount} of {ShieldStatus.TotalChecksCount} checks passed.";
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
        var steps = SecurityMonitorService.GetHardeningSteps(ShieldStatus);
        if (steps.Count > 0 && !await _confirmation.ConfirmAsync(new ActionPreview
            {
                Title = "Turn on this protection?",
                Explanation = "Windows will ask for administrator permission. These settings will be changed:",
                Risk = ActionRisk.Review,
                AffectedItems = steps.Select(s => s.Description).ToList()
            }, "Turn on"))
        {
            StatusMessage = "Cancelled. Nothing was changed.";
            return;
        }

        StatusMessage = "Waiting for administrator permission...";
        var res = await _securityService.HardenSecuritySettingsAsync();
        await RefreshSecurityAuditAsync();
        StatusMessage = res.Message;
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
