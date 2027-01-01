using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Safety;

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

    /// <summary>Size of the files directly in this folder, without its subfolders.</summary>
    public long OwnFilesBytes { get; set; }
    public bool IsHidden { get; set; }
    public bool IsUnreadable { get; set; }

    /// <summary>Anything the user should know before acting on the size.</summary>
    public string Note { get; set; } = string.Empty;

    public string Details
    {
        get
        {
            var parts = new List<string>();
            if (IsHidden) parts.Add("Hidden");
            parts.Add(IsUnreadable ? "Could not be read" : $"{FileCount:N0} files");
            if (Note.Length > 0) parts.Add(Note);
            return string.Join("  |  ", parts);
        }
    }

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
    public int UnreadableFolderCount { get; set; }

    /// <summary>OneDrive and similar files that exist only online and take no space here.</summary>
    public int OnlineOnlyFileCount { get; set; }

    /// <summary>Used space according to Windows, when a whole drive was scanned.</summary>
    public long? DriveUsedBytes { get; set; }

    // Folders can be nested far deeper than the default limit allows.
    private static readonly JsonSerializerOptions TransferOptions = new() { MaxDepth = 4096, IgnoreReadOnlyProperties = true };

    public string ToJson() => JsonSerializer.Serialize(this, TransferOptions);
    public static StorageScanResult? FromJson(string json) => JsonSerializer.Deserialize<StorageScanResult>(json, TransferOptions);

    public string Summary
    {
        get
        {
            var text = $"Found {FormattedTotalSize} in {TotalFileCount:N0} files.";
            if (DriveUsedBytes is { } used)
            {
                text += $" Windows reports {DeletionAdvisor.FormatBytes(used)} used on this drive.";
                if (TotalSizeBytes < used)
                    text += $" The other {DeletionAdvisor.FormatBytes(used - TotalSizeBytes)} is in folders that could not be read, restore points and the file system itself.";
                else
                    text += " The scan shows more because Windows lists some of its files in two places and stores others compressed.";
            }
            if (UnreadableFolderCount > 0) text += $" {UnreadableFolderCount:N0} folders could not be read, so their size is missing.";
            if (OnlineOnlyFileCount > 0) text += $" {OnlineOnlyFileCount:N0} online-only files take no space here and count as zero.";
            return text;
        }
    }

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

    /// <summary>Below the first level, smaller folders are counted in the totals but not kept as nodes.</summary>
    private const long MinimumNodeBytes = 1024 * 1024;

    private sealed class ScanCounters
    {
        public int Files;
        public int UnreadableFolders;
        public int OnlineOnlyFiles;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSizeW(string fileName, out uint high);

    /// <summary>Space the file really takes: zero if online only, and less than its length if compressed or sparse.</summary>
    private static long SizeOnDisk(FileInfo file)
    {
        if (PathGuard.IsCloudOnly(file)) return 0;
        if (!OperatingSystem.IsWindows() || (file.Attributes & (FileAttributes.Compressed | FileAttributes.SparseFile)) == 0) return file.Length;

        var low = GetCompressedFileSizeW(file.FullName, out var high);
        if (low == uint.MaxValue && Marshal.GetLastWin32Error() != 0) return file.Length;
        return ((long)high << 32) | low;
    }

    private static string GetNote(string path)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (windows.Length == 0) return string.Empty;
        if (path.Equals(Path.Combine(windows, "WinSxS"), StringComparison.OrdinalIgnoreCase))
            return "Do not delete. The real size is smaller: most files are shared with the rest of Windows";
        if (path.Equals(Path.Combine(windows, "Installer"), StringComparison.OrdinalIgnoreCase))
            return "Do not delete. Needed to update and uninstall programs";
        return string.Empty;
    }

    private static long? GetDriveUsedBytes(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            if (!OperatingSystem.IsWindows() || !full.Equals(Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase)) return null;
            var drive = new DriveInfo(full);
            return drive.TotalSize - drive.TotalFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private readonly IRecycleBin _recycleBin;

    public StorageAnalyzer(IRecycleBin? recycleBin = null)
    {
        _recycleBin = recycleBin ?? new WindowsRecycleBin();
    }

    /// <summary>
    /// True only for folders a build tool will recreate. Names like "bin" or "target" are common
    /// in installed programs, so the project file that produces the folder must sit beside it.
    /// </summary>
    public static bool IsRebuildableFolder(DirectoryInfo dir)
    {
        var parent = dir.Parent;
        if (parent == null || PathGuard.IsLink(dir) || PathGuard.IsProtected(dir.FullName) || PathGuard.HoldsKept(dir.FullName)) return false;

        // Tools keep installed packages in dot folders (.vscode, .nvm): those are not projects.
        for (var p = parent; p != null; p = p.Parent)
        {
            if (p.Name.StartsWith('.')) return false;
            // Anything inside an installed package belongs to it. npm itself lives in such a folder.
            if (p.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals("site-packages", StringComparison.OrdinalIgnoreCase)) return false;
        }

        try
        {
            return dir.Name.ToLowerInvariant() switch
            {
                // Installed tools and desktop apps also have a package.json. Only projects have a lock file,
                // which is also what makes the same packages come back.
                "node_modules" => Has("package.json") &&
                                  Has("package-lock.json", "npm-shrinkwrap.json", "yarn.lock", "pnpm-lock.yaml", "bun.lock", "bun.lockb"),
                "bin" or "obj" => Has("*.csproj", "*.vbproj", "*.fsproj"),
                ".vs" => Has("*.sln", "*.slnx", "*.csproj"),
                "target" => Has("Cargo.toml", "pom.xml"),
                ".gradle" => Has("build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts"),
                "__pycache__" or ".pytest_cache" => true,
                _ => false
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        bool Has(params string[] patterns) => patterns.Any(p => parent.EnumerateFiles(p).Any());
    }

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

            var counters = new ScanCounters();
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
                insideHidden: false,
                insideRebuildable: false,
                maxDepth: maxDepth,
                counters,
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
                UnreadableFolderCount = counters.UnreadableFolders,
                OnlineOnlyFileCount = counters.OnlineOnlyFiles,
                DriveUsedBytes = GetDriveUsedBytes(rootPath),
                TopLargestFiles = topFiles,
                Categories = categories,
                DeveloperJunkFolders = devJunkFolders.OrderByDescending(d => d.SizeBytes).ToList()
            };
        }, cancellationToken);
    }

    private StorageNode ScanDirectoryRecursive(
        DirectoryInfo dir,
        int currentDepth,
        bool insideHidden,
        bool insideRebuildable,
        int maxDepth,
        ScanCounters counters,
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
            FullPath = dir.FullName,
            // Windows marks drive roots as hidden, so the starting folder does not count.
            IsHidden = insideHidden || (currentDepth > 0 && dir.Attributes.HasFlag(FileAttributes.Hidden)),
            Note = GetNote(dir.FullName)
        };

        long localSize = 0;
        int localFileCount = 0;
        int localDirCount = 0;

        // Check if current directory is a developer junk directory
        bool isDevJunk = DevJunkFolderNames.Contains(dir.Name);
        // Folders nested in one already listed would be counted twice.
        bool isRebuildable = isDevJunk && !insideRebuildable && IsRebuildableFolder(dir);

        // 1. Enumerate files in this directory
        try
        {
            foreach (var fi in dir.EnumerateFiles())
            {
                cancellationToken.ThrowIfCancellationRequested();

                long size;
                try
                {
                    size = SizeOnDisk(fi);
                    if (PathGuard.IsCloudOnly(fi)) counters.OnlineOnlyFiles++;
                }
                catch (IOException)
                {
                    continue; // Deleted while scanning
                }

                localSize += size;
                localFileCount++;
                counters.Files++;

                if (counters.Files % 100 == 0)
                {
                    progress?.Report((counters.Files, dir.FullName));
                }

                // Collect file for largest files list if > 10MB
                if (size > 10 * 1024 * 1024)
                {
                    largestFiles.Add(new StorageFileItem(fi.FullName, fi.Name, fi.Extension, size, fi.LastWriteTimeUtc));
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
                    (size, 1),
                    (_, existing) => (existing.bytes + size, existing.count + 1));
            }
        }
        catch (DirectoryNotFoundException) { } // Deleted while scanning
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            node.IsUnreadable = true;
        }

        node.OwnFilesBytes = localSize;

        // 2. Enumerate subdirectories
        try
        {
            var subDirs = dir.EnumerateDirectories();
            foreach (var subDir in subDirs)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Skip symbolic links/junctions to prevent infinite recursion
                if (PathGuard.IsLink(subDir))
                {
                    continue;
                }

                localDirCount++;

                var childNode = ScanDirectoryRecursive(
                    subDir,
                    currentDepth + 1,
                    node.IsHidden,
                    insideRebuildable || isRebuildable,
                    maxDepth,
                    counters,
                    largestFiles,
                    devJunkFolders,
                    categorySizes,
                    progress,
                    cancellationToken);

                localSize += childNode.TotalSizeBytes;
                localFileCount += childNode.FileCount;
                localDirCount += childNode.DirectoryCount;

                if (currentDepth < maxDepth &&
                    (currentDepth == 0 || childNode.IsUnreadable || childNode.TotalSizeBytes >= MinimumNodeBytes))
                {
                    node.Children.Add(childNode);
                }
            }
        }
        catch (DirectoryNotFoundException) { } // Deleted while scanning
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            node.IsUnreadable = true;
        }

        if (node.IsUnreadable) counters.UnreadableFolders++;

        node.TotalSizeBytes = localSize;
        node.FileCount = localFileCount;
        node.DirectoryCount = localDirCount;

        // Sort children by size descending
        node.Children.Sort((a, b) => b.TotalSizeBytes.CompareTo(a.TotalSizeBytes));

        // If this folder is developer junk and has size > 1MB, record it
        if (isRebuildable && localSize > 1024 * 1024)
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
        int failedCount = 0;
        string? firstError = null;

        await Task.Run(() =>
        {
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (!Directory.Exists(item.FullPath)) continue;
                    if (!IsRebuildableFolder(new DirectoryInfo(item.FullPath)))
                    {
                        throw new IOException($"'{item.FullPath}' no longer looks like a build folder.");
                    }

                    PathGuard.ThrowIfKept(item.FullPath);
                    _recycleBin.Recycle(item.FullPath);
                    cleanedCount++;
                    bytesFreed += item.SizeBytes;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failedCount++;
                    firstError ??= ex.Message;
                }
            }
        }, cancellationToken);

        var message = $"Moved {cleanedCount} build folders ({FormatBytes(bytesFreed)}) to the Recycle Bin. Empty the bin to free the space.";
        if (failedCount > 0) message += $" {failedCount} could not be removed: {firstError}";

        return cleanedCount > 0
            ? ActionResult.Ok(message, affectedCount: cleanedCount)
            : ActionResult.Fail(message);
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
