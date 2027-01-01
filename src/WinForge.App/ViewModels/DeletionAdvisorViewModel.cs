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
    private readonly StorageViewModel _storage;

    // In the order of the two lists on the page.
    private static readonly int[] AgeChoices = { 180, 365, 730 };
    private static readonly int[] SizeChoices = { 50, 100, 500, 1000 };

    public DeletionAdvisorViewModel(IDeletionAdvisor advisor, IAuditRepository auditRepository, IConfirmationService confirmation, ISettingsManager settings, StorageViewModel storage)
    {
        _storage = storage;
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

        Suggestions.Remove(i => PathGuard.IsKept(i.FullPath));
        _storage.LargestFiles.Remove(i => PathGuard.IsKept(i.FullPath));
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

    public DeletionSelection Suggestions { get; } = new();

    [ObservableProperty]
    private bool _isBusy;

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
            Suggestions.Show(report.Items);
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
        Suggestions.SetAll(i => i.Verdict == DeletionVerdict.Safe);
        if (!Suggestions.HasTicked) Status = "None of the safe items can be deleted directly. Use the button beside each one.";
    }

    [RelayCommand]
    private async Task DeleteSuggestionsAsync() => Status = await RecycleAsync(Suggestions.Ticked) ?? Status;

    [RelayCommand]
    private async Task DeleteLargestAsync() => _storage.LargestFilesStatus = await RecycleAsync(_storage.LargestFiles.Ticked) ?? _storage.LargestFilesStatus;

    /// <summary>Deletes one item, whatever else is ticked.</summary>
    public async Task DeleteOneAsync(DeletionAdvice item)
    {
        bool isLargest = _storage.LargestFiles.Items.Contains(item);
        bool wasTicked = item.IsSelected;
        item.IsSelected = true;
        var message = await RecycleAsync(new[] { item });
        item.IsSelected = wasTicked;
        if (message == null) return;
        if (isLargest) _storage.LargestFilesStatus = message;
        else Status = message;
    }

    /// <summary>Asks, then moves the items to the Recycle Bin. Returns what happened, or null if something else is still running.</summary>
    private async Task<string?> RecycleAsync(IReadOnlyList<DeletionAdvice> selected)
    {
        if (IsBusy || selected.Count == 0) return null;

        int toCheck = selected.Count(i => i.Verdict == DeletionVerdict.Review);
        var warnings = new List<string> { "You can restore them from the Recycle Bin. Disk space is freed once the bin is emptied." };
        if (toCheck > 0) warnings.Insert(0, $"Make sure you do not need the {toCheck} marked \"check first\".");

        IsBusy = true;
        try
        {
            var confirmed = await _confirmation.ConfirmAsync(new ActionPreview
            {
                Title = selected.Count == 1 ? $"Delete {selected[0].Name}?" : $"Delete {selected.Count:N0} items?",
                Explanation = $"{DeletionAdvisor.FormatBytes(selected.Sum(i => i.SizeBytes))} will be moved to the Recycle Bin.",
                Risk = ActionRisk.Review,
                AffectedItems = selected.Select(i => $"{i.FullPath} ({i.FormattedSize}, {i.VerdictText.ToLowerInvariant()})").ToList(),
                Warnings = warnings
            }, "Move to Recycle Bin");
            if (!confirmed) return "Cancelled. Nothing was deleted.";

            Status = "Moving to the Recycle Bin...";
            var result = await _advisor.RecycleAsync(selected);

            // The same file can be in both lists.
            var gone = selected.Select(i => i.FullPath).Where(p => !File.Exists(p) && !Directory.Exists(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Suggestions.Remove(i => gone.Contains(i.FullPath));
            _storage.LargestFiles.Remove(i => gone.Contains(i.FullPath));
            Status = result.Message;

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "storage_intelligence",
                ActionId = "advisor_recycle",
                Target = selected.Count == 1 ? selected[0].FullPath : Path.GetDirectoryName(selected[0].FullPath) ?? string.Empty,
                DetailsJson = $"{{\"recycled\": {result.AffectedCount}}}",
                RiskLevel = ActionRisk.Review,
                IsUndoable = false, // Restored from the Recycle Bin, not from here
                Status = result.Success ? "Success" : "Failed"
            });
            return result.Message;
        }
        catch (Exception ex)
        {
            return $"Error: {ex.Message}";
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
