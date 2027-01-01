using System.Runtime.InteropServices;
using System.Text;

namespace WinForge.Core.Safety;

/// <summary>
/// Shared rules for every tool that deletes files: which locations are off limits,
/// and how to walk a folder tree without leaving it through a link.
/// </summary>
public static class PathGuard
{
    private static readonly StringComparison Cmp = StringComparison.OrdinalIgnoreCase;

    private static readonly Lazy<string?> TempRoot = new(ResolveTempRoot);
    private static readonly Lazy<IReadOnlyList<string>> ProtectedTrees = new(BuildProtectedTrees);
    private static readonly Lazy<HashSet<string>> ProtectedExact = new(BuildProtectedExact);

    private static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Recovery", ".git", ".svn", ".hg"
    };

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathNameW(string shortPath, StringBuilder longPath, uint bufferLength);

    /// <summary>The user's temp folder, or null if TEMP points somewhere too broad to trust.</summary>
    public static string? SafeTempRoot => TempRoot.Value;

    /// <summary>
    /// True for symbolic links and junctions. Cloud placeholders (OneDrive) are also reparse
    /// points but are ordinary content, so they are not treated as links.
    /// </summary>
    public static bool IsLink(FileSystemInfo info)
    {
        try
        {
            return info.Attributes.HasFlag(FileAttributes.ReparsePoint) && info.LinkTarget != null;
        }
        catch
        {
            return true; // Cannot tell, so do not go through it.
        }
    }

    /// <summary>True when reading the file would make a cloud provider download it.</summary>
    public static bool IsCloudOnly(FileSystemInfo info)
    {
        const FileAttributes recallOnOpen = (FileAttributes)0x00040000;
        const FileAttributes recallOnDataAccess = (FileAttributes)0x00400000;
        return (info.Attributes & (FileAttributes.Offline | recallOnOpen | recallOnDataAccess)) != 0;
    }

    /// <summary>
    /// True when a path must not be deleted by general purpose tools: drive roots, Windows,
    /// Program Files, ProgramData, AppData (except temp), version control data, and the
    /// user's own top level folders such as Documents or Downloads.
    /// </summary>
    public static bool IsProtected(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;

        string full;
        try { full = Normalize(path); }
        catch { return true; }

        var root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root) || string.Equals(Trim(root), full, Cmp)) return true;
        if (ProtectedExact.Value.Contains(full)) return true;

        var segments = full.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (segments.Any(ProtectedNames.Contains)) return true;

        if (SafeTempRoot is { } temp && IsUnder(full, temp)) return false;

        return ProtectedTrees.Value.Any(t => IsSameOrUnder(full, t));
    }

    /// <summary>
    /// True for folders that must not be deleted themselves but whose contents are ordinary user files,
    /// such as the profile, Documents or Downloads.
    /// </summary>
    public static bool IsProtectedContainerOnly(string path)
    {
        try
        {
            var full = Normalize(path);
            return ProtectedExact.Value.Contains(full) && !ProtectedTrees.Value.Any(t => IsSameOrUnder(full, t));
        }
        catch
        {
            return false;
        }
    }

    private static volatile IReadOnlyList<string> _keptPaths = Array.Empty<string>();

    /// <summary>Sets the files and folders the user chose to always keep. Every deletion tool respects them.</summary>
    public static void SetKeptPaths(IEnumerable<string> paths) => _keptPaths = paths.Select(Normalize).ToList();

    /// <summary>True when the path is on the user's "always keep" list, or inside a folder on it.</summary>
    public static bool IsKept(string path)
    {
        var kept = _keptPaths;
        if (kept.Count == 0) return false;
        var full = Normalize(path);
        return kept.Any(k => IsSameOrUnder(full, k));
    }

    /// <summary>True when deleting the path would delete something the user chose to always keep.</summary>
    public static bool HoldsKept(string path)
    {
        var kept = _keptPaths;
        if (kept.Count == 0) return false;
        var full = Normalize(path);
        return kept.Any(k => IsSameOrUnder(full, k) || IsUnder(k, full));
    }

    /// <summary>Call right before deleting.</summary>
    public static void ThrowIfKept(string path)
    {
        if (HoldsKept(path)) throw new IOException($"'{path}' is, or contains, something on your Always keep list.");
    }

    public static bool IsSameOrUnder(string path, string parent) =>
        string.Equals(Trim(path), Trim(parent), Cmp) || IsUnder(path, parent);

    public static bool IsUnder(string path, string parent)
    {
        var p = Trim(parent);
        return path.Length > p.Length && path.StartsWith(p, Cmp) &&
               (path[p.Length] == Path.DirectorySeparatorChar || path[p.Length] == Path.AltDirectorySeparatorChar);
    }

    /// <summary>
    /// Lists files below a folder. Folders that cannot be read are skipped individually instead
    /// of ending the scan, and links are never followed.
    /// </summary>
    public static IEnumerable<FileInfo> EnumerateFiles(
        DirectoryInfo root,
        bool recurse = true,
        Func<DirectoryInfo, bool>? shouldEnter = null,
        Action<DirectoryInfo>? onDirectory = null,
        Action<DirectoryInfo>? onInaccessible = null,
        CancellationToken cancellationToken = default)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = pending.Pop();

            FileSystemInfo[] entries;
            try
            {
                entries = dir.GetFileSystemInfos();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                onInaccessible?.Invoke(dir);
                continue;
            }

            foreach (var entry in entries)
            {
                if (IsLink(entry)) continue;

                if (entry is DirectoryInfo sub)
                {
                    if (!recurse || (shouldEnter != null && !shouldEnter(sub))) continue;
                    onDirectory?.Invoke(sub);
                    pending.Push(sub);
                }
                else if (entry is FileInfo file)
                {
                    yield return file;
                }
            }
        }
    }

    /// <summary>
    /// Deletes one folder only if it is empty. Windows refuses to remove folders flagged
    /// read-only, a flag it sets itself on customized folders, so that flag is cleared first.
    /// </summary>
    public static void DeleteEmptyDirectory(string path)
    {
        var dir = new DirectoryInfo(path);
        var original = dir.Attributes;
        var cleared = original.HasFlag(FileAttributes.ReadOnly);
        if (cleared) dir.Attributes = original & ~FileAttributes.ReadOnly;

        try
        {
            dir.Delete(recursive: false); // Throws if anything is inside.
        }
        catch
        {
            if (cleared)
            {
                try { dir.Attributes = original; } catch (Exception) { /* keep the original error */ }
            }
            throw;
        }
    }

    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);

        // Expand 8.3 names such as PROGRA~1 so they cannot slip past the checks.
        if (OperatingSystem.IsWindows() && full.Contains('~'))
        {
            var buffer = new StringBuilder(32768);
            var length = GetLongPathNameW(full, buffer, (uint)buffer.Capacity);
            if (length > 0 && length < buffer.Capacity) full = buffer.ToString();
        }

        return Trim(full);
    }

    private static string Trim(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed.Length == 0 ? path : trimmed;
    }

    private static string? ResolveTempRoot()
    {
        try
        {
            var temp = Normalize(Path.GetTempPath());
            if (string.Equals(temp, Trim(Path.GetPathRoot(temp) ?? string.Empty), Cmp)) return null;

            var mustNotContain = new[]
            {
                Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Windows,
                Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory
            };
            foreach (var folder in mustNotContain)
            {
                var value = Environment.GetFolderPath(folder);
                if (!string.IsNullOrEmpty(value) && IsSameOrUnder(Normalize(value), temp)) return null;
            }

            return temp;
        }
        catch
        {
            return null;
        }
    }

    private static IReadOnlyList<string> BuildProtectedTrees()
    {
        var trees = Folders(
        Environment.SpecialFolder.Windows,
        Environment.SpecialFolder.ProgramFiles,
        Environment.SpecialFolder.ProgramFilesX86,
        Environment.SpecialFolder.CommonApplicationData,
        Environment.SpecialFolder.LocalApplicationData,
        Environment.SpecialFolder.ApplicationData).ToList();

        // Covers AppData\LocalLow, which has no SpecialFolder value.
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile)) trees.Add(Path.Combine(Normalize(profile), "AppData"));
        return trees;
    }

    private static HashSet<string> BuildProtectedExact()
    {
        var set = new HashSet<string>(Folders(
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic,
            Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.Favorites,
            Environment.SpecialFolder.CommonDesktopDirectory,
            Environment.SpecialFolder.CommonDocuments,
            Environment.SpecialFolder.CommonPictures,
            Environment.SpecialFolder.CommonMusic,
            Environment.SpecialFolder.CommonVideos), StringComparer.OrdinalIgnoreCase);

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
        {
            profile = Normalize(profile);
            foreach (var name in new[]
                     {
                         "Desktop", "Documents", "Downloads", "Pictures", "Music", "Videos",
                         "Favorites", "Contacts", "Links", "Saved Games", "Searches", "OneDrive"
                     })
            {
                set.Add(Path.Combine(profile, name));
            }

            var users = Path.GetDirectoryName(profile);
            if (!string.IsNullOrEmpty(users)) set.Add(users);
        }

        if (SafeTempRoot is { } temp) set.Add(temp);
        return set;
    }

    private static IEnumerable<string> Folders(params Environment.SpecialFolder[] folders)
    {
        foreach (var folder in folders)
        {
            var value = Environment.GetFolderPath(folder);
            if (!string.IsNullOrEmpty(value)) yield return Normalize(value);
        }
    }
}
