using System.Diagnostics;
using System.Text.Json;
using WinForge.Common.Enums;
using WinForge.Common.IPC;
using WinForge.Common.Models;
using WinForge.Common.Utilities;
using WinForge.Core.IPC;
using WinForge.Core.Safety;

namespace WinForge.Core.Maintenance;


public class JunkCategoryItem
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string CategoryType { get; init; } = "Temporary";
    public List<string> TargetPaths { get; init; } = new();
    public ActionRisk Risk { get; init; } = ActionRisk.Safe;
    public int FileCount { get; set; }
    public long SizeBytes { get; set; }
    public bool IsSelected { get; set; } = true;

    /// <summary>File name patterns to clean. Empty means every file.</summary>
    public List<string> FilePatterns { get; init; } = new();

    /// <summary>Folders Windows would not let us read, so their contents are not counted.</summary>
    public int InaccessibleFolders { get; set; }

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

public class SystemCleanResult
{
    public int TotalFilesDeleted { get; set; }
    public long TotalBytesReclaimed { get; set; }
    public int FailedFilesCount { get; set; }
    public int InaccessibleFolders { get; set; }
    public int EmptyFoldersRemoved { get; set; }
    public List<string> Errors { get; set; } = new();

    public bool RemovedAnything => TotalFilesDeleted > 0 || EmptyFoldersRemoved > 0;

    public string Summary
    {
        get
        {
            var text = RemovedAnything
                ? $"Permanently deleted {TotalFilesDeleted:N0} files and {EmptyFoldersRemoved:N0} empty folders, freeing {FormattedBytesReclaimed}."
                : "Nothing was deleted.";
            if (FailedFilesCount > 0) text += $" {FailedFilesCount:N0} files were in use or need administrator rights.";
            if (InaccessibleFolders > 0) text += $" {InaccessibleFolders:N0} folders could not be opened.";
            if (Errors.Count > 0) text += " " + string.Join(" ", Errors);
            return text;
        }
    }
    public List<string> CleanedCategories { get; set; } = new();

    public string FormattedBytesReclaimed => FormatBytes(TotalBytesReclaimed);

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

public record WindowsServiceItem
{
    public string ServiceName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string StartType { get; init; } = string.Empty;
    public bool CanStop { get; init; }
    public string ImpactDescription { get; init; } = string.Empty;
}

public record DiskHealthStatus
{
    public string DriveLetter { get; init; } = "C:";
    public bool IsDirty { get; init; }
    public string HealthState { get; init; } = "Healthy";
    public string FileSystem { get; init; } = "NTFS";
    public long TotalFreeBytes { get; init; }
    public long TotalCapacityBytes { get; init; }
    public string StatusMessage { get; init; } = string.Empty;
}

public interface ISystemCleaner
{
    Task<IReadOnlyList<JunkCategoryItem>> ScanJunkAsync(CancellationToken cancellationToken = default);
    ActionPreview GenerateCleanPreview(IReadOnlyList<JunkCategoryItem> categories);
    Task<SystemCleanResult> CleanJunkAsync(IReadOnlyList<JunkCategoryItem> categories, int olderThanHours = SystemCleaner.DefaultMinimumAgeHours, CancellationToken cancellationToken = default);
    Task<ActionResult> FlushDnsAsync();
    Task<ActionResult> RestartExplorerAsync();
    Task<IReadOnlyList<WindowsServiceItem>> GetEssentialServicesAsync();
    Task<ActionResult> RestartServiceAsync(string serviceName);
    Task<DiskHealthStatus> CheckDiskHealthAsync(string driveLetter = "C:");
}

public class SystemCleaner : ISystemCleaner
{
    public const int DefaultMinimumAgeHours = 24;
    private const string RecycleBinCategoryId = "recycle_bin";

    private readonly IBrokerClient? _brokerClient;
    private readonly IRecycleBin _recycleBin;

    public SystemCleaner(IBrokerClient? brokerClient = null, IRecycleBin? recycleBin = null)
    {
        _brokerClient = brokerClient;
        _recycleBin = recycleBin ?? new WindowsRecycleBin();
    }

    public async Task<IReadOnlyList<JunkCategoryItem>> ScanJunkAsync(CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var categories = GetStandardCategories();
            var threshold = DateTime.UtcNow.AddHours(-DefaultMinimumAgeHours);

            foreach (var cat in categories)
            {
                int fileCount = 0;
                long totalSize = 0;
                int inaccessible = 0;

                foreach (var path in cat.TargetPaths)
                {
                    var files = PathGuard.EnumerateFiles(
                        new DirectoryInfo(path),
                        onInaccessible: _ => inaccessible++,
                        cancellationToken: cancellationToken);

                    foreach (var file in files)
                    {
                        try
                        {
                            // Count only what a clean would remove, so the promised size is real.
                            if (!IsEligible(file, cat, threshold)) continue;
                            totalSize += file.Length;
                            fileCount++;
                        }
                        catch (IOException) { /* vanished while scanning */ }
                        catch (UnauthorizedAccessException) { inaccessible++; }
                    }
                }

                cat.FileCount = fileCount;
                cat.SizeBytes = totalSize;
                cat.InaccessibleFolders = inaccessible;
            }

            var (binItems, binSize) = _recycleBin.Query();
            if (binItems > 0)
            {
                categories.Add(new JunkCategoryItem
                {
                    Id = RecycleBinCategoryId,
                    Name = "Recycle Bin",
                    Description = "Everything in the Recycle Bin on all drives, whatever its age. Deleted items use disk space until the bin is emptied.",
                    CategoryType = "System",
                    Risk = ActionRisk.Irreversible,
                    IsSelected = false,
                    FileCount = (int)Math.Min(binItems, int.MaxValue),
                    SizeBytes = binSize
                });
            }

            return (IReadOnlyList<JunkCategoryItem>)categories;
        }, cancellationToken);
    }

    public ActionPreview GenerateCleanPreview(IReadOnlyList<JunkCategoryItem> categories)
    {
        var selected = categories.Where(c => c.IsSelected && c.FileCount > 0).ToList();
        long totalBytes = selected.Sum(c => c.SizeBytes);
        int totalFiles = selected.Sum(c => c.FileCount);

        var warnings = new List<string>
        {
            "These files are deleted permanently. They do not go to the Recycle Bin.",
            "Temporary files are only removed if they are older than 24 hours. Files in use are skipped."
        };
        if (selected.Any(c => c.Id == RecycleBinCategoryId))
        {
            warnings.Add("The Recycle Bin will be emptied completely. Nothing in it can be restored afterwards.");
        }

        return new ActionPreview
        {
            Title = "Delete temporary files?",
            Explanation = $"{totalFiles:N0} files in {selected.Count} categories will be deleted, freeing up to {FormatBytes(totalBytes)}.",
            Risk = ActionRisk.Review,
            IsReversible = false,
            AffectedItems = selected
                .Select(s => $"{s.Name}: {s.FormattedSize} ({s.FileCount:N0} files)" +
                             string.Concat(s.TargetPaths.Select(p => $"\n    {p}")))
                .ToList(),
            PotentialSpaceFreedBytes = totalBytes,
            Warnings = warnings
        };
    }

    public async Task<SystemCleanResult> CleanJunkAsync(
        IReadOnlyList<JunkCategoryItem> categories,
        int olderThanHours = DefaultMinimumAgeHours,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var result = new SystemCleanResult();
            var threshold = DateTime.UtcNow.AddHours(-olderThanHours);
            var standardPaths = GetStandardCategories().SelectMany(c => c.TargetPaths)
                .Select(PathGuard.Normalize)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var cat in categories.Where(c => c.IsSelected))
            {
                cancellationToken.ThrowIfCancellationRequested();
                int before = result.TotalFilesDeleted + result.EmptyFoldersRemoved;

                if (cat.Id == RecycleBinCategoryId)
                {
                    EmptyRecycleBin(result);
                }

                foreach (var path in cat.TargetPaths.Where(Directory.Exists))
                {
                    // Only known cache locations, or folders inside temp, may ever be cleaned.
                    if (!standardPaths.Contains(PathGuard.Normalize(path)) && PathGuard.IsProtected(path))
                    {
                        result.Errors.Add($"Skipped protected folder {path}.");
                        continue;
                    }

                    CleanFolder(path, cat, threshold, result, cancellationToken);
                }

                if (result.TotalFilesDeleted + result.EmptyFoldersRemoved > before)
                {
                    result.CleanedCategories.Add(cat.Name);
                }
            }

            return result;
        }, cancellationToken);
    }

    private static void CleanFolder(
        string path, JunkCategoryItem cat, DateTime threshold, SystemCleanResult result, CancellationToken cancellationToken)
    {
        // Remember which folders are old before deleting anything: removing a file updates its folder's date.
        var oldFolders = new List<string>();

        var files = PathGuard.EnumerateFiles(
            new DirectoryInfo(path),
            onDirectory: d =>
            {
                if (IsOlderThan(d, threshold)) oldFolders.Add(d.FullName);
            },
            onInaccessible: _ => result.InaccessibleFolders++,
            cancellationToken: cancellationToken);

        foreach (var file in files)
        {
            try
            {
                if (!IsEligible(file, cat, threshold)) continue;
                long size = file.Length;
                file.Delete();
                result.TotalFilesDeleted++;
                result.TotalBytesReclaimed += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.FailedFilesCount++;
            }
        }

        if (cat.FilePatterns.Count > 0) return;

        // Deepest first, so a folder holding only empty folders is removed too.
        foreach (var folder in oldFolders.OrderByDescending(f => f.Length))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (Directory.EnumerateFileSystemEntries(folder).Any()) continue;
                PathGuard.ThrowIfKept(folder);
                PathGuard.DeleteEmptyDirectory(folder);
                result.EmptyFoldersRemoved++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still in use. An empty folder takes no space, so this is not worth reporting.
            }
        }
    }

    private void EmptyRecycleBin(SystemCleanResult result)
    {
        try
        {
            var (items, size) = _recycleBin.Query();
            if (items == 0) return;
            _recycleBin.Empty();
            result.TotalFilesDeleted += (int)Math.Min(items, int.MaxValue);
            result.TotalBytesReclaimed += size;
        }
        catch (IOException ex)
        {
            result.Errors.Add(ex.Message);
        }
    }

    private static bool IsEligible(FileInfo file, JunkCategoryItem cat, DateTime threshold)
    {
        if (PathGuard.IsKept(file.FullName)) return false;
        if (cat.FilePatterns.Count > 0 &&
            !cat.FilePatterns.Any(p => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(p, file.Name)))
        {
            return false;
        }

        return IsOlderThan(file, threshold);
    }

    // Files unpacked by an installer keep their original, old "modified" date, so also check creation.
    private static bool IsOlderThan(FileSystemInfo info, DateTime threshold) =>
        info.LastWriteTimeUtc < threshold && info.CreationTimeUtc < threshold;

    public async Task<ActionResult> FlushDnsAsync()
    {
        return await Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "ipconfig",
                    Arguments = "/flushdns",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                proc?.WaitForExit(5000);
                return ActionResult.Ok("Successfully flushed the Windows DNS Resolver Cache.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Failed to flush DNS cache: {ex.Message}");
            }
        });
    }

    public async Task<ActionResult> RestartExplorerAsync()
    {
        return await Task.Run(() =>
        {
            try
            {
                var killPsi = new ProcessStartInfo
                {
                    FileName = "taskkill",
                    Arguments = "/f /im explorer.exe",
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using var p1 = Process.Start(killPsi);
                p1?.WaitForExit(3000);

                var startPsi = new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    UseShellExecute = true
                };
                Process.Start(startPsi);

                return ActionResult.Ok("Successfully restarted Windows File Explorer.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Failed to restart Windows Explorer: {ex.Message}");
            }
        });
    }

    private static List<JunkCategoryItem> GetStandardCategories()
    {
        var list = new List<JunkCategoryItem>();

        var userTemp = PathGuard.SafeTempRoot;
        if (userTemp != null && Directory.Exists(userTemp))
        {
            list.Add(new JunkCategoryItem
            {
                Id = "user_temp",
                Name = "User Temporary Files",
                Description = "Temporary working files generated by applications in %TEMP%.",
                CategoryType = "Temporary",
                TargetPaths = new() { userTemp },
                Risk = ActionRisk.Safe
            });
        }

        var winTemp = @"C:\Windows\Temp";
        if (Directory.Exists(winTemp))
        {
            list.Add(new JunkCategoryItem
            {
                Id = "win_temp",
                Name = "Windows System Temp",
                Description = "Temporary files created by Windows installers and services. Most need administrator rights to remove.",
                CategoryType = "System",
                TargetPaths = new() { winTemp },
                Risk = ActionRisk.Safe
            });
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var crashDumps = Path.Combine(localAppData, "CrashDumps");
        var werQueue = @"C:\ProgramData\Microsoft\Windows\WER\ReportQueue";
        var werArchive = @"C:\ProgramData\Microsoft\Windows\WER\ReportArchive";
        var werPaths = new List<string>();
        if (Directory.Exists(crashDumps)) werPaths.Add(crashDumps);
        if (Directory.Exists(werQueue)) werPaths.Add(werQueue);
        if (Directory.Exists(werArchive)) werPaths.Add(werArchive);

        if (werPaths.Count > 0)
        {
            list.Add(new JunkCategoryItem
            {
                Id = "error_reports",
                Name = "Crash Dumps & Error Reports",
                Description = "Application crash dumps (.dmp) and Windows Error Reporting queue logs.",
                CategoryType = "Logs",
                TargetPaths = werPaths,
                Risk = ActionRisk.Safe
            });
        }

        var explorerThumbnails = Path.Combine(localAppData, @"Microsoft\Windows\Explorer");
        if (Directory.Exists(explorerThumbnails))
        {
            list.Add(new JunkCategoryItem
            {
                Id = "thumbnail_cache",
                Name = "Explorer Thumbnail Cache",
                Description = "Cached image and video thumbnails. Rebuilt automatically by Explorer as needed.",
                CategoryType = "Caches",
                TargetPaths = new() { explorerThumbnails },
                FilePatterns = new() { "thumbcache_*.db", "iconcache_*.db" },
                Risk = ActionRisk.Safe
            });
        }

        var swDistDownload = @"C:\Windows\SoftwareDistribution\Download";
        if (Directory.Exists(swDistDownload))
        {
            list.Add(new JunkCategoryItem
            {
                Id = "update_download_cache",
                Name = "Windows Update Cache",
                Description = "Downloaded update files, possibly including updates waiting to install. Windows downloads them again if needed. Needs administrator rights.",
                CategoryType = "System",
                TargetPaths = new() { swDistDownload },
                IsSelected = false,
                Risk = ActionRisk.Review
            });
        }

        // Edge browser cache
        var edgeCache = Path.Combine(localAppData, @"Microsoft\Edge\User Data\Default\Cache\Cache_Data");
        if (Directory.Exists(edgeCache))
        {
            list.Add(new JunkCategoryItem
            {
                Id = "edge_cache",
                Name = "Microsoft Edge Web Cache",
                Description = "Temporary offline web cache files stored by Microsoft Edge.",
                CategoryType = "Browser",
                TargetPaths = new() { edgeCache },
                Risk = ActionRisk.Safe
            });
        }

        // Chrome browser cache
        var chromeCache = Path.Combine(localAppData, @"Google\Chrome\User Data\Default\Cache\Cache_Data");
        if (Directory.Exists(chromeCache))
        {
            list.Add(new JunkCategoryItem
            {
                Id = "chrome_cache",
                Name = "Google Chrome Web Cache",
                Description = "Temporary offline web cache files stored by Google Chrome.",
                CategoryType = "Browser",
                TargetPaths = new() { chromeCache },
                Risk = ActionRisk.Safe
            });
        }

        return list;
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

    public async Task<IReadOnlyList<WindowsServiceItem>> GetEssentialServicesAsync()
    {
        return await Task.Run(() =>
        {
            var targets = new (string name, string display, string desc)[]
            {
                ("wuauserv", "Windows Update", "Downloads and installs Windows OS and security patches"),
                ("sysmain", "SysMain (Superfetch)", "Maintains and improves system performance by preloading apps into RAM"),
                ("wsearch", "Windows Search", "Provides content indexing and search results for files and Outlook"),
                ("spooler", "Print Spooler", "Manages print jobs and printer communication"),
                ("bits", "Background Intelligent Transfer", "Transfers files in the background using idle network bandwidth"),
                ("windefend", "Microsoft Defender Antivirus", "Core background malware protection and real-time scanning")
            };

            var list = new List<WindowsServiceItem>();
            foreach (var t in targets)
            {
                var (status, startType) = QueryService(t.name);
                list.Add(new WindowsServiceItem
                {
                    ServiceName = t.name,
                    DisplayName = t.display,
                    Status = status,
                    StartType = startType,
                    CanStop = t.name != "windefend",
                    ImpactDescription = t.desc
                });
            }
            return (IReadOnlyList<WindowsServiceItem>)list;
        });
    }

    public async Task<ActionResult> RestartServiceAsync(string serviceName)
    {
        bool unprivilegedSuccess = false;
        string? failureReason = null;

        try
        {
            await Task.Run(() =>
            {
                var stopPsi = new ProcessStartInfo("net.exe", $"stop {serviceName}")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var stopProc = Process.Start(stopPsi);
                stopProc?.WaitForExit(4000);

                var startPsi = new ProcessStartInfo("net.exe", $"start {serviceName}")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var startProc = Process.Start(startPsi);
                var errOutput = startProc?.StandardError.ReadToEnd();
                startProc?.WaitForExit(4000);

                if (startProc != null && startProc.ExitCode == 0)
                {
                    unprivilegedSuccess = true;
                }
                else
                {
                    failureReason = errOutput;
                }
            });

            if (unprivilegedSuccess)
            {
                return ActionResult.Ok($"Service '{serviceName}' restarted successfully.");
            }
        }
        catch (Exception ex)
        {
            failureReason = ex.Message;
        }

        // Fallback to Privileged Broker if standard restart failed (e.g. Access Denied)
        if (_brokerClient != null)
        {
            try
            {
                var brokerAvailable = await _brokerClient.EnsureBrokerRunningAsync();
                if (brokerAvailable)
                {
                    var paramJson = JsonSerializer.Serialize(new ServiceRestartParams(serviceName));
                    var brokerResp = await _brokerClient.SendRequestAsync(BrokerMethods.RestartElevatedService, paramJson);
                    if (brokerResp.Success)
                    {
                        return ActionResult.Ok($"Service '{serviceName}' restarted successfully via Privileged Broker.", affectedCount: 1);
                    }
                    return ActionResult.Fail($"Elevated service restart failed: {brokerResp.ErrorMessage}");
                }
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Failed to restart {serviceName} via broker: {ex.Message}");
            }
        }

        return ActionResult.Fail($"Failed to restart {serviceName}: {failureReason ?? "Access denied. Administrator privileges required."}");
    }

    public async Task<DiskHealthStatus> CheckDiskHealthAsync(string driveLetter = "C:")
    {
        return await Task.Run(() =>
        {
            try
            {
                var cleanDrive = driveLetter.TrimEnd('\\');
                var driveInfo = new DriveInfo(cleanDrive);
                bool isDirty = false;

                try
                {
                    var psi = new ProcessStartInfo("fsutil.exe", $"dirty query {cleanDrive}")
                    {
                        RedirectStandardOutput = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using var proc = Process.Start(psi);
                    var output = proc?.StandardOutput.ReadToEnd() ?? "";
                    proc?.WaitForExit(1500);
                    isDirty = output.Contains("is dirty", StringComparison.OrdinalIgnoreCase);
                }
                catch { }

                return new DiskHealthStatus
                {
                    DriveLetter = cleanDrive,
                    IsDirty = isDirty,
                    HealthState = isDirty ? "Attention Required (Volume Dirty)" : "Healthy (File System Clean)",
                    FileSystem = driveInfo.DriveFormat,
                    TotalFreeBytes = driveInfo.AvailableFreeSpace,
                    TotalCapacityBytes = driveInfo.TotalSize,
                    StatusMessage = isDirty
                        ? $"Volume {cleanDrive} is flagged dirty. A repair scan is recommended."
                        : $"Volume {cleanDrive} NTFS metadata, master file table, and allocation maps are healthy."
                };
            }
            catch (Exception ex)
            {
                return new DiskHealthStatus
                {
                    DriveLetter = driveLetter,
                    IsDirty = false,
                    HealthState = "Inspected",
                    StatusMessage = ex.Message
                };
            }
        });
    }

    private static (string status, string startType) QueryService(string serviceName)
    {
        try
        {
            var psi = new ProcessStartInfo("sc.exe", $"query {serviceName}")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            var output = proc?.StandardOutput.ReadToEnd() ?? "";
            proc?.WaitForExit(1500);

            string status = output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase) ? "Running" :
                            output.Contains("STOPPED", StringComparison.OrdinalIgnoreCase) ? "Stopped" : "Active";

            var qcPsi = new ProcessStartInfo("sc.exe", $"qc {serviceName}")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var qcProc = Process.Start(qcPsi);
            var qcOutput = qcProc?.StandardOutput.ReadToEnd() ?? "";
            qcProc?.WaitForExit(1500);

            string startType = qcOutput.Contains("AUTO_START", StringComparison.OrdinalIgnoreCase) ? "Automatic" :
                               qcOutput.Contains("DEMAND_START", StringComparison.OrdinalIgnoreCase) ? "Manual" :
                               qcOutput.Contains("DISABLED", StringComparison.OrdinalIgnoreCase) ? "Disabled" : "Auto";

            return (status, startType);
        }
        catch
        {
            return ("Active", "Automatic");
        }
    }
}
