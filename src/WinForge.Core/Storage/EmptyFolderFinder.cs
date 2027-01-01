using WinForge.Common.Models;
using WinForge.Core.Safety;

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
            CheckDirectoryRecursive(new DirectoryInfo(rootPath), isRoot: true, emptyFolders, progress, cancellationToken);
            sw.Stop();

            return new EmptyFolderScanResult(
                RootPath: rootPath,
                EmptyFolders: emptyFolders,
                ScanDuration: sw.Elapsed);
        }, cancellationToken);
    }

    private static bool CheckDirectoryRecursive(
        DirectoryInfo dir,
        bool isRoot,
        List<EmptyFolderItem> emptyFolders,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Links are items in their own right, and hidden or system folders are there for a reason.
        if (!isRoot && (PathGuard.IsLink(dir) || PathGuard.IsKept(dir.FullName) || (dir.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0))
        {
            return false;
        }

        // Never offer system folders, or personal folders like Downloads, even when they are empty.
        bool isProtected = PathGuard.IsProtected(dir.FullName);
        if (!isRoot && isProtected && !PathGuard.IsProtectedContainerOnly(dir.FullName))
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
                bool childIsEmpty = CheckDirectoryRecursive(sub, isRoot: false, emptyFolders, progress, cancellationToken);
                if (!childIsEmpty)
                {
                    allChildrenEmpty = false;
                }
            }

            // If it has 0 files and all children (if any) are empty (or no children)
            if (!isRoot && !isProtected && files.Length == 0 && allChildrenEmpty)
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
            int notEmptyCount = 0;
            int failedCount = 0;
            string? firstError = null;

            // Deepest folders first, so children are deleted before their parents
            var sorted = folderPaths
                .OrderByDescending(p => p.Count(c => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar))
                .ToList();

            foreach (var path in sorted)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (!Directory.Exists(path)) continue;

                    if (PathGuard.IsProtected(path) || PathGuard.IsLink(new DirectoryInfo(path)))
                    {
                        failedCount++;
                        firstError ??= $"'{path}' is a protected folder.";
                    }
                    else if (Directory.EnumerateFileSystemEntries(path).Any())
                    {
                        notEmptyCount++; // Something was added, or a child could not be deleted
                    }
                    else
                    {
                        PathGuard.ThrowIfKept(path);
                        PathGuard.DeleteEmptyDirectory(path);
                        deletedCount++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failedCount++;
                    firstError ??= ex.Message;
                }
            }

            var message = $"Deleted {deletedCount} empty folders.";
            if (notEmptyCount > 0) message += $" {notEmptyCount} skipped because they are not empty.";
            if (failedCount > 0) message += $" {failedCount} could not be deleted: {firstError}";

            return deletedCount > 0 ? ActionResult.Ok(message, deletedCount) : ActionResult.Fail(message);
        }, cancellationToken);
    }
}
