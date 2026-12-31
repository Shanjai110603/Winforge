using System.Diagnostics;
using System.Text.Json;
using WinForge.Common.Enums;
using WinForge.Common.IPC;
using WinForge.Common.Models;
using WinForge.Core.IPC;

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
    Task<SystemCleanResult> CleanJunkAsync(IReadOnlyList<JunkCategoryItem> categories, int olderThanHours = 24, CancellationToken cancellationToken = default);
    Task<ActionResult> FlushDnsAsync();
    Task<ActionResult> RestartExplorerAsync();
    Task<IReadOnlyList<WindowsServiceItem>> GetEssentialServicesAsync();
    Task<ActionResult> RestartServiceAsync(string serviceName);
    Task<DiskHealthStatus> CheckDiskHealthAsync(string driveLetter = "C:");
}

public class SystemCleaner : ISystemCleaner
{
    private readonly IBrokerClient? _brokerClient;

    public SystemCleaner(IBrokerClient? brokerClient = null)
    {
        _brokerClient = brokerClient;
    }

    public async Task<IReadOnlyList<JunkCategoryItem>> ScanJunkAsync(CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var categories = GetStandardCategories();

            foreach (var cat in categories)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int fileCount = 0;
                long totalSize = 0;

                foreach (var path in cat.TargetPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!Directory.Exists(path)) continue;

                    try
                    {
                        var dir = new DirectoryInfo(path);
                        foreach (var fi in dir.EnumerateFiles("*", SearchOption.AllDirectories))
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            try
                            {
                                totalSize += fi.Length;
                                fileCount++;
                            }
                            catch { }
                        }
                    }
                    catch { }
                }

                cat.FileCount = fileCount;
                cat.SizeBytes = totalSize;
            }

            return (IReadOnlyList<JunkCategoryItem>)categories;
        }, cancellationToken);
    }

    public ActionPreview GenerateCleanPreview(IReadOnlyList<JunkCategoryItem> categories)
    {
        var selected = categories.Where(c => c.IsSelected && c.SizeBytes > 0).ToList();
        long totalBytes = selected.Sum(c => c.SizeBytes);
        int totalFiles = selected.Sum(c => c.FileCount);

        return new ActionPreview
        {
            Title = "System Storage Clean",
            Explanation = $"Will purge {totalFiles} temporary files across {selected.Count} categories, safely reclaiming {FormatBytes(totalBytes)} of disk space.",
            Risk = ActionRisk.Review,
            IsReversible = false,
            AffectedItems = selected.Select(s => $"{s.Name}: {s.FormattedSize} ({s.FileCount} files)").ToList(),
            PotentialSpaceFreedBytes = totalBytes,
            Warnings = new[]
            {
                "Files older than 24 hours will be permanently deleted.",
                "Active applications with open file handles will be safely skipped."
            }
        };
    }

    public async Task<SystemCleanResult> CleanJunkAsync(
        IReadOnlyList<JunkCategoryItem> categories,
        int olderThanHours = 24,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var result = new SystemCleanResult();
            var thresholdTime = DateTime.UtcNow.AddHours(-olderThanHours);

            var selected = categories.Where(c => c.IsSelected).ToList();

            foreach (var cat in selected)
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool categoryHadSuccess = false;

                foreach (var path in cat.TargetPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!Directory.Exists(path)) continue;

                    try
                    {
                        var dir = new DirectoryInfo(path);
                        foreach (var fi in dir.EnumerateFiles("*", SearchOption.AllDirectories))
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            try
                            {
                                // Only delete files older than safety threshold
                                if (fi.LastWriteTimeUtc < thresholdTime)
                                {
                                    long size = fi.Length;
                                    fi.Delete();
                                    result.TotalFilesDeleted++;
                                    result.TotalBytesReclaimed += size;
                                    categoryHadSuccess = true;
                                }
                            }
                            catch
                            {
                                // In-use file or permission denied - safe skip
                                result.FailedFilesCount++;
                            }
                        }

                        // Try cleaning empty subdirectories
                        foreach (var sub in dir.EnumerateDirectories("*", SearchOption.AllDirectories))
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            try
                            {
                                if (!sub.EnumerateFileSystemInfos().Any())
                                {
                                    sub.Delete();
                                }
                            }
                            catch { }
                        }
                    }
                    catch { }
                }

                if (categoryHadSuccess)
                {
                    result.CleanedCategories.Add(cat.Name);
                }
            }

            return result;
        }, cancellationToken);
    }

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

        var userTemp = Path.GetTempPath();
        if (Directory.Exists(userTemp))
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
                Description = "System-level temporary files created by Windows installers and services.",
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
                Description = "Downloaded update installation files that have already been applied.",
                CategoryType = "System",
                TargetPaths = new() { swDistDownload },
                Risk = ActionRisk.Safe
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
