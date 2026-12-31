using System.Collections.Concurrent;
using WinForge.Common.Enums;
using WinForge.Common.Models;

namespace WinForge.Core.Storage;

public class StorageNode
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public long TotalSizeBytes { get; set; }
    public int FileCount { get; set; }
    public int DirectoryCount { get; set; }
    public double PercentageOfParent { get; set; }
    public List<StorageNode> Children { get; set; } = new();

    public string FormattedSize => FormatBytes(TotalSizeBytes);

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

public record StorageFileItem(string FullPath, string FileName, string Extension, long SizeBytes, DateTime ModifiedAt)
{
    public string FormattedSize
    {
        get
        {
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            int counter = 0;
            decimal number = SizeBytes;
            while (Math.Round(number / 1024) >= 1)
            {
                number /= 1024;
                counter++;
            }
            return $"{number:n1} {suffixes[counter]}";
        }
    }
}

public record StorageCategorySummary(string CategoryName, long TotalBytes, int FileCount, string ColorHex)
{
    public double PercentageOfTotal { get; init; }
    public string FormattedSize
    {
        get
        {
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            int counter = 0;
            decimal number = TotalBytes;
            while (Math.Round(number / 1024) >= 1)
            {
                number /= 1024;
                counter++;
            }
            return $"{number:n1} {suffixes[counter]}";
        }
    }
}

public record DeveloperJunkItem(string FullPath, string FolderName, long SizeBytes)
{
    public string FormattedSize
    {
        get
        {
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            int counter = 0;
            decimal number = SizeBytes;
            while (Math.Round(number / 1024) >= 1)
            {
                number /= 1024;
                counter++;
            }
            return $"{number:n1} {suffixes[counter]}";
        }
    }
}

public class StorageScanResult
{
    public string RootPath { get; set; } = string.Empty;
    public long TotalSizeBytes { get; set; }
    public int TotalFileCount { get; set; }
    public int TotalDirectoryCount { get; set; }
    public TimeSpan ScanDuration { get; set; }
    public StorageNode? RootNode { get; set; }
    public List<StorageFileItem> TopLargestFiles { get; set; } = new();
    public List<StorageCategorySummary> Categories { get; set; } = new();
    public List<DeveloperJunkItem> DeveloperJunkFolders { get; set; } = new();

    public string FormattedTotalSize
    {
        get
        {
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            int counter = 0;
            decimal number = TotalSizeBytes;
            while (Math.Round(number / 1024) >= 1)
            {
                number /= 1024;
                counter++;
            }
            return $"{number:n1} {suffixes[counter]}";
        }
    }
}

public interface IStorageAnalyzer
{
    Task<StorageScanResult> AnalyzeDirectoryAsync(
        string rootPath,
        int maxDepth = 4,
        IProgress<(int scannedFiles, string currentPath)>? progress = null,
        CancellationToken cancellationToken = default);

    Task<ActionResult> CleanDeveloperJunkAsync(
        IReadOnlyList<DeveloperJunkItem> items,
        CancellationToken cancellationToken = default);
}

public class StorageAnalyzer : IStorageAnalyzer
{
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm" };
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a" };
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".svg", ".ico", ".raw", ".psd" };
    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".7z", ".rar", ".tar", ".gz", ".iso", ".exe", ".msi" };
    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".docx", ".doc", ".xlsx", ".xls", ".pptx", ".txt", ".md", ".csv" };
    private static readonly HashSet<string> DevJunkFolderNames = new(StringComparer.OrdinalIgnoreCase) { "node_modules", ".vs", "bin", "obj", ".gradle", ".cargo", "target", ".nuget", ".pytest_cache", "__pycache__" };

    public async Task<StorageScanResult> AnalyzeDirectoryAsync(
        string rootPath,
        int maxDepth = 4,
        IProgress<(int scannedFiles, string currentPath)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();

            if (!Directory.Exists(rootPath))
            {
                throw new DirectoryNotFoundException($"Directory '{rootPath}' does not exist.");
            }

            int scannedFiles = 0;
            var largestFiles = new ConcurrentBag<StorageFileItem>();
            var devJunkFolders = new ConcurrentBag<DeveloperJunkItem>();

            var categorySizes = new ConcurrentDictionary<string, (long bytes, int count)>();
            categorySizes["Videos"] = (0, 0);
            categorySizes["Images"] = (0, 0);
            categorySizes["Documents"] = (0, 0);
            categorySizes["Archives"] = (0, 0);
            categorySizes["Audio"] = (0, 0);
            categorySizes["Developer & Code"] = (0, 0);
            categorySizes["Other"] = (0, 0);

            var rootNode = ScanDirectoryRecursive(
                new DirectoryInfo(rootPath),
                currentDepth: 0,
                maxDepth: maxDepth,
                ref scannedFiles,
                largestFiles,
                devJunkFolders,
                categorySizes,
                progress,
                cancellationToken);

            sw.Stop();

            // Calculate parent percentages
            CalculatePercentages(rootNode, rootNode.TotalSizeBytes);

            // Compute top 50 largest files
            var topFiles = largestFiles
                .OrderByDescending(f => f.SizeBytes)
                .Take(50)
                .ToList();

            // Compute category summaries
            long totalBytes = rootNode.TotalSizeBytes > 0 ? rootNode.TotalSizeBytes : 1;
            var categoryColors = new Dictionary<string, string>
            {
                ["Videos"] = "#6366F1",        // Indigo
                ["Images"] = "#EC4899",        // Pink
                ["Documents"] = "#3B82F6",     // Blue
                ["Archives"] = "#F59E0B",      // Amber
                ["Audio"] = "#8B5CF6",         // Purple
                ["Developer & Code"] = "#10B981", // Emerald
                ["Other"] = "#6B7280"          // Gray
            };

            var categories = categorySizes.Select(kvp => new StorageCategorySummary(
                kvp.Key,
                kvp.Value.bytes,
                kvp.Value.count,
                categoryColors.TryGetValue(kvp.Key, out var c) ? c : "#94A3B8")
            {
                PercentageOfTotal = Math.Round((double)kvp.Value.bytes / totalBytes * 100, 1)
            })
            .OrderByDescending(c => c.TotalBytes)
            .ToList();

            return new StorageScanResult
            {
                RootPath = rootPath,
                TotalSizeBytes = rootNode.TotalSizeBytes,
                TotalFileCount = rootNode.FileCount,
                TotalDirectoryCount = rootNode.DirectoryCount,
                ScanDuration = sw.Elapsed,
                RootNode = rootNode,
                TopLargestFiles = topFiles,
                Categories = categories,
                DeveloperJunkFolders = devJunkFolders.OrderByDescending(d => d.SizeBytes).ToList()
            };
        }, cancellationToken);
    }

    private StorageNode ScanDirectoryRecursive(
        DirectoryInfo dir,
        int currentDepth,
        int maxDepth,
        ref int scannedFiles,
        ConcurrentBag<StorageFileItem> largestFiles,
        ConcurrentBag<DeveloperJunkItem> devJunkFolders,
        ConcurrentDictionary<string, (long bytes, int count)> categorySizes,
        IProgress<(int scannedFiles, string currentPath)>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var node = new StorageNode
        {
            Name = dir.Name,
            FullPath = dir.FullName
        };

        long localSize = 0;
        int localFileCount = 0;
        int localDirCount = 0;

        // Check if current directory is a developer junk directory
        bool isDevJunk = DevJunkFolderNames.Contains(dir.Name);

        // 1. Enumerate files in this directory
        try
        {
            foreach (var fi in dir.EnumerateFiles())
            {
                cancellationToken.ThrowIfCancellationRequested();

                localSize += fi.Length;
                localFileCount++;
                scannedFiles++;

                if (scannedFiles % 100 == 0)
                {
                    progress?.Report((scannedFiles, dir.FullName));
                }

                // Collect file for largest files list if > 10MB
                if (fi.Length > 10 * 1024 * 1024)
                {
                    largestFiles.Add(new StorageFileItem(fi.FullName, fi.Name, fi.Extension, fi.Length, fi.LastWriteTimeUtc));
                }

                // Categorize
                var ext = fi.Extension;
                string cat = "Other";

                if (isDevJunk)
                {
                    cat = "Developer & Code";
                }
                else if (VideoExtensions.Contains(ext)) cat = "Videos";
                else if (AudioExtensions.Contains(ext)) cat = "Audio";
                else if (ImageExtensions.Contains(ext)) cat = "Images";
                else if (ArchiveExtensions.Contains(ext)) cat = "Archives";
                else if (DocumentExtensions.Contains(ext)) cat = "Documents";

                categorySizes.AddOrUpdate(cat,
                    (fi.Length, 1),
                    (_, existing) => (existing.bytes + fi.Length, existing.count + 1));
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (DirectoryNotFoundException) { }
        catch (IOException) { }

        // 2. Enumerate subdirectories
        try
        {
            var subDirs = dir.EnumerateDirectories();
            foreach (var subDir in subDirs)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Skip symbolic links/junctions to prevent infinite recursion
                if (subDir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                localDirCount++;

                var childNode = ScanDirectoryRecursive(
                    subDir,
                    currentDepth + 1,
                    maxDepth,
                    ref scannedFiles,
                    largestFiles,
                    devJunkFolders,
                    categorySizes,
                    progress,
                    cancellationToken);

                localSize += childNode.TotalSizeBytes;
                localFileCount += childNode.FileCount;
                localDirCount += childNode.DirectoryCount;

                // Add to node children only if within maxDepth
                if (currentDepth < maxDepth)
                {
                    node.Children.Add(childNode);
                }
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (DirectoryNotFoundException) { }
        catch (IOException) { }

        node.TotalSizeBytes = localSize;
        node.FileCount = localFileCount;
        node.DirectoryCount = localDirCount;

        // Sort children by size descending
        node.Children.Sort((a, b) => b.TotalSizeBytes.CompareTo(a.TotalSizeBytes));

        // If this folder is developer junk and has size > 1MB, record it
        if (isDevJunk && localSize > 1024 * 1024)
        {
            devJunkFolders.Add(new DeveloperJunkItem(dir.FullName, dir.Name, localSize));
        }

        return node;
    }

    private static void CalculatePercentages(StorageNode node, long parentSize)
    {
        if (parentSize <= 0) return;

        node.PercentageOfParent = Math.Round((double)node.TotalSizeBytes / parentSize * 100, 1);
        foreach (var child in node.Children)
        {
            CalculatePercentages(child, node.TotalSizeBytes);
        }
    }

    public async Task<ActionResult> CleanDeveloperJunkAsync(
        IReadOnlyList<DeveloperJunkItem> items,
        CancellationToken cancellationToken = default)
    {
        if (items.Count == 0)
        {
            return ActionResult.Fail("No developer junk folders specified.");
        }

        int cleanedCount = 0;
        long bytesFreed = 0;

        await Task.Run(() =>
        {
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (Directory.Exists(item.FullPath))
                    {
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                            item.FullPath,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

                        cleanedCount++;
                        bytesFreed += item.SizeBytes;
                    }
                }
                catch
                {
                    // Skip if locked
                }
            }
        }, cancellationToken);

        return ActionResult.Ok(
            $"Cleaned {cleanedCount} developer folders, reclaiming {FormatBytes(bytesFreed)} to Recycle Bin.",
            affectedCount: cleanedCount,
            isUndoable: true);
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
