using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.App.Services;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Actions;
using WinForge.Core.Files;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class FileIntelligenceViewModel : ObservableObject
{
    private readonly IBulkRenameEngine _renameEngine;
    private readonly IDuplicateDetector _duplicateDetector;
    private readonly IFileChecksumService _checksumService;
    private readonly IFileOrganizerService _organizerService;
    private readonly IActionEngine _actionEngine;
    private readonly IAuditRepository _auditRepository;
    private readonly IConfirmationService _confirmation;

    public FileIntelligenceViewModel(
        IBulkRenameEngine renameEngine,
        IDuplicateDetector duplicateDetector,
        IFileChecksumService checksumService,
        IFileOrganizerService organizerService,
        IActionEngine actionEngine,
        IAuditRepository auditRepository,
        IConfirmationService confirmation)
    {
        _renameEngine = renameEngine;
        _duplicateDetector = duplicateDetector;
        _checksumService = checksumService;
        _organizerService = organizerService;
        _actionEngine = actionEngine;
        _auditRepository = auditRepository;
        _confirmation = confirmation;

        // Default folder to user's Documents
        var defaultFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        RenameFolderPath = defaultFolder;
        DuplicateScanPath = defaultFolder;
        OrganizerFolderPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads";
    }

    #region Bulk Rename State

    [ObservableProperty]
    private string _renameFolderPath = string.Empty;

    [ObservableProperty]
    private string _findText = string.Empty;

    [ObservableProperty]
    private string _replaceText = string.Empty;

    [ObservableProperty]
    private bool _useRegex;

    [ObservableProperty]
    private bool _matchCase;

    [ObservableProperty]
    private string _prefix = string.Empty;

    [ObservableProperty]
    private string _suffix = string.Empty;

    [ObservableProperty]
    private int _selectedCaseTransformIndex = 0; // 0: None, 1: Lower, 2: Upper, 3: Title, 4: Sentence

    [ObservableProperty]
    private bool _addNumbering;

    [ObservableProperty]
    private int _numberStart = 1;

    [ObservableProperty]
    private int _numberPadding = 2;

    [ObservableProperty]
    private string _newExtension = string.Empty;

    [ObservableProperty]
    private ObservableCollection<RenamePreviewItem> _previewItems = new();

    [ObservableProperty]
    private string _renameStatusMessage = "Select a folder and define rename rules to preview.";

    [ObservableProperty]
    private bool _isRenameBusy;

    [ObservableProperty]
    private bool _canExecuteRename;

    [ObservableProperty]
    private string? _lastUndoManifestJson;

    [RelayCommand]
    public void RefreshRenamePreview()
    {
        if (string.IsNullOrWhiteSpace(RenameFolderPath) || !Directory.Exists(RenameFolderPath))
        {
            RenameStatusMessage = "Please specify a valid folder path.";
            PreviewItems.Clear();
            CanExecuteRename = false;
            return;
        }

        try
        {
            var files = Directory.GetFiles(RenameFolderPath).Take(200).ToList();
            if (files.Count == 0)
            {
                RenameStatusMessage = "No files found in the specified folder.";
                PreviewItems.Clear();
                CanExecuteRename = false;
                return;
            }

            var transform = SelectedCaseTransformIndex switch
            {
                1 => RenameCaseTransform.LowerCase,
                2 => RenameCaseTransform.UpperCase,
                3 => RenameCaseTransform.TitleCase,
                4 => RenameCaseTransform.SentenceCase,
                _ => RenameCaseTransform.None
            };

            var rule = new RenameRule
            {
                FindText = FindText,
                ReplaceText = ReplaceText,
                UseRegex = UseRegex,
                MatchCase = MatchCase,
                Prefix = Prefix,
                Suffix = Suffix,
                CaseTransform = transform,
                AddNumbering = AddNumbering,
                NumberStart = NumberStart,
                NumberPadding = NumberPadding,
                NewExtension = NewExtension
            };

            var preview = _renameEngine.GeneratePreview(files, rule);
            PreviewItems.Clear();
            foreach (var item in preview)
            {
                PreviewItems.Add(item);
            }

            int changedCount = preview.Count(p => p.Status == RenameItemStatus.Renamed);
            int conflictCount = preview.Count(p => p.HasConflict);

            if (conflictCount > 0)
            {
                RenameStatusMessage = $"Warning: {conflictCount} naming conflict(s) detected. Fix conflicts before executing.";
                CanExecuteRename = false;
            }
            else
            {
                RenameStatusMessage = $"Ready: {changedCount} file(s) will be renamed. 0 conflicts.";
                CanExecuteRename = changedCount > 0;
            }
        }
        catch (Exception ex)
        {
            RenameStatusMessage = $"Error previewing files: {ex.Message}";
            CanExecuteRename = false;
        }
    }

    [RelayCommand]
    public async Task ExecuteRenameAsync()
    {
        if (!CanExecuteRename || PreviewItems.Count == 0) return;

        IsRenameBusy = true;
        RenameStatusMessage = "Executing batch rename...";

        try
        {
            var result = await _renameEngine.ExecuteRenameAsync(PreviewItems.ToList());
            if (result.Success)
            {
                LastUndoManifestJson = result.UndoPayloadJson;
                RenameStatusMessage = $"Success: {result.Message}";

                // Audit log
                await _auditRepository.InsertAsync(new AuditEntry
                {
                    ModuleId = "files_bulk_rename",
                    ActionId = WinForge.Core.Actions.FileUndoActions.Rename,
                    Target = RenameFolderPath,
                    DetailsJson = $"{{\"count\": {result.AffectedCount}}}",
                    RiskLevel = ActionRisk.Review,
                    IsUndoable = true,
                    UndoDataJson = result.UndoPayloadJson,
                    Status = "Success"
                });

                RefreshRenamePreview();
            }
            else
            {
                RenameStatusMessage = $"Failed: {result.ErrorMessage}";
            }
        }
        catch (Exception ex)
        {
            RenameStatusMessage = $"Error executing rename: {ex.Message}";
        }
        finally
        {
            IsRenameBusy = false;
        }
    }

    [RelayCommand]
    public async Task UndoRenameAsync()
    {
        if (string.IsNullOrEmpty(LastUndoManifestJson)) return;

        IsRenameBusy = true;
        RenameStatusMessage = "Reverting previous rename operations...";

        try
        {
            var result = await _renameEngine.UndoRenameAsync(LastUndoManifestJson);
            if (result.Success)
            {
                RenameStatusMessage = $"Reverted: {result.Message}";
                LastUndoManifestJson = null;

                // Audit log
                await _auditRepository.InsertAsync(new AuditEntry
                {
                    ModuleId = "files_bulk_rename",
                    ActionId = "rename_undo",
                    Target = RenameFolderPath,
                    DetailsJson = $"{{\"count\": {result.AffectedCount}}}",
                    RiskLevel = ActionRisk.Review,
                    IsUndoable = false,
                    Status = "Success"
                });

                RefreshRenamePreview();
            }
            else
            {
                RenameStatusMessage = $"Failed undo: {result.ErrorMessage}";
            }
        }
        catch (Exception ex)
        {
            RenameStatusMessage = $"Error reverting: {ex.Message}";
        }
        finally
        {
            IsRenameBusy = false;
        }
    }

    #endregion

    #region Duplicate Finder State

    [ObservableProperty]
    private string _duplicateScanPath = string.Empty;

    [ObservableProperty]
    private bool _isDuplicateScanning;

    [ObservableProperty]
    private string _duplicateScanProgress = "Ready to scan.";

    [ObservableProperty]
    private ObservableCollection<DuplicateGroup> _duplicateGroups = new();

    [ObservableProperty]
    private string _totalWastedSpaceText = "0 B";

    [ObservableProperty]
    private int _duplicateGroupsCount;

    [ObservableProperty]
    private bool _hasDuplicates;

    [RelayCommand]
    public async Task ScanDuplicatesAsync()
    {
        if (string.IsNullOrWhiteSpace(DuplicateScanPath) || !Directory.Exists(DuplicateScanPath))
        {
            DuplicateScanProgress = "Please choose a valid directory to scan.";
            return;
        }

        IsDuplicateScanning = true;
        DuplicateScanProgress = "Scanning directory hierarchy...";
        DuplicateGroups.Clear();

        try
        {
            var progress = new Progress<(int count, string file)>(p =>
            {
                DuplicateScanProgress = $"Analyzed {p.count} files... {p.file}";
            });

            var options = new DuplicateScanOptions
            {
                RootDirectories = new() { DuplicateScanPath },
                MinFileSizeBytes = 1024,
                IncludeSubdirectories = true
            };

            var groups = await _duplicateDetector.ScanDuplicatesAsync(options, progress);

            // Preselect all but the oldest copy before the list is shown
            _duplicateDetector.ApplySelectionPolicy(groups, DuplicateSelectionPolicy.KeepOldest);

            DuplicateGroups.Clear();
            long totalWasted = 0;
            foreach (var g in groups)
            {
                DuplicateGroups.Add(g);
                totalWasted += g.WastedBytes;
            }

            DuplicateGroupsCount = groups.Count;
            HasDuplicates = groups.Count > 0;
            TotalWastedSpaceText = FormatBytes(totalWasted);

            DuplicateScanProgress = groups.Count > 0
                ? $"Found {groups.Count} sets of duplicate files ({TotalWastedSpaceText} reclaimable space)."
                : "No duplicate files found in selected directory.";
        }
        catch (Exception ex)
        {
            DuplicateScanProgress = $"Scan failed: {ex.Message}";
        }
        finally
        {
            IsDuplicateScanning = false;
        }
    }

    [RelayCommand]
    public void ApplyKeepOldestPolicy()
    {
        if (DuplicateGroups.Count == 0) return;
        _duplicateDetector.ApplySelectionPolicy(DuplicateGroups.ToList(), DuplicateSelectionPolicy.KeepOldest);
        // Trigger UI collection refresh
        OnPropertyChanged(nameof(DuplicateGroups));
    }

    [RelayCommand]
    public void ApplyKeepNewestPolicy()
    {
        if (DuplicateGroups.Count == 0) return;
        _duplicateDetector.ApplySelectionPolicy(DuplicateGroups.ToList(), DuplicateSelectionPolicy.KeepNewest);
        OnPropertyChanged(nameof(DuplicateGroups));
    }

    [RelayCommand]
    public async Task DeleteDuplicatesAsync()
    {
        if (DuplicateGroups.Count == 0) return;

        var preview = _duplicateDetector.GenerateDeletionPreview(DuplicateGroups.ToList());
        if (preview.AffectedItems.Count == 0)
        {
            DuplicateScanProgress = "No duplicate files are selected.";
            return;
        }

        if (!await _confirmation.ConfirmAsync(preview, "Move to Recycle Bin"))
        {
            DuplicateScanProgress = "Cancelled. Nothing was deleted.";
            return;
        }

        ActionResult result;
        IsDuplicateScanning = true;
        DuplicateScanProgress = "Checking and removing duplicates...";
        try
        {
            result = await _duplicateDetector.DeleteSelectedDuplicatesAsync(DuplicateGroups.ToList(), moveToRecycleBin: true);

            await _auditRepository.InsertAsync(new AuditEntry
            {
                ModuleId = "files_duplicates",
                ActionId = "duplicate_delete",
                Target = DuplicateScanPath,
                DetailsJson = $"{{\"deleted\": {result.AffectedCount}}}",
                RiskLevel = ActionRisk.Review,
                IsUndoable = false, // Restored from the Recycle Bin, not from here
                Status = result.Success ? "Success" : "Failed"
            });
        }
        catch (Exception ex)
        {
            result = ActionResult.Fail($"Delete failed: {ex.Message}");
        }
        finally
        {
            IsDuplicateScanning = false;
        }

        // Refresh the list, but keep the outcome on screen.
        if (result.Success) await ScanDuplicatesAsync();
        DuplicateScanProgress = result.Message;
    }

    #endregion

    #region File Checksum & Hash Verifier State

    [ObservableProperty]
    private string _checksumFilePath = string.Empty;

    [ObservableProperty]
    private string _expectedHash = string.Empty;

    [ObservableProperty]
    private string _md5Hash = string.Empty;

    [ObservableProperty]
    private string _sha1Hash = string.Empty;

    [ObservableProperty]
    private string _sha256Hash = string.Empty;

    [ObservableProperty]
    private string _sha512Hash = string.Empty;

    [ObservableProperty]
    private string _checksumFileInfoText = string.Empty;

    [ObservableProperty]
    private string _checksumStatusMessage = "Select a file to compute cryptographic hashes.";

    [ObservableProperty]
    private bool _isChecksumComputing;

    [ObservableProperty]
    private double _checksumProgressValue;

    [ObservableProperty]
    private bool _hasComputedHashes;

    [ObservableProperty]
    private bool _hasVerificationResult;

    [ObservableProperty]
    private bool _isHashMatched;

    [ObservableProperty]
    private string _verificationMessage = string.Empty;

    [RelayCommand]
    public async Task ComputeChecksumsAsync()
    {
        if (string.IsNullOrWhiteSpace(ChecksumFilePath) || !File.Exists(ChecksumFilePath))
        {
            ChecksumStatusMessage = "Please specify a valid, existing file path.";
            return;
        }

        IsChecksumComputing = true;
        HasComputedHashes = false;
        HasVerificationResult = false;
        ChecksumProgressValue = 0;
        ChecksumStatusMessage = "Computing MD5, SHA-1, SHA-256, and SHA-512 hashes...";

        try
        {
            var progress = new Progress<double>(pct => ChecksumProgressValue = pct);
            var result = await _checksumService.ComputeHashesAsync(ChecksumFilePath, progress);

            Md5Hash = result.Md5;
            Sha1Hash = result.Sha1;
            Sha256Hash = result.Sha256;
            Sha512Hash = result.Sha512;
            ChecksumFileInfoText = $"{result.FileName} ({result.FormattedSize}) — Processed in {result.CalculationTime.TotalMilliseconds:N0} ms";
            ChecksumStatusMessage = "Hash calculation completed.";
            HasComputedHashes = true;

            VerifyExpectedHash();
        }
        catch (Exception ex)
        {
            ChecksumStatusMessage = $"Calculation failed: {ex.Message}";
        }
        finally
        {
            IsChecksumComputing = false;
        }
    }

    [RelayCommand]
    public void VerifyExpectedHash()
    {
        if (string.IsNullOrWhiteSpace(ExpectedHash))
        {
            HasVerificationResult = false;
            return;
        }

        if (!HasComputedHashes)
        {
            HasVerificationResult = false;
            return;
        }

        bool matchMd5 = _checksumService.VerifyHash(Md5Hash, ExpectedHash);
        bool matchSha1 = _checksumService.VerifyHash(Sha1Hash, ExpectedHash);
        bool matchSha256 = _checksumService.VerifyHash(Sha256Hash, ExpectedHash);
        bool matchSha512 = _checksumService.VerifyHash(Sha512Hash, ExpectedHash);

        if (matchMd5 || matchSha1 || matchSha256 || matchSha512)
        {
            IsHashMatched = true;
            string matchedAlgo = matchSha256 ? "SHA-256" : (matchSha1 ? "SHA-1" : (matchMd5 ? "MD5" : "SHA-512"));
            VerificationMessage = $"MATCH CONFIRMED! Hash verified against {matchedAlgo}. File integrity is authentic and untampered.";
            HasVerificationResult = true;
        }
        else
        {
            IsHashMatched = false;
            VerificationMessage = "MISMATCH! The supplied expected hash does not match any computed hash (MD5, SHA-1, SHA-256, SHA-512).";
            HasVerificationResult = true;
        }
    }

    #endregion

    #region Smart File Organizer State

    [ObservableProperty]
    private string _organizerFolderPath = string.Empty;

    [ObservableProperty]
    private int _selectedStrategyIndex = 0; // 0: By Category, 1: By Extension, 2: By Date

    [ObservableProperty]
    private bool _organizerIncludeSubdirectories;

    [ObservableProperty]
    private bool _isOrganizerBusy;

    [ObservableProperty]
    private string _organizerStatusMessage = "Select target folder and click 'Preview Organization'.";

    [ObservableProperty]
    private ObservableCollection<PlannedFileMove> _organizerPreviewMoves = new();

    [ObservableProperty]
    private bool _hasOrganizerPreview;

    [ObservableProperty]
    private string _organizerSummaryText = string.Empty;

    [ObservableProperty]
    private string? _lastOrganizerManifest;

    [ObservableProperty]
    private bool _canUndoOrganizer;

    private OrganizationPreview? _currentPreview;

    [RelayCommand]
    public async Task PreviewOrganizerAsync()
    {
        if (string.IsNullOrWhiteSpace(OrganizerFolderPath) || !Directory.Exists(OrganizerFolderPath))
        {
            OrganizerStatusMessage = "Please specify a valid folder path to organize.";
            return;
        }

        IsOrganizerBusy = true;
        OrganizerStatusMessage = "Scanning files and calculating destinations...";
        OrganizerPreviewMoves.Clear();
        HasOrganizerPreview = false;

        try
        {
            var strategy = SelectedStrategyIndex switch
            {
                1 => OrganizationStrategy.ByExtension,
                2 => OrganizationStrategy.ByCreationYearMonth,
                _ => OrganizationStrategy.ByCategory
            };

            _currentPreview = await _organizerService.PreviewOrganizationAsync(
                OrganizerFolderPath,
                strategy,
                OrganizerIncludeSubdirectories);

            foreach (var move in _currentPreview.PlannedMoves)
            {
                OrganizerPreviewMoves.Add(move);
            }

            HasOrganizerPreview = _currentPreview.PlannedMoves.Count > 0;
            OrganizerSummaryText = $"Planned: {_currentPreview.TotalFiles:N0} files ({_currentPreview.FormattedTotalSize}) to organize.";
            OrganizerStatusMessage = HasOrganizerPreview
                ? $"Ready to organize {_currentPreview.TotalFiles} file(s). Review destinations below."
                : "Folder is already organized or contains no loose files.";
        }
        catch (Exception ex)
        {
            OrganizerStatusMessage = $"Preview error: {ex.Message}";
        }
        finally
        {
            IsOrganizerBusy = false;
        }
    }

    [RelayCommand]
    public async Task ExecuteOrganizerAsync()
    {
        if (_currentPreview == null || _currentPreview.PlannedMoves.Count == 0) return;

        IsOrganizerBusy = true;
        OrganizerStatusMessage = "Moving files into organized category folders...";

        try
        {
            var result = await _organizerService.ExecuteOrganizationAsync(_currentPreview);
            if (result.Success)
            {
                LastOrganizerManifest = result.ManifestPath;
                CanUndoOrganizer = !string.IsNullOrEmpty(LastOrganizerManifest);
                OrganizerStatusMessage = $"Success! {result.Message}";

                await _auditRepository.InsertAsync(new AuditEntry
                {
                    ModuleId = "files_organizer",
                    ActionId = WinForge.Core.Actions.FileUndoActions.Organize,
                    Target = OrganizerFolderPath,
                    DetailsJson = $"{{\"moved\": {result.FilesMoved}}}",
                    RiskLevel = ActionRisk.Review,
                    IsUndoable = true,
                    UndoDataJson = result.ManifestPath,
                    Status = "Success"
                });

                // Clear preview list
                OrganizerPreviewMoves.Clear();
                HasOrganizerPreview = false;
            }
            else
            {
                OrganizerStatusMessage = $"Failed: {result.Message}";
            }
        }
        catch (Exception ex)
        {
            OrganizerStatusMessage = $"Execution error: {ex.Message}";
        }
        finally
        {
            IsOrganizerBusy = false;
        }
    }

    [RelayCommand]
    public async Task UndoOrganizerAsync()
    {
        if (string.IsNullOrEmpty(LastOrganizerManifest)) return;

        IsOrganizerBusy = true;
        OrganizerStatusMessage = "Reverting files back to original positions...";

        try
        {
            var result = await _organizerService.UndoOrganizationAsync(LastOrganizerManifest);
            if (result.Success)
            {
                OrganizerStatusMessage = $"Undo complete: {result.Message}";
                LastOrganizerManifest = null;
                CanUndoOrganizer = false;

                await _auditRepository.InsertAsync(new AuditEntry
                {
                    ModuleId = "files_organizer",
                    ActionId = "organize_undo",
                    Target = OrganizerFolderPath,
                    DetailsJson = $"{{\"restored\": {result.AffectedCount}}}",
                    RiskLevel = ActionRisk.Review,
                    IsUndoable = false,
                    Status = "Success"
                });
            }
            else
            {
                OrganizerStatusMessage = $"Undo failed: {result.ErrorMessage}";
            }
        }
        catch (Exception ex)
        {
            OrganizerStatusMessage = $"Undo error: {ex.Message}";
        }
        finally
        {
            IsOrganizerBusy = false;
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
