using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.App.Services;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Safety;
using WinForge.Core.Storage;
using WinForge.Database.Repositories;
using WinForge.Settings;

namespace WinForge.App.ViewModels;

public partial class DeletionAdvisorViewModel : ObservableObject
{
    private readonly IDeletionAdvisor _advisor;
    private readonly IAuditRepository _auditRepository;
    private readonly IConfirmationService _confirmation;
    private readonly ISettingsManager _settings;

    // In the order of the two lists on the page.
    private static readonly int[] AgeChoices = { 180, 365, 730 };
    private static readonly int[] SizeChoices = { 50, 100, 500, 1000 };

    private string _scannedPath = string.Empty;

    public DeletionAdvisorViewModel(IDeletionAdvisor advisor, IAuditRepository auditRepository, IConfirmationService confirmation, ISettingsManager settings)
    {
        _advisor = advisor;
        _auditRepository = auditRepository;
        _confirmation = confirmation;
        _settings = settings;
        _ageIndex = Math.Max(0, Array.IndexOf(AgeChoices, settings.Storage.UnusedDays));
        _sizeIndex = Math.Max(0, Array.IndexOf(SizeChoices, settings.Storage.LargeFileMegabytes));
        ShowKeptPaths();
    }

    [ObservableProperty]
    private int _ageIndex;

    [ObservableProperty]
    private int _sizeIndex;

    partial void OnAgeIndexChanged(int value)
    {
        if (value >= 0) _settings.UpdateStorage(s => s with { UnusedDays = AgeChoices[value] });
    }

    partial void OnSizeIndexChanged(int value)
    {
        if (value >= 0) _settings.UpdateStorage(s => s with { LargeFileMegabytes = SizeChoices[value] });
    }

    [ObservableProperty]
    private ObservableCollection<string> _keptPaths = new();

    [ObservableProperty]
    private string _keptHeader = string.Empty;

    private void ShowKeptPaths()
    {
        KeptPaths = new ObservableCollection<string>(_settings.Storage.AlwaysKeep);
        KeptHeader = $"Always keep ({KeptPaths.Count})";
    }

    public void AlwaysKeep(string path)
    {
        if (!_settings.Storage.AlwaysKeep.Contains(path, StringComparer.OrdinalIgnoreCase))
            SaveKeptPaths(_settings.Storage.AlwaysKeep.Append(path).ToList());

        foreach (var item in Items.Where(i => PathGuard.IsKept(i.FullPath)).ToList()) Items.Remove(item);
        HasItems = Items.Count > 0;
        Status = $"WinForge will never delete '{path}'.";
    }

    public void StopKeeping(string path)
    {
        SaveKeptPaths(_settings.Storage.AlwaysKeep.Where(p => !p.Equals(path, StringComparison.OrdinalIgnoreCase)).ToList());
        Status = $"'{path}' is no longer on the list. Scan again to see it.";
    }

    private void SaveKeptPaths(IReadOnlyList<string> paths)
    {
        _settings.UpdateStorage(s => s with { AlwaysKeep = paths });
        PathGuard.SetKeptPaths(paths);
        ShowKeptPaths();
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
            var options = new DeletionAdvisorOptions
            {
                UnusedDays = _settings.Storage.UnusedDays,
                LargeFileBytes = _settings.Storage.LargeFileMegabytes * 1024L * 1024
            };
            var report = await _advisor.ScanAsync(path, options, progress, cancellationToken);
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
