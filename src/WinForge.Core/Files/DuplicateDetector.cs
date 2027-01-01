using System.ComponentModel;
using System.IO.Hashing;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Safety;

namespace WinForge.Core.Files;

public record DuplicateScanOptions
{
    public List<string> RootDirectories { get; init; } = new();
    public long MinFileSizeBytes { get; init; } = 1024; // 1 KB
    public long? MaxFileSizeBytes { get; init; }
    public List<string>? IncludedExtensions { get; init; }
    public bool IncludeSubdirectories { get; init; } = true;
    public bool IgnoreHiddenFiles { get; init; } = true;
}

public class DuplicateFileItem : INotifyPropertyChanged
{
    private bool _isSelectedForRemoval;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string FullPath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string DirectoryPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ModifiedAt { get; set; }
    public bool IsSelectedForRemoval
    {
        get => _isSelectedForRemoval;
        set
        {
            if (_isSelectedForRemoval == value) return;
            _isSelectedForRemoval = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelectedForRemoval)));
        }
    }

    public string FormattedSize => FormatBytes(SizeBytes);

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

public class DuplicateGroup
{
    public string HashHex { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public List<DuplicateFileItem> Items { get; set; } = new();

    public long WastedBytes => Items.Count > 1 ? FileSizeBytes * (Items.Count - 1) : 0;
    public string FormattedWastedBytes => FormatBytes(WastedBytes);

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

public enum DuplicateSelectionPolicy
{
    KeepOldest,
    KeepNewest,
    KeepShortestPath,
    KeepInDirectory
}

public interface IDuplicateDetector
{
    Task<IReadOnlyList<DuplicateGroup>> ScanDuplicatesAsync(
        DuplicateScanOptions options,
        IProgress<(int scannedFiles, string currentFile)>? progress = null,
        CancellationToken cancellationToken = default);

    void ApplySelectionPolicy(IReadOnlyList<DuplicateGroup> groups, DuplicateSelectionPolicy policy, string? preferredDirectory = null);

    ActionPreview GenerateDeletionPreview(IReadOnlyList<DuplicateGroup> groups);

    Task<ActionResult> DeleteSelectedDuplicatesAsync(
        IReadOnlyList<DuplicateGroup> groups,
        bool moveToRecycleBin = true,
        CancellationToken cancellationToken = default);
}

public class DuplicateDetector : IDuplicateDetector
{
    private const int PartialHashBytes = 16 * 1024; // 16 KB

    private readonly IRecycleBin _recycleBin;

    public DuplicateDetector(IRecycleBin? recycleBin = null)
    {
        _recycleBin = recycleBin ?? new WindowsRecycleBin();
    }

    public async Task<IReadOnlyList<DuplicateGroup>> ScanDuplicatesAsync(
        DuplicateScanOptions options,
        IProgress<(int scannedFiles, string currentFile)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var filesByLength = new Dictionary<long, List<string>>();
            int scannedCount = 0;
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var extSet = options.IncludedExtensions != null && options.IncludedExtensions.Count > 0
                ? new HashSet<string>(options.IncludedExtensions.Select(e => e.StartsWith('.') ? e : $".{e}"), StringComparer.OrdinalIgnoreCase)
                : null;

            // Stage 1: Enumerate and group by file length
            foreach (var root in options.RootDirectories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(root)) continue;

                // Links are not followed: the same file reached by two paths is not a duplicate.
                var files = PathGuard.EnumerateFiles(
                    new DirectoryInfo(root),
                    recurse: options.IncludeSubdirectories,
                    shouldEnter: d => !PathGuard.IsProtected(d.FullName) || IsUserFolder(d),
                    cancellationToken: cancellationToken);

                foreach (var fi in files)
                {
                    scannedCount++;
                    if (scannedCount % 50 == 0)
                    {
                        progress?.Report((scannedCount, fi.Name));
                    }

                    try
                    {
                        if (PathGuard.IsCloudOnly(fi)) continue;
                        if (fi.Length < options.MinFileSizeBytes) continue;
                        if (options.MaxFileSizeBytes.HasValue && fi.Length > options.MaxFileSizeBytes.Value) continue;
                        if (options.IgnoreHiddenFiles && (fi.Attributes.HasFlag(FileAttributes.Hidden) || fi.Attributes.HasFlag(FileAttributes.System))) continue;
                        if (extSet != null && !extSet.Contains(fi.Extension)) continue;
                        if (!seenPaths.Add(fi.FullName)) continue; // Overlapping roots

                        if (!filesByLength.TryGetValue(fi.Length, out var list))
                        {
                            list = new List<string>();
                            filesByLength[fi.Length] = list;
                        }
                        list.Add(fi.FullName);
                    }
                    catch (IOException)
                    {
                        // Vanished or locked while scanning
                    }
                }
            }

            // Filter out groups with only 1 file
            var candidateLengthGroups = filesByLength.Where(g => g.Value.Count > 1).ToList();

            // Stage 2: Partial Hash (first 16 KB)
            var partialHashGroups = new Dictionary<string, List<string>>();
            foreach (var group in candidateLengthGroups)
            {
                cancellationToken.ThrowIfCancellationRequested();

                foreach (var filePath in group.Value)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var partialHash = ComputePartialHash(filePath);
                    if (partialHash == null) continue;

                    var key = $"{group.Key}_{partialHash}";
                    if (!partialHashGroups.TryGetValue(key, out var list))
                    {
                        list = new List<string>();
                        partialHashGroups[key] = list;
                    }
                    list.Add(filePath);
                }
            }

            var candidatePartialGroups = partialHashGroups.Where(g => g.Value.Count > 1).ToList();

            // Stage 3: Full Hash
            var duplicateResultGroups = new List<DuplicateGroup>();

            foreach (var candidate in candidatePartialGroups)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var fullHashGroups = new Dictionary<string, List<string>>();

                foreach (var filePath in candidate.Value)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var fullHash = ComputeFullHash(filePath, cancellationToken);
                    if (fullHash == null) continue;

                    if (!fullHashGroups.TryGetValue(fullHash, out var list))
                    {
                        list = new List<string>();
                        fullHashGroups[fullHash] = list;
                    }
                    list.Add(filePath);
                }

                foreach (var match in fullHashGroups.Where(m => m.Value.Count > 1))
                {
                    var fileInfo = new FileInfo(match.Value[0]);
                    var items = match.Value.Select(f =>
                    {
                        var info = new FileInfo(f);
                        return new DuplicateFileItem
                        {
                            FullPath = f,
                            FileName = info.Name,
                            DirectoryPath = info.DirectoryName ?? string.Empty,
                            SizeBytes = info.Length,
                            CreatedAt = info.CreationTimeUtc,
                            ModifiedAt = info.LastWriteTimeUtc,
                            IsSelectedForRemoval = false
                        };
                    }).ToList();

                    duplicateResultGroups.Add(new DuplicateGroup
                    {
                        HashHex = match.Key,
                        FileSizeBytes = fileInfo.Length,
                        Items = items
                    });
                }
            }

            return (IReadOnlyList<DuplicateGroup>)duplicateResultGroups.OrderByDescending(g => g.WastedBytes).ToList();
        }, cancellationToken);
    }

    public void ApplySelectionPolicy(IReadOnlyList<DuplicateGroup> groups, DuplicateSelectionPolicy policy, string? preferredDirectory = null)
    {
        foreach (var group in groups)
        {
            if (group.Items.Count <= 1) continue;

            // Reset selection
            foreach (var item in group.Items) item.IsSelectedForRemoval = false;

            DuplicateFileItem keeper = policy switch
            {
                DuplicateSelectionPolicy.KeepOldest => group.Items.OrderBy(i => i.CreatedAt).First(),
                DuplicateSelectionPolicy.KeepNewest => group.Items.OrderByDescending(i => i.CreatedAt).First(),
                DuplicateSelectionPolicy.KeepShortestPath => group.Items.OrderBy(i => i.FullPath.Length).First(),
                DuplicateSelectionPolicy.KeepInDirectory when !string.IsNullOrEmpty(preferredDirectory) =>
                    group.Items.FirstOrDefault(i => i.FullPath.StartsWith(preferredDirectory, StringComparison.OrdinalIgnoreCase)) ?? group.Items[0],
                _ => group.Items[0]
            };

            // Select all except keeper
            foreach (var item in group.Items)
            {
                if (!ReferenceEquals(item, keeper))
                {
                    item.IsSelectedForRemoval = true;
                }
            }
        }
    }

    public ActionPreview GenerateDeletionPreview(IReadOnlyList<DuplicateGroup> groups)
    {
        var itemsToDelete = groups.SelectMany(g => g.Items).Where(i => i.IsSelectedForRemoval).ToList();
        long totalBytesToFree = itemsToDelete.Sum(i => i.SizeBytes);

        return new ActionPreview
        {
            Title = "Remove duplicate files?",
            Explanation = $"{itemsToDelete.Count} duplicate files ({FormatBytes(totalBytesToFree)}) will be moved to the Recycle Bin. At least one copy of each is kept.",
            Risk = ActionRisk.Review,
            IsReversible = true, // Sent to Recycle Bin
            AffectedItems = itemsToDelete.Select(i => i.FullPath).ToList(),
            PotentialSpaceFreedBytes = totalBytesToFree,
            Warnings = new[] { "You can restore them from the Recycle Bin. Disk space is freed once the bin is emptied." }
        };
    }

    public async Task<ActionResult> DeleteSelectedDuplicatesAsync(
        IReadOnlyList<DuplicateGroup> groups,
        bool moveToRecycleBin = true,
        CancellationToken cancellationToken = default)
    {
        var itemsToDelete = groups.SelectMany(g => g.Items).Where(i => i.IsSelectedForRemoval).ToList();
        if (itemsToDelete.Count == 0)
        {
            return ActionResult.Fail("No duplicate files are currently selected for deletion.");
        }

        int deletedCount = 0;
        long bytesFreed = 0;
        int changedCount = 0;
        int noCopyKeptCount = 0;
        int protectedCount = 0;
        int failedCount = 0;
        string? firstError = null;

        await Task.Run(() =>
        {
            foreach (var group in groups)
            {
                var keepers = group.Items.Where(i => !i.IsSelectedForRemoval && File.Exists(i.FullPath)).ToList();

                foreach (var item in group.Items.Where(i => i.IsSelectedForRemoval))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!File.Exists(item.FullPath)) continue;

                    if (keepers.Count == 0)
                    {
                        noCopyKeptCount++;
                        continue;
                    }

                    if (PathGuard.IsProtected(item.FullPath))
                    {
                        protectedCount++;
                        continue;
                    }

                    try
                    {
                        // The files may have changed since the scan, so compare them again byte by byte.
                        if (!keepers.Any(k => ContentsMatch(k.FullPath, item.FullPath, cancellationToken)))
                        {
                            changedCount++;
                            continue;
                        }

                        PathGuard.ThrowIfKept(item.FullPath);
                        if (moveToRecycleBin) _recycleBin.Recycle(item.FullPath);
                        else File.Delete(item.FullPath);

                        deletedCount++;
                        bytesFreed += item.SizeBytes;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        failedCount++;
                        firstError ??= ex.Message;
                    }
                }
            }
        }, cancellationToken);

        var message = moveToRecycleBin
            ? $"Moved {deletedCount} duplicate files ({FormatBytes(bytesFreed)}) to the Recycle Bin. Empty the bin to free the space."
            : $"Deleted {deletedCount} duplicate files, freeing {FormatBytes(bytesFreed)}.";
        if (noCopyKeptCount > 0) message += $" {noCopyKeptCount} skipped because every copy was selected; leave at least one unticked.";
        if (changedCount > 0) message += $" {changedCount} skipped because they changed since the scan.";
        if (protectedCount > 0) message += $" {protectedCount} skipped because they belong to Windows or an installed program.";
        if (failedCount > 0) message += $" {failedCount} could not be deleted: {firstError}";

        return deletedCount > 0
            ? ActionResult.Ok(message, affectedCount: deletedCount)
            : ActionResult.Fail(message);
    }

    // Documents, Downloads and similar are protected from deletion themselves, but are fine to look inside.
    private static bool IsUserFolder(DirectoryInfo dir) => PathGuard.IsProtectedContainerOnly(dir.FullName);

    internal static bool ContentsMatch(string pathA, string pathB, CancellationToken cancellationToken)
    {
        if (string.Equals(Path.GetFullPath(pathA), Path.GetFullPath(pathB), StringComparison.OrdinalIgnoreCase)) return false;

        using var a = new FileStream(pathA, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var b = new FileStream(pathB, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (a.Length != b.Length) return false;

        var bufferA = new byte[64 * 1024];
        var bufferB = new byte[64 * 1024];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int readA = a.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
            int readB = b.ReadAtLeast(bufferB, bufferB.Length, throwOnEndOfStream: false);
            if (readA != readB || !bufferA.AsSpan(0, readA).SequenceEqual(bufferB.AsSpan(0, readB))) return false;
            if (readA == 0) return true;
        }
    }

    private static string? ComputePartialHash(string filePath)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[PartialHashBytes];
            int read = stream.Read(buffer, 0, buffer.Length);
            if (read <= 0) return null;

            var hash = XxHash64.Hash(buffer.AsSpan(0, read));
            return Convert.ToHexString(hash);
        }
        catch
        {
            return null;
        }
    }

    private static string? ComputeFullHash(string filePath, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var hasher = new XxHash64();
            var buffer = new byte[64 * 1024]; // 64 KB buffer
            int read;

            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                hasher.Append(buffer.AsSpan(0, read));
            }

            return Convert.ToHexString(hasher.GetCurrentHash());
        }
        catch
        {
            return null;
        }
    }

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
