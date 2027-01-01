using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.App.Services;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Storage;
using WinForge.Database.Repositories;
using WinForge.Settings;

namespace WinForge.App.ViewModels;

public record DriveVolumeInfo(
    string Name,
    string VolumeLabel,
    string DriveType,
    string DriveFormat,
    long TotalBytes,
    long FreeBytes,
    double FreePercentage,
    string FormattedTotal,
    string FormattedFree,
    bool IsReady);

public partial class StorageViewModel : ObservableObject
{
    private readonly IStorageAnalyzer _storageAnalyzer;
    private readonly IEmptyFolderFinder _emptyFolderFinder;
    private readonly IAuditRepository _auditRepository;
    private readonly IConfirmationService _confirmation;
    private readonly IElevatedStorageScanner _elevatedScanner;
    private readonly IStorageHistoryService _history;
    private readonly ISettingsManager _settings;

    public StorageViewModel(
        IStorageAnalyzer storageAnalyzer,
        IEmptyFolderFinder emptyFolderFinder,
        IAuditRepository auditRepository,
        IConfirmationService confirmation,
        IElevatedStorageScanner elevatedScanner,
        IStorageHistoryService history,
        ISettingsManager settings)
    {
        _storageAnalyzer = storageAnalyzer;
        _emptyFolderFinder = emptyFolderFinder;
        _auditRepository = auditRepository;
        _confirmation = confirmation;
        _elevatedScanner = elevatedScanner;
        _history = history;
        _settings = settings;
        _monthlyCheck = settings.Storage.MonthlyGrowthCheck;

        // Default path to user profile
        SelectedPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        RefreshDrives();
    }

    [ObservableProperty]
    private string _selectedPath = string.Empty;

    [ObservableProperty]
    private bool _isAnalyzing;

    [ObservableProperty]
    private string _progressText = "Ready to analyze storage.";

    [ObservableProperty]
    private string _totalSizeFormatted = "0 B";

    [ObservableProperty]
    private int _totalFiles;

    [ObservableProperty]
    private int _totalDirectories;

    [ObservableProperty]
    private TimeSpan _scanDuration;

    [ObservableProperty]
    private ObservableCollection<StorageCategorySummary> _categories = new();

    public DeletionSelection LargestFiles { get; } = new();

    [ObservableProperty]
    private string _largestFilesStatus = string.Empty;

    [ObservableProperty]
    private ObservableCollection<DeveloperJunkItem> _developerJunkFolders = new();

    [ObservableProperty]
    private string _totalDevJunkFormatted = "0 B";

    [ObservableProperty]
    private bool _hasDevJunk;

    [ObservableProperty]
    private bool _hasResults;

    [ObservableProperty]
    private ObservableCollection<StorageNode> _folders = new();

    [ObservableProperty]
    private string _currentFolderText = string.Empty;

    [ObservableProperty]
    private bool _canGoUp;

    // The folders opened so far, from the scanned folder down to the one on screen.
    private readonly Stack<StorageNode> _openFolders = new();

    public void OpenFolder(StorageNode folder)
    {
        if (folder.Children.Count == 0) return;
        _openFolders.Push(folder);
        ShowCurrentFolder();
    }

    [RelayCommand]
    private void GoUp()
    {
        if (_openFolders.Count < 2) return;
        _openFolders.Pop();
        ShowCurrentFolder();
    }

    private void ShowCurrentFolder()
    {
        var folder = _openFolders.Peek();
        Folders = new ObservableCollection<StorageNode>(folder.Children);
        CurrentFolderText = $"{folder.FullPath}  |  {folder.FormattedSize}, of which {FormatBytes(folder.OwnFilesBytes)} in files directly here";
        CanGoUp = _openFolders.Count > 1;
    }

    [ObservableProperty]
    private bool _includeSystemFolders;

    [ObservableProperty]
    private bool _monthlyCheck;

    partial void OnMonthlyCheckChanged(bool value) => _settings.UpdateStorage(s => s with { MonthlyGrowthCheck = value });

    [ObservableProperty]
    private string _growthText = string.Empty;

    [ObservableProperty]
    private ObservableCollection<FolderGrowth> _grownFolders = new();

    private async Task ShowGrowthAsync(StorageScanResult result, bool isElevated)
    {
        try
        {
            var report = await Task.Run(() => _history.Record(result, isElevated));
            GrowthText = report?.Summary ?? "This is the first scan of this folder. The next one shows what grew.";
            GrownFolders = new ObservableCollection<FolderGrowth>(report?.Folders.Take(100) ?? Enumerable.Empty<FolderGrowth>());
        }
        catch (Exception ex)
        {
            // The scan itself worked, so still show it.
            GrowthText = $"The scan history could not be saved: {ex.Message}";
            GrownFolders = new ObservableCollection<FolderGrowth>();
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    public async Task AnalyzeAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(SelectedPath) || !Directory.Exists(SelectedPath))
        {
            ProgressText = "Please select a valid path to scan.";
            return;
        }

        IsAnalyzing = true;
        ProgressText = $"Analyzing {SelectedPath}...";
        bool hadResults = HasResults;
        HasResults = false;
        bool finished = false;

        try
        {
            // Files go by far faster than the screen can show them.
            var lastUpdate = System.Diagnostics.Stopwatch.StartNew();
            var progress = new Progress<(int count, string path)>(p =>
            {
                if (finished || lastUpdate.ElapsedMilliseconds < 200) return;
                lastUpdate.Restart();
                ProgressText = $"Scanned {p.count:N0} files... {p.path}";
            });

            StorageScanResult? result = null;
            bool isElevated = false;
            if (IncludeSystemFolders)
            {
                ProgressText = "Waiting for administrator permission...";
                result = await _elevatedScanner.ScanAsync(SelectedPath, new Progress<string>(text =>
                {
                    if (!finished) ProgressText = text;
                }), cancellationToken);
                isElevated = result != null;
            }
            result ??= await _storageAnalyzer.AnalyzeDirectoryAsync(SelectedPath, maxDepth: int.MaxValue, progress, cancellationToken);
            finished = true;
            await ShowGrowthAsync(result, isElevated);

            _openFolders.Clear();
            _openFolders.Push(result.RootNode!);
            ShowCurrentFolder();

            TotalSizeFormatted = result.FormattedTotalSize;
            TotalFiles = result.TotalFileCount;
            TotalDirectories = result.TotalDirectoryCount;
            ScanDuration = result.ScanDuration;

            Categories.Clear();
            foreach (var cat in result.Categories) Categories.Add(cat);

            LargestFiles.Show(await Task.Run(() => result.TopLargestFiles.Select(DeletionAdvisor.DescribeLargeFile).ToList()));
            LargestFilesStatus = "Click a file to select it, or hold Shift to select several at once.";

            DeveloperJunkFolders.Clear();
            long totalDevJunk = 0;
            foreach (var junk in result.DeveloperJunkFolders)
            {
                DeveloperJunkFolders.Add(junk);
                totalDevJunk += junk.SizeBytes;
            }

            TotalDevJunkFormatted = FormatBytes(totalDevJunk);
            HasDevJunk = result.DeveloperJunkFolders.Count > 0;
            HasResults = true;

            ProgressText = result.Summary;
            if (IncludeSystemFolders && !isElevated) ProgressText += " Administrator permission was not given, so this is a normal scan.";
        }
        catch (OperationCanceledException)
        {
            finished = true;
            HasResults = hadResults;
            ProgressText = hadResults ? "Scan cancelled. The results below are from the previous scan." : "Scan cancelled.";
        }
        catch (Exception ex)
        {
            finished = true;
            ProgressText = $"Analysis error: {ex.Message}";
        }
        finally
        {
            IsAnalyzing = false;
        }
    }

    [RelayCommand]
    public async Task CleanDeveloperJunkAsync()
    {
        if (DeveloperJunkFolders.Count == 0) return;

        var folders = DeveloperJunkFolders.ToList();
        var confirmed = await _confirmation.ConfirmAsync(new ActionPreview
        {
            Title = "Remove build folders?",
            Explanation = $"{folders.Count} folders ({FormatBytes(folders.Sum(f => f.SizeBytes))}) will be moved to the Recycle Bin. Your build tools recreate them when needed.",
            Risk = ActionRisk.Review,
            AffectedItems = folders.Select(f => $"{f.FullPath} ({f.FormattedSize})").ToList(),
            Warnings = new[] { "Disk space is freed once the Recycle Bin is emptied." }
        }, "Move to Recycle Bin");
        if (!confirmed)
        {
            ProgressText = "Cancelled. Nothing was deleted.";
            return;
        }

        IsAnalyzing = true;
        ProgressText = "Removing build folders...";

        try
        {
            var result = await _storageAnalyzer.CleanDeveloperJunkAsync(folders);
            ProgressText = result.Message;

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "storage_intelligence",
                ActionId = "dev_junk_clean",
                Target = SelectedPath,
                DetailsJson = $"{{\"cleanedCount\": {result.AffectedCount}}}",
                RiskLevel = ActionRisk.Review,
                IsUndoable = false, // Restored from the Recycle Bin, not from here
                Status = result.Success ? "Success" : "Failed"
            });

            // Keep anything that could not be removed in the list.
            var remaining = folders.Where(f => Directory.Exists(f.FullPath)).ToList();
            DeveloperJunkFolders.Clear();
            foreach (var folder in remaining) DeveloperJunkFolders.Add(folder);
            HasDevJunk = remaining.Count > 0;
            TotalDevJunkFormatted = FormatBytes(remaining.Sum(f => f.SizeBytes));
        }
        catch (Exception ex)
        {
            ProgressText = $"Error cleaning: {ex.Message}";
        }
        finally
        {
            IsAnalyzing = false;
        }
    }

    #region Drive Volumes & Hardware Storage State

    [ObservableProperty]
    private ObservableCollection<DriveVolumeInfo> _drives = new();

    [RelayCommand]
    public void RefreshDrives()
    {
        Drives.Clear();
        try
        {
            var systemDrives = DriveInfo.GetDrives();
            foreach (var d in systemDrives)
            {
                if (!d.IsReady)
                {
                    Drives.Add(new DriveVolumeInfo(
                        Name: d.Name,
                        VolumeLabel: "Not Ready",
                        DriveType: d.DriveType.ToString(),
                        DriveFormat: "Unknown",
                        TotalBytes: 0,
                        FreeBytes: 0,
                        FreePercentage: 0,
                        FormattedTotal: "0 B",
                        FormattedFree: "0 B",
                        IsReady: false));
                    continue;
                }

                double freePct = d.TotalSize > 0
                    ? Math.Round((double)d.AvailableFreeSpace / d.TotalSize * 100.0, 1)
                    : 0;

                Drives.Add(new DriveVolumeInfo(
                    Name: d.Name,
                    VolumeLabel: string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local Disk" : d.VolumeLabel,
                    DriveType: d.DriveType.ToString(),
                    DriveFormat: d.DriveFormat,
                    TotalBytes: d.TotalSize,
                    FreeBytes: d.AvailableFreeSpace,
                    FreePercentage: freePct,
                    FormattedTotal: FormatBytes(d.TotalSize),
                    FormattedFree: FormatBytes(d.AvailableFreeSpace),
                    IsReady: true));
            }
        }
        catch { }
    }

    #endregion

    #region Empty Folders Cleaner State

    [ObservableProperty]
    private ObservableCollection<EmptyFolderItem> _emptyFolders = new();

    [ObservableProperty]
    private int _emptyFoldersCount;

    [ObservableProperty]
    private bool _hasEmptyFolders;

    [ObservableProperty]
    private bool _isEmptyFolderScanning;

    [ObservableProperty]
    private string _emptyFolderStatusMessage = "Scan target folder to identify zero-byte empty directories.";

    [RelayCommand]
    public async Task FindEmptyFoldersAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedPath) || !Directory.Exists(SelectedPath))
        {
            EmptyFolderStatusMessage = "Please select a valid folder path.";
            return;
        }

        IsEmptyFolderScanning = true;
        EmptyFolderStatusMessage = $"Scanning '{SelectedPath}' for empty directories...";
        EmptyFolders.Clear();
        HasEmptyFolders = false;

        try
        {
            var progress = new Progress<string>(dir =>
            {
                EmptyFolderStatusMessage = $"Inspecting: {dir}";
            });

            var result = await _emptyFolderFinder.FindEmptyFoldersAsync(SelectedPath, progress);

            foreach (var f in result.EmptyFolders)
            {
                EmptyFolders.Add(f);
            }

            EmptyFoldersCount = result.EmptyFolders.Count;
            HasEmptyFolders = EmptyFoldersCount > 0;
            EmptyFolderStatusMessage = HasEmptyFolders
                ? $"Discovered {EmptyFoldersCount} empty directories in {result.ScanDuration.TotalMilliseconds:N0} ms."
                : "No empty directories found in target path.";
        }
        catch (Exception ex)
        {
            EmptyFolderStatusMessage = $"Scan error: {ex.Message}";
        }
        finally
        {
            IsEmptyFolderScanning = false;
        }
    }

    [RelayCommand]
    public async Task PurgeEmptyFoldersAsync()
    {
        if (EmptyFolders.Count == 0) return;

        var folders = EmptyFolders.ToList();
        var confirmed = await _confirmation.ConfirmAsync(new ActionPreview
        {
            Title = "Delete empty folders?",
            Explanation = $"{folders.Count} empty folders will be deleted. Folders that are no longer empty are skipped.",
            Risk = ActionRisk.Review,
            IsReversible = false,
            AffectedItems = folders.Select(f => f.FullPath).ToList(),
            Warnings = new[] { "Some programs expect their empty folders to exist. Empty folders take up almost no disk space." }
        }, "Delete");
        if (!confirmed)
        {
            EmptyFolderStatusMessage = "Cancelled. Nothing was deleted.";
            return;
        }

        IsEmptyFolderScanning = true;
        EmptyFolderStatusMessage = "Deleting empty folders...";

        try
        {
            var result = await _emptyFolderFinder.DeleteEmptyFoldersAsync(folders.Select(f => f.FullPath).ToList());
            EmptyFolderStatusMessage = result.Message;

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "storage_empty_folders",
                ActionId = "empty_folders_purge",
                Target = SelectedPath,
                DetailsJson = $"{{\"count\": {result.AffectedCount}}}",
                RiskLevel = ActionRisk.Review,
                IsUndoable = false,
                Status = result.Success ? "Success" : "Failed"
            });

            // Keep anything that could not be deleted in the list.
            var remaining = folders.Where(f => Directory.Exists(f.FullPath)).ToList();
            EmptyFolders.Clear();
            foreach (var folder in remaining) EmptyFolders.Add(folder);
            EmptyFoldersCount = remaining.Count;
            HasEmptyFolders = remaining.Count > 0;
        }
        catch (Exception ex)
        {
            EmptyFolderStatusMessage = $"Purge error: {ex.Message}";
        }
        finally
        {
            IsEmptyFolderScanning = false;
        }
    }

    #endregion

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
