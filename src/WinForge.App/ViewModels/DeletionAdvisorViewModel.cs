using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.App.Services;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Storage;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class DeletionAdvisorViewModel : ObservableObject
{
    private readonly IDeletionAdvisor _advisor;
    private readonly IAuditRepository _auditRepository;
    private readonly IConfirmationService _confirmation;
    private string _scannedPath = string.Empty;

    public DeletionAdvisorViewModel(IDeletionAdvisor advisor, IAuditRepository auditRepository, IConfirmationService confirmation)
    {
        _advisor = advisor;
        _auditRepository = auditRepository;
        _confirmation = confirmation;
    }

    [ObservableProperty]
    private ObservableCollection<DeletionAdvice> _items = new();

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasItems;

    [ObservableProperty]
    private string _status = "Checks the folder chosen above and explains what can go, what to check first and what to keep.";

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ScanAsync(string path, CancellationToken cancellationToken)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            await RefreshAsync(path, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Status = "Scan cancelled.";
        }
        catch (Exception ex)
        {
            Status = $"Scan failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshAsync(string path, CancellationToken cancellationToken)
    {
        // Folders go by far faster than the screen can show them.
        var lastUpdate = Stopwatch.StartNew();
        bool finished = false;
        var progress = new Progress<string>(folder =>
        {
            if (finished || lastUpdate.ElapsedMilliseconds < 200) return;
            lastUpdate.Restart();
            Status = $"Checking {folder}";
        });

        try
        {
            var report = await _advisor.ScanAsync(path, progress, cancellationToken);
            _scannedPath = path;
            Items = new ObservableCollection<DeletionAdvice>(report.Items);
            HasItems = Items.Count > 0;
            finished = true;
            Status = report.Summary;
        }
        finally
        {
            finished = true;
        }
    }

    [RelayCommand]
    private void SelectSafe()
    {
        foreach (var item in Items) item.IsSelected = item.CanRecycle && item.Verdict == DeletionVerdict.Safe;
    }

    [RelayCommand]
    private async Task RecycleSelectedAsync()
    {
        if (IsBusy) return;
        var selected = Items.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Status = "Tick the items you want to remove first.";
            return;
        }

        int toCheck = selected.Count(i => i.Verdict == DeletionVerdict.Review);
        var warnings = new List<string> { "You can restore them from the Recycle Bin. Disk space is freed once the bin is emptied." };
        if (toCheck > 0) warnings.Insert(0, $"{toCheck} of these are marked \"Check first\". Make sure you do not need them.");

        IsBusy = true;
        try
        {
            var confirmed = await _confirmation.ConfirmAsync(new ActionPreview
            {
                Title = "Move to the Recycle Bin?",
                Explanation = $"{selected.Count} items will be moved to the Recycle Bin.",
                Risk = ActionRisk.Review,
                AffectedItems = selected.Select(i => $"{i.FullPath} ({i.FormattedSize}, {i.VerdictText.ToLowerInvariant()})").ToList(),
                Warnings = warnings
            }, "Move to Recycle Bin");
            if (!confirmed)
            {
                Status = "Cancelled. Nothing was deleted.";
                return;
            }

            Status = "Moving to the Recycle Bin...";
            var result = await _advisor.RecycleAsync(selected);

            foreach (var item in selected.Where(i => !File.Exists(i.FullPath) && !Directory.Exists(i.FullPath))) Items.Remove(item);
            HasItems = Items.Count > 0;
            Status = result.Message;

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "storage_intelligence",
                ActionId = "advisor_recycle",
                Target = _scannedPath,
                DetailsJson = $"{{\"recycled\": {result.AffectedCount}}}",
                RiskLevel = ActionRisk.Review,
                IsUndoable = false, // Restored from the Recycle Bin, not from here
                Status = result.Success ? "Success" : "Failed"
            });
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

    public void OpenLocation(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Status = $"Could not open the folder: {ex.Message}";
        }
    }
}
