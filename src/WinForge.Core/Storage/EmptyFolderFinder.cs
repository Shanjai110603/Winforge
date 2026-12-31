using WinForge.Common.Models;

namespace WinForge.Core.Storage;

public record EmptyFolderItem(string FullPath, string FolderName, DateTime CreatedAt);

public record EmptyFolderScanResult(
    string RootPath,
    IReadOnlyList<EmptyFolderItem> EmptyFolders,
    TimeSpan ScanDuration);

public interface IEmptyFolderFinder
{
    Task<EmptyFolderScanResult> FindEmptyFoldersAsync(
        string rootPath,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default);

    Task<ActionResult> DeleteEmptyFoldersAsync(
        IReadOnlyList<string> folderPaths,
        CancellationToken cancellationToken = default);
}

public class EmptyFolderFinder : IEmptyFolderFinder
{
    private static readonly HashSet<string> ExcludedFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin",
        "System Volume Information",
        "Recovery",
        "Windows",
        "AppData"
    };

    public async Task<EmptyFolderScanResult> FindEmptyFoldersAsync(
        string rootPath,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
        {
            throw new DirectoryNotFoundException($"Target directory '{rootPath}' does not exist.");
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();

        return await Task.Run(() =>
        {
            var emptyFolders = new List<EmptyFolderItem>();
            CheckDirectoryRecursive(new DirectoryInfo(rootPath), emptyFolders, progress, cancellationToken);
            sw.Stop();

            return new EmptyFolderScanResult(
                RootPath: rootPath,
                EmptyFolders: emptyFolders,
                ScanDuration: sw.Elapsed);
        }, cancellationToken);
    }

    private static bool CheckDirectoryRecursive(
        DirectoryInfo dir,
        List<EmptyFolderItem> emptyFolders,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Skip excluded system folders
        if (ExcludedFolderNames.Contains(dir.Name))
        {
            return false;
        }

        progress?.Report(dir.FullName);

        try
        {
            var subDirs = dir.GetDirectories();
            var files = dir.GetFiles();

            bool allChildrenEmpty = true;
            foreach (var sub in subDirs)
            {
                // Recursive check
                bool childIsEmpty = CheckDirectoryRecursive(sub, emptyFolders, progress, cancellationToken);
                if (!childIsEmpty)
                {
                    allChildrenEmpty = false;
                }
            }

            // If it has 0 files and all children (if any) are empty (or no children)
            if (files.Length == 0 && allChildrenEmpty)
            {
                emptyFolders.Add(new EmptyFolderItem(dir.FullName, dir.Name, dir.CreationTime));
                return true;
            }

            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public async Task<ActionResult> DeleteEmptyFoldersAsync(
        IReadOnlyList<string> folderPaths,
        CancellationToken cancellationToken = default)
    {
        if (folderPaths == null || folderPaths.Count == 0)
        {
            return ActionResult.Fail("No folders selected for deletion.");
        }

        return await Task.Run(() =>
        {
            int deletedCount = 0;
            int failedCount = 0;

            // Sort by depth descending (deepest folders first) so children are deleted before parents
            var sorted = folderPaths
                .OrderByDescending(p => p.Count(c => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar))
                .ToList();

            foreach (var path in sorted)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (Directory.Exists(path))
                    {
                        // Ensure it's still empty or only contains empty dirs
                        var entries = Directory.GetFileSystemEntries(path);
                        if (entries.Length == 0)
                        {
                            Directory.Delete(path, recursive: false);
                            deletedCount++;
                        }
                        else
                        {
                            // Directory is not empty (e.g. child delete failed or new files were added); protect user data
                            failedCount++;
                        }
                    }
                }
                catch
                {
                    failedCount++;
                }
            }

            return ActionResult.Ok(
                $"Successfully purged {deletedCount} empty directories ({failedCount} locked/failed).",
                deletedCount);
        }, cancellationToken);
    }
}
