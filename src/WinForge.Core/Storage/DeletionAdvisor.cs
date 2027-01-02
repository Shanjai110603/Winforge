using System.ComponentModel;
using System.Text.RegularExpressions;
using WinForge.Common.Models;
using Microsoft.Win32;
using WinForge.Core.Files;
using WinForge.Core.Safety;

namespace WinForge.Core.Storage;

public enum DeletionVerdict
{
    /// <summary>Recreated automatically, or has no further use.</summary>
    Safe,
    /// <summary>Probably not needed, but only the user can know.</summary>
    Review,
    Keep
}

/// <summary>Where the space of something is freed that must not simply be deleted.</summary>
public enum CleanupPlace { None, Maintenance, MoreWays, WindowsSettings }

/// <summary>One recommendation, always with the reason behind it.</summary>
public class DeletionAdvice : INotifyPropertyChanged
{
    private bool _isSelected;

    /// <summary>For a confirmed second copy: the identical file that must stay.</summary>
    public string? OriginalPath { get; init; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string FullPath { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public bool IsFolder { get; init; }
    public bool IsHidden { get; init; }
    public DateTime? LastUsedUtc { get; init; }
    public DateTime ModifiedUtc { get; init; }
    public DeletionVerdict Verdict { get; init; }
    public string Reason { get; init; } = string.Empty;

    /// <summary>False when the space must be freed another way, which <see cref="Reason"/> then explains.</summary>
    public bool CanRecycle { get; init; }
    public CleanupPlace Place { get; init; }

    public string ActionText => CanRecycle ? "Delete" : Place switch
    {
        CleanupPlace.Maintenance => "Clean up...",
        CleanupPlace.MoreWays => "Free up...",
        CleanupPlace.WindowsSettings => "Windows cleanup",
        _ => string.Empty
    };
    public bool HasReason => Reason.Length > 0;
    public bool HasAction => ActionText.Length > 0;
    public string ActionLabel => $"{ActionText} {Name}";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public string FormattedSize => DeletionAdvisor.FormatBytes(SizeBytes);

    public string VerdictText => Verdict switch
    {
        DeletionVerdict.Safe => "Safe to delete",
        DeletionVerdict.Review => "Check first",
        _ => "Keep"
    };

    public string Details
    {
        get
        {
            var parts = new List<string>();
            if (IsHidden) parts.Add("Hidden");
            if (LastUsedUtc is { } used) parts.Add($"Last used {used.ToLocalTime():yyyy-MM-dd}");
            parts.Add(FullPath);
            return string.Join("  |  ", parts);
        }
    }
}

public record DeletionAdvisorOptions
{
    /// <summary>How long a large file must be unused before it is suggested.</summary>
    public int UnusedDays { get; init; } = 180;
    public long LargeFileBytes { get; init; } = 100L * 1024 * 1024;
}

public class DeletionAdviceReport
{
    /// <summary>False when Windows is set not to record when files are opened. Null if unknown.</summary>
    public bool? AccessIsRecorded { get; init; }

    /// <summary>Safe items first, then Review, then Keep; largest first within each.</summary>
    public IReadOnlyList<DeletionAdvice> Items { get; init; } = Array.Empty<DeletionAdvice>();
    public long SafeBytes { get; init; }
    public long ReviewBytes { get; init; }
    public int FilesChecked { get; init; }
    public int UnreadableFolders { get; init; }
    public int ItemsNotShown { get; init; }

    public string Summary
    {
        get
        {
            var text = $"Checked {FilesChecked:N0} files. Safe to delete: {DeletionAdvisor.FormatBytes(SafeBytes)}. " +
                       $"Check first: {DeletionAdvisor.FormatBytes(ReviewBytes)}.";
            if (ItemsNotShown > 0) text += $" {ItemsNotShown:N0} smaller items are not listed.";
            if (UnreadableFolders > 0) text += $" {UnreadableFolders:N0} folders could not be read.";
            if (AccessIsRecorded == false)
                text += " Windows is not recording when files are opened on this PC, so \"last used\" means last created or changed.";
            return text;
        }
    }
}

public interface IDeletionAdvisor
{
    Task<DeletionAdviceReport> ScanAsync(string rootPath, DeletionAdvisorOptions? options = null, IProgress<string>? progress = null, CancellationToken cancellationToken = default);
    Task<ActionResult> RecycleAsync(IReadOnlyList<DeletionAdvice> items, CancellationToken cancellationToken = default);
}

/// <summary>
/// Recommends what can be deleted. Every verdict comes from a fixed rule, so it can always be
/// explained, and nothing about the user's files leaves the computer. Age alone never makes a file "Safe".
/// </summary>
public class DeletionAdvisor : IDeletionAdvisor
{
    private const long MinimumBytes = 1024 * 1024;
    private const int StaleDownloadDays = 30;
    private const int MaxSuggestions = 1000;
    private const int MaxKept = 50;

    protected record KnownLocation(string Path, string Name, DeletionVerdict Verdict, string Reason, CleanupPlace Place = CleanupPlace.None);

    private static readonly HashSet<string> IrreplaceableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".kdbx", ".kdb", ".pfx", ".p12", ".pem", ".key", ".gpg", ".wallet", ".pst", ".ost",
        ".db", ".sqlite", ".sqlite3", ".mdb", ".accdb", ".mdf", ".ldf"
    };
    private static readonly HashSet<string> VirtualDiskExtensions = new(StringComparer.OrdinalIgnoreCase) { ".vhdx", ".vhd", ".vmdk", ".vdi", ".qcow2" };
    private static readonly HashSet<string> BrowserPartialExtensions = new(StringComparer.OrdinalIgnoreCase) { ".crdownload", ".opdownload", ".partial" };
    private static readonly HashSet<string> OtherPartialExtensions = new(StringComparer.OrdinalIgnoreCase) { ".part", ".download", ".!ut", ".!qb" };
    private static readonly HashSet<string> InstallerExtensions = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".iso" };
    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".7z", ".rar" };
    private static readonly Regex NumberedCopy = new(@"^(?<name>.+?) ?\(\d{1,2}\)$", RegexOptions.Compiled);

    private readonly IRecycleBin _recycleBin;

    public DeletionAdvisor(IRecycleBin? recycleBin = null)
    {
        _recycleBin = recycleBin ?? new WindowsRecycleBin();
    }

    protected virtual string DownloadsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <summary>Well-known space users. They are only measured: each has its own proper way to be cleaned.</summary>
    protected virtual IReadOnlyList<KnownLocation> GetKnownLocations()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var drive = Path.GetPathRoot(windows) ?? string.Empty;
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        const string windowsCleanup = "Remove it in Windows Settings > System > Storage > Temporary files.";

        var list = new List<KnownLocation>
        {
            new(Path.Combine(drive, "Windows.old"), "Previous Windows version", DeletionVerdict.Review, "Only needed to go back to the previous Windows version, and it may still hold old personal files. " + windowsCleanup, CleanupPlace.WindowsSettings),
            new(Path.Combine(drive, "$WINDOWS.~BT"), "Windows upgrade files", DeletionVerdict.Review, "Left over from a Windows upgrade. " + windowsCleanup, CleanupPlace.WindowsSettings),
            new(Path.Combine(windows, "MEMORY.DMP"), "Windows crash dump", DeletionVerdict.Safe, "Only useful for investigating a past crash. Remove it with Disk Cleanup as administrator.", CleanupPlace.WindowsSettings),
            new(Path.Combine(windows, "SoftwareDistribution", "Download"), "Windows Update downloads", DeletionVerdict.Safe, "Windows downloads these again if needed. " + windowsCleanup, CleanupPlace.WindowsSettings),
            new(Path.Combine(windows, "Installer"), "Windows Installer cache", DeletionVerdict.Keep, "Needed to update and uninstall your programs. Deleting it breaks them."),
            new(Path.Combine(common, "Package Cache"), "Program installer cache", DeletionVerdict.Keep, "Needed to repair and uninstall your programs."),
            new(Path.Combine(local, "CrashDumps"), "App crash dumps", DeletionVerdict.Safe, "Only useful for investigating past crashes. Clean it on the System Maintenance page.", CleanupPlace.Maintenance),
            new(Path.Combine(local, "npm-cache"), "npm cache", DeletionVerdict.Safe, "Downloads again when needed. Clean it under \"More ways to free space\" on this page.", CleanupPlace.MoreWays),
            new(Path.Combine(local, "pip", "Cache"), "pip cache", DeletionVerdict.Safe, "Downloads again when needed. Clean it under \"More ways to free space\" on this page.", CleanupPlace.MoreWays),
            new(Path.Combine(user, ".nuget", "packages"), "NuGet packages", DeletionVerdict.Safe, "Downloads again when needed. Clean it under \"More ways to free space\" on this page.", CleanupPlace.MoreWays),
            new(Path.Combine(user, ".gradle", "caches"), "Gradle cache", DeletionVerdict.Safe, "Downloads again on the next build. Close Android Studio, then delete this folder."),
            new(Path.Combine(user, ".android", "avd"), "Android emulators", DeletionVerdict.Review, "Each virtual device holds its own apps and data. Remove unused ones in Android Studio."),
            new(Path.Combine(user, ".ollama", "models"), "Ollama AI models", DeletionVerdict.Review, "Can be downloaded again. Run: ollama list, then ollama rm <model>"),
            new(Path.Combine(user, ".cache", "huggingface"), "Hugging Face AI models", DeletionVerdict.Review, "Usually downloadable again. Delete the models you no longer use."),
            new(Path.Combine(local, "Docker"), "Docker data", DeletionVerdict.Review, "Holds images, containers and volumes, which may include databases. Clean it from Docker Desktop."),
            new(Path.Combine(roaming, "Apple Computer", "MobileSync", "Backup"), "iPhone and iPad backups", DeletionVerdict.Review, "May be the only copy of a phone. Delete old backups in iTunes."),
            new(Path.Combine(user, "Apple", "MobileSync", "Backup"), "iPhone and iPad backups", DeletionVerdict.Review, "May be the only copy of a phone. Delete old backups in Apple Devices.")
        };
        if (PathGuard.SafeTempRoot is { } temp)
        {
            list.Add(new(temp, "Temporary files", DeletionVerdict.Safe, "Leftovers from programs. Clean it on the System Maintenance page, which skips recent files.", CleanupPlace.Maintenance));
        }
        return list.Where(k => Path.IsPathFullyQualified(k.Path)).ToList();
    }

    public Task<DeletionAdviceReport> ScanAsync(string rootPath, DeletionAdvisorOptions? options = null, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            throw new DirectoryNotFoundException($"'{rootPath}' does not exist.");
        }

        return Task.Run(() => Scan(new DirectoryInfo(PathGuard.Normalize(rootPath) + Path.DirectorySeparatorChar), options ?? new(), progress, cancellationToken), cancellationToken);
    }

    private DeletionAdviceReport Scan(DirectoryInfo root, DeletionAdvisorOptions options, IProgress<string>? progress, CancellationToken ct)
    {
        var found = new List<DeletionAdvice>();
        int filesChecked = 0;
        int unreadable = 0;
        var now = DateTime.UtcNow;

        var known = GetKnownLocations()
            .Where(k => PathGuard.IsSameOrUnder(k.Path, root.FullName))
            .ToList();
        var knownPaths = known.Select(k => k.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        known.RemoveAll(k => PathGuard.IsKept(k.Path));
        foreach (var location in known)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(location.Path);
            var size = File.Exists(location.Path) ? new FileInfo(location.Path).Length
                : Directory.Exists(location.Path) ? Measure(new DirectoryInfo(location.Path)) : 0;
            if (size < MinimumBytes) continue;
            found.Add(new DeletionAdvice
            {
                FullPath = location.Path,
                Name = location.Name,
                SizeBytes = size,
                IsFolder = true,
                Verdict = location.Verdict,
                Reason = location.Reason,
                Place = location.Place
            });
        }
        var pending = new Stack<(DirectoryInfo Dir, bool InProgram, bool Hidden)>();
        pending.Push((root, false, false));
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, inProgram, hidden) = pending.Pop();
            progress?.Report(dir.FullName);

            FileSystemInfo[] entries;
            try
            {
                entries = dir.GetFileSystemInfos();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unreadable++;
                continue;
            }

            var files = entries.OfType<FileInfo>().ToList();
            var folders = entries.OfType<DirectoryInfo>().ToList();
            bool inDownloads = PathGuard.IsSameOrUnder(dir.FullName, DownloadsFolder);

            // Programs installed outside Program Files, such as games, are recognised by their libraries.
            inProgram = inProgram || (!inDownloads && !IsRoot(dir) && !PathGuard.IsProtectedContainerOnly(dir.FullName) &&
                                      files.Any(f => f.Extension.Equals(".dll", StringComparison.OrdinalIgnoreCase)));

            foreach (var file in files)
            {
                filesChecked++;
                try
                {
                    if (PathGuard.IsLink(file) || PathGuard.IsCloudOnly(file) || file.Length < MinimumBytes || PathGuard.IsKept(file.FullName)) continue;
                    if (Evaluate(file, files, folders, inProgram, inDownloads, hidden, now, options, ct) is { } advice) found.Add(advice);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Vanished or locked while scanning
                }
            }

            foreach (var folder in folders)
            {
                if (PathGuard.IsLink(folder) || knownPaths.Contains(folder.FullName) || PathGuard.IsKept(folder.FullName)) continue;
                bool folderHidden = hidden || folder.Attributes.HasFlag(FileAttributes.Hidden);

                if (StorageAnalyzer.IsRebuildableFolder(folder))
                {
                    var size = Measure(folder);
                    if (size < MinimumBytes) continue;
                    found.Add(new DeletionAdvice
                    {
                        FullPath = folder.FullName,
                        Name = folder.Name,
                        SizeBytes = size,
                        IsFolder = true,
                        IsHidden = folderHidden,
                        ModifiedUtc = folder.LastWriteTimeUtc,
                        Verdict = DeletionVerdict.Safe,
                        Reason = folder.Name is "__pycache__" or ".pytest_cache"
                            ? "Python's saved copies of compiled code. Python creates them again."
                            : "Build output or downloaded packages. Your build tools create it again from the project beside it.",
                        CanRecycle = true
                    });
                    continue;
                }

                // Dot folders and AppData belong to programs; only the known locations inside are judged.
                if (folder.Name.StartsWith('.') || folder.Name.Equals("AppData", StringComparison.OrdinalIgnoreCase)) continue;
                if (PathGuard.IsProtected(folder.FullName) && !PathGuard.IsProtectedContainerOnly(folder.FullName)) continue;

                pending.Push((folder, inProgram, folderHidden));
            }
        }

        var suggestions = found.Where(f => f.Verdict != DeletionVerdict.Keep)
            .OrderBy(f => f.Verdict).ThenByDescending(f => f.SizeBytes).ToList();
        var kept = found.Where(f => f.Verdict == DeletionVerdict.Keep).OrderByDescending(f => f.SizeBytes);

        return new DeletionAdviceReport
        {
            Items = suggestions.Take(MaxSuggestions).Concat(kept.Take(MaxKept)).ToList(),
            SafeBytes = suggestions.Where(f => f.Verdict == DeletionVerdict.Safe).Sum(f => f.SizeBytes),
            ReviewBytes = suggestions.Where(f => f.Verdict == DeletionVerdict.Review).Sum(f => f.SizeBytes),
            FilesChecked = filesChecked,
            AccessIsRecorded = IsAccessRecorded(),
            UnreadableFolders = unreadable,
            ItemsNotShown = Math.Max(0, suggestions.Count - MaxSuggestions)
        };

        long Measure(DirectoryInfo folder)
        {
            long total = 0;
            foreach (var file in PathGuard.EnumerateFiles(folder, onInaccessible: _ => unreadable++, cancellationToken: ct))
            {
                try { if (!PathGuard.IsCloudOnly(file)) total += file.Length; } catch (IOException) { }
            }
            return total;
        }
    }

    private static bool IsRoot(DirectoryInfo dir) => dir.Parent == null;

    /// <summary>Applies the rules in order, most protective first. Null means there is nothing to say.</summary>
    private static DeletionAdvice? Evaluate(
        FileInfo file, List<FileInfo> siblings, List<DirectoryInfo> folders,
        bool inProgram, bool inDownloads, bool hidden, DateTime now, DeletionAdvisorOptions options, CancellationToken ct)
    {
        var size = file.Length;
        var extension = file.Extension;
        var baseName = Path.GetFileNameWithoutExtension(file.Name);
        // Windows does not always record opening a file, so use the newest date available.
        var lastUsed = new[] { file.CreationTimeUtc, file.LastWriteTimeUtc, file.LastAccessTimeUtc }.Max();
        var unusedDays = (now - lastUsed).TotalDays;
        bool isLarge = size >= options.LargeFileBytes;

        if (file.Name.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase))
            return Advice(DeletionVerdict.Review, "Used by hibernation and Fast Startup. Free it under \"More ways to free space\" on this page.", canRecycle: false, place: CleanupPlace.MoreWays);
        if (file.Attributes.HasFlag(FileAttributes.System))
            return isLarge ? Advice(DeletionVerdict.Keep, "Windows system file.") : null;
        if (IrreplaceableExtensions.Contains(extension) || file.Name.Equals("wallet.dat", StringComparison.OrdinalIgnoreCase))
            return isLarge ? Advice(DeletionVerdict.Keep, "May hold passwords, keys, mail or a database that cannot be recreated.") : null;
        if (inProgram)
            return isLarge ? Advice(DeletionVerdict.Keep, "Part of a program. To free this space, uninstall the program.") : null;
        if (VirtualDiskExtensions.Contains(extension))
            return isLarge ? Advice(DeletionVerdict.Review, "The disk of a virtual machine. Everything inside it goes too, so check it in your virtual machine app.", canRecycle: false) : null;

        if (BrowserPartialExtensions.Contains(extension) && unusedDays >= StaleDownloadDays)
            return Advice(DeletionVerdict.Safe, "A browser download that never finished. It cannot be opened.");
        if (OtherPartialExtensions.Contains(extension) && unusedDays >= StaleDownloadDays)
            return Advice(DeletionVerdict.Review, "Looks like a download that never finished.");
        if (extension.Equals(".dmp", StringComparison.OrdinalIgnoreCase) && unusedDays >= StaleDownloadDays && IsCrashDump(file))
            return Advice(DeletionVerdict.Safe, "A crash dump. Only useful for investigating a past crash.");

        if (ArchiveExtensions.Contains(extension) &&
            folders.Any(f => f.Name.Equals(baseName, StringComparison.OrdinalIgnoreCase) && HasContent(f)))
            return Advice(DeletionVerdict.Review, $"Looks already extracted: the folder \"{baseName}\" is beside it.");
        if (NumberedCopy.Match(baseName) is { Success: true } match &&
            siblings.FirstOrDefault(s => s.Name.Equals(match.Groups["name"].Value + extension, StringComparison.OrdinalIgnoreCase)) is { } original &&
            original.Length == size)
        {
            switch (SameContents(original, file, ct))
            {
                case true:
                    return Advice(DeletionVerdict.Safe, $"Identical to \"{original.Name}\" beside it, which stays. Every byte was compared.", originalPath: original.FullName);
                case null:
                    return Advice(DeletionVerdict.Review, $"Same size as \"{original.Name}\" beside it, but one of them could not be opened to compare.");
            }
        }
        if (inDownloads && InstallerExtensions.Contains(extension) && unusedDays >= StaleDownloadDays)
            return Advice(DeletionVerdict.Review, "An installer or disc image in Downloads. Usually not needed once installed, if you can download it again.");

        if (!isLarge) return null;
        return unusedDays >= options.UnusedDays
            ? Advice(DeletionVerdict.Review, $"Large, and no sign of use for {(int)unusedDays} days. Keep it if it is your only copy.")
            : Advice(DeletionVerdict.Keep, "Large, but used recently.");

        DeletionAdvice Advice(DeletionVerdict verdict, string reason, bool canRecycle = true, string? originalPath = null, CleanupPlace place = CleanupPlace.None) => new()
        {
            FullPath = file.FullName,
            Name = file.Name,
            SizeBytes = size,
            IsHidden = hidden || file.Attributes.HasFlag(FileAttributes.Hidden),
            LastUsedUtc = lastUsed,
            ModifiedUtc = file.LastWriteTimeUtc,
            Verdict = verdict,
            Reason = reason,
            OriginalPath = originalPath,
            Place = place,
            CanRecycle = canRecycle && verdict != DeletionVerdict.Keep
        };
    }

    /// <summary>
    /// For the plain list of largest files. Whether one is still needed only the user knows, but
    /// files that Windows or a program needs cannot be deleted from there.
    /// </summary>
    public static DeletionAdvice DescribeLargeFile(StorageFileItem item)
    {
        var file = new FileInfo(item.FullPath);
        string? blocked;
        long size = item.SizeBytes;
        var modified = item.ModifiedAt;
        try
        {
            size = file.Length;
            modified = file.LastWriteTimeUtc;
            blocked = PathGuard.IsKept(item.FullPath) ? "On your Always keep list."
                : file.Attributes.HasFlag(FileAttributes.System) || PathGuard.IsProtected(item.FullPath) ? "Belongs to Windows or a program."
                : IsInProgram(file) ? "Part of a program. To free this space, uninstall the program."
                : IrreplaceableExtensions.Contains(file.Extension) ? "May hold passwords, keys, mail or a database that cannot be recreated."
                : VirtualDiskExtensions.Contains(file.Extension) ? "The disk of a virtual machine. Remove it in your virtual machine app."
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            blocked = "Could not be opened without administrator rights.";
        }

        return new DeletionAdvice
        {
            FullPath = item.FullPath,
            Name = item.FileName,
            SizeBytes = size,
            ModifiedUtc = modified,
            Verdict = blocked == null ? DeletionVerdict.Review : DeletionVerdict.Keep,
            Reason = blocked ?? string.Empty,
            CanRecycle = blocked == null
        };
    }

    private static bool IsInProgram(FileInfo file)
    {
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        for (var folder = file.Directory; folder != null && !IsRoot(folder); folder = folder.Parent)
        {
            if (PathGuard.IsProtectedContainerOnly(folder.FullName) || PathGuard.IsSameOrUnder(folder.FullName, downloads)) return false;
            if (folder.EnumerateFiles("*.dll").Any()) return true;
        }
        return false;
    }

    private static bool? SameContents(FileInfo a, FileInfo b, CancellationToken ct)
    {
        try { return !PathGuard.IsCloudOnly(a) && DuplicateDetector.ContentsMatch(a.FullName, b.FullName, ct); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool? IsAccessRecorded()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\FileSystem");
            // The lowest bit means disabled; the others say who decided.
            return key?.GetValue("NtfsDisableLastAccessUpdate") is int value ? (value & 1) == 0 : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool HasContent(DirectoryInfo dir)
    {
        try { return dir.EnumerateFileSystemInfos().Any(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // Databases also export to .dmp, so check the signature Windows writes.
    private static bool IsCrashDump(FileInfo file)
    {
        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var header = new byte[4];
        return stream.ReadAtLeast(header, 4, throwOnEndOfStream: false) == 4 &&
               (header.AsSpan().SequenceEqual("MDMP"u8) || header.AsSpan().SequenceEqual("PAGE"u8));
    }

    public async Task<ActionResult> RecycleAsync(IReadOnlyList<DeletionAdvice> items, CancellationToken cancellationToken = default)
    {
        int recycled = 0;
        long bytes = 0;
        int failed = 0;
        string? firstError = null;

        var selected = items.Where(i => i.IsSelected).ToList();
        var selectedPaths = selected.Select(i => i.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);

        await Task.Run(() =>
        {
            foreach (var item in selected)
            {
                if (cancellationToken.IsCancellationRequested) break;
                try
                {
                    if (item.OriginalPath != null && selectedPaths.Contains(item.OriginalPath))
                        throw new IOException($"'{item.FullPath}' was kept because its original was also ticked.");
                    EnsureStillValid(item);
                    _recycleBin.Recycle(item.FullPath);
                    recycled++;
                    bytes += item.SizeBytes;
                }
                catch (Exception ex)
                {
                    failed++;
                    firstError ??= ex.Message;
                }
            }
        }, CancellationToken.None);

        var message = $"Moved {recycled} items ({FormatBytes(bytes)}) to the Recycle Bin. Empty the bin to free the space.";
        if (recycled == 0) message = "Nothing was deleted.";
        if (failed > 0) message += $" {failed} skipped: {firstError}";
        return recycled > 0 ? ActionResult.Ok(message, affectedCount: recycled) : ActionResult.Fail(message);
    }

    // Time passes between the scan and the click, so check again.
    private static void EnsureStillValid(DeletionAdvice item)
    {
        if (!item.CanRecycle || item.Verdict == DeletionVerdict.Keep || PathGuard.IsProtected(item.FullPath))
            throw new IOException($"'{item.FullPath}' must not be deleted here.");
        PathGuard.ThrowIfKept(item.FullPath);

        if (item.IsFolder)
        {
            if (!StorageAnalyzer.IsRebuildableFolder(new DirectoryInfo(item.FullPath)))
                throw new IOException($"'{item.FullPath}' is gone or no longer a build folder.");
            return;
        }

        var file = new FileInfo(item.FullPath);
        if (!file.Exists || PathGuard.IsLink(file) || file.Length != item.SizeBytes || file.LastWriteTimeUtc != item.ModifiedUtc)
            throw new IOException($"'{item.FullPath}' changed since the scan.");
        if (item.OriginalPath != null && !(File.Exists(item.OriginalPath) && DuplicateDetector.ContentsMatch(item.OriginalPath, item.FullPath, CancellationToken.None)))
            throw new IOException($"'{item.FullPath}' was kept because its original is gone or changed.");
    }

    public static string FormatBytes(long bytes)
    {
        string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
        int i = 0;
        double number = bytes;
        while (number >= 1024 && i < suffixes.Length - 1)
        {
            number /= 1024;
            i++;
        }
        return $"{number:0.#} {suffixes[i]}";
    }
}
