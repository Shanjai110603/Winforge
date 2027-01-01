using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.App.Services;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Storage;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class SpaceReclaimViewModel : ObservableObject
{
    private readonly ISpaceReclaimer _reclaimer;
    private readonly IAuditRepository _auditRepository;
    private readonly IConfirmationService _confirmation;

    public SpaceReclaimViewModel(ISpaceReclaimer reclaimer, IAuditRepository auditRepository, IConfirmationService confirmation)
    {
        _reclaimer = reclaimer;
        _auditRepository = auditRepository;
        _confirmation = confirmation;
    }

    [ObservableProperty]
    private ObservableCollection<ReclaimOption> _options = new();

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isIdle = true;

    [ObservableProperty]
    private string _status = "Checks hibernation, Windows leftovers and the caches of npm, Python, .NET and Docker.";

    partial void OnIsBusyChanged(bool value) => IsIdle = !value;

    [RelayCommand]
    private async Task CheckAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        Status = "Checking...";
        try
        {
            await RefreshAsync();
            Status = Options.Count == 0
                ? "Nothing worth freeing here."
                : $"{Options.Count} places use {DeletionAdvisor.FormatBytes(Options.Sum(o => o.SizeBytes))}.";
        }
        catch (Exception ex)
        {
            Status = $"Check failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshAsync() =>
        Options = new ObservableCollection<ReclaimOption>(await _reclaimer.GetOptionsAsync());

    public async Task RunAsync(ReclaimOption option)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (option.OpensWindowsSettings)
            {
                Process.Start(new ProcessStartInfo("ms-settings:storagesense") { UseShellExecute = true });
                Status = "Choose \"Temporary files\" in Windows Settings. Check again here afterwards to see the new size.";
                return;
            }

            var confirmed = await _confirmation.ConfirmAsync(new ActionPreview
            {
                Title = $"Free up {option.FormattedSize}?",
                Explanation = $"{option.Name}. {option.Explanation}",
                Risk = ActionRisk.Review,
                IsReversible = false,
                AffectedItems = option.Paths.Prepend($"Runs: {option.Command}").ToList(),
                Warnings = new[] { "This does not go through the Recycle Bin." }
            }, "Free up");
            if (!confirmed)
            {
                Status = "Cancelled. Nothing was changed.";
                return;
            }

            Status = $"Cleaning {option.Name}...";
            var result = await _reclaimer.RunAsync(option);

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "storage_intelligence",
                ActionId = "space_reclaim",
                Target = option.Name,
                DetailsJson = JsonSerializer.Serialize(new { command = option.Command, result = result.Message }),
                RiskLevel = ActionRisk.Review,
                IsUndoable = false,
                Status = result.Success ? "Success" : "Failed"
            });

            await RefreshAsync();
            Status = result.Message;
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
