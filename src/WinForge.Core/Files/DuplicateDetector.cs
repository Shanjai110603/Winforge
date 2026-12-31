using System.IO.Hashing;
using WinForge.Common.Enums;
using WinForge.Common.Models;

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

public class DuplicateFileItem
{
    public string FullPath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string DirectoryPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ModifiedAt { get; set; }
    public bool IsSelectedForRemoval { get; set; }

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

    public async Task<IReadOnlyList<DuplicateGroup>> ScanDuplicatesAsync(
        DuplicateScanOptions options,
        IProgress<(int scannedFiles, string currentFile)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var filesByLength = new Dictionary<long, List<string>>();
            int scannedCount = 0;

            var extSet = options.IncludedExtensions != null && options.IncludedExtensions.Count > 0
                ? new HashSet<string>(options.IncludedExtensions.Select(e => e.StartsWith('.') ? e : $".{e}"), StringComparer.OrdinalIgnoreCase)
                : null;

            // Stage 1: Enumerate and group by file length
            foreach (var root in options.RootDirectories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(root)) continue;

                var searchOption = options.IncludeSubdirectories ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

                try
                {
                    var fileEntries = Directory.EnumerateFiles(root, "*", searchOption);
                    foreach (var file in fileEntries)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        scannedCount++;

                        if (scannedCount % 50 == 0)
                        {
                            progress?.Report((scannedCount, Path.GetFileName(file)));
                        }

                        try
                        {
                            var fi = new FileInfo(file);
                            if (fi.Length < options.MinFileSizeBytes) continue;
                            if (options.MaxFileSizeBytes.HasValue && fi.Length > options.MaxFileSizeBytes.Value) continue;
                            if (options.IgnoreHiddenFiles && (fi.Attributes.HasFlag(FileAttributes.Hidden) || fi.Attributes.HasFlag(FileAttributes.System))) continue;
                            if (extSet != null && !extSet.Contains(fi.Extension)) continue;

                            if (!filesByLength.TryGetValue(fi.Length, out var list))
                            {
                                list = new List<string>();
                                filesByLength[fi.Length] = list;
                            }
                            list.Add(file);
                        }
                        catch
                        {
                            // Skip inaccessible or locked files
                        }
                    }
                }
                catch
                {
                    // Skip root access denied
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
            Title = "Duplicate Files Removal",
            Explanation = $"Will safely delete {itemsToDelete.Count} duplicate files, reclaiming {FormatBytes(totalBytesToFree)} of disk space.",
            Risk = ActionRisk.Review,
            IsReversible = true, // Sent to Recycle Bin
            AffectedItems = itemsToDelete.Select(i => i.FullPath).ToList(),
            PotentialSpaceFreedBytes = totalBytesToFree,
            Warnings = new[] { "Files will be moved to the Windows Recycle Bin and can be restored if needed." }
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

        await Task.Run(() =>
        {
            foreach (var item in itemsToDelete)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (File.Exists(item.FullPath))
                    {
                        if (moveToRecycleBin)
                        {
                            // In .NET on Windows, FileSystem.DeleteFile with RecycleOption sends to Recycle Bin
                            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                                item.FullPath,
                                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                        }
                        else
                        {
                            File.Delete(item.FullPath);
                        }

                        deletedCount++;
                        bytesFreed += item.SizeBytes;
                    }
                }
                catch
                {
                    // Skip files locked or in use
                }
            }
        }, cancellationToken);

        return ActionResult.Ok(
            $"Deleted {deletedCount} duplicate files, freeing {FormatBytes(bytesFreed)}.",
            affectedCount: deletedCount,
            isUndoable: moveToRecycleBin);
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
