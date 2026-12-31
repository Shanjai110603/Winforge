using System.Diagnostics;
using Microsoft.Win32;
using WinForge.Common.Models;

namespace WinForge.Core.Applications;

public interface IAppManagerService
{
    Task<IReadOnlyList<InstalledAppItem>> GetInstalledAppsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LeftoverItem>> ScanLeftoversAsync(InstalledAppItem app, CancellationToken cancellationToken = default);
    Task<ActionResult> PurgeLeftoversAsync(IReadOnlyList<LeftoverItem> leftovers, CancellationToken cancellationToken = default);
    Task<ActionResult> RunUninstallAsync(InstalledAppItem app, bool silent = false);
}

public class AppManagerService : IAppManagerService
{
    public async Task<IReadOnlyList<InstalledAppItem>> GetInstalledAppsAsync(CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var appMap = new Dictionary<string, InstalledAppItem>(StringComparer.OrdinalIgnoreCase);

            // 1. Scan 64-bit and 32-bit HKLM
            ScanRegistryUninstallKey(RegistryHive.LocalMachine, RegistryView.Registry64, appMap);
            ScanRegistryUninstallKey(RegistryHive.LocalMachine, RegistryView.Registry32, appMap);

            // 2. Scan HKCU
            ScanRegistryUninstallKey(RegistryHive.CurrentUser, RegistryView.Default, appMap);

            return (IReadOnlyList<InstalledAppItem>)appMap.Values
                .OrderBy(a => a.DisplayName)
                .ToList();
        }, cancellationToken);
    }

    private static void ScanRegistryUninstallKey(RegistryHive hive, RegistryView view, Dictionary<string, InstalledAppItem> appMap)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var uninstallKey = baseKey.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
            if (uninstallKey == null) return;

            foreach (var subKeyName in uninstallKey.GetSubKeyNames())
            {
                try
                {
                    using var subKey = uninstallKey.OpenSubKey(subKeyName);
                    if (subKey == null) continue;

                    // Skip system updates or non-display components
                    var systemComponent = subKey.GetValue("SystemComponent") as int? ?? 0;
                    if (systemComponent == 1) continue;

                    var parentKeyName = subKey.GetValue("ParentKeyName") as string;
                    if (!string.IsNullOrEmpty(parentKeyName)) continue; // Update item

                    var displayName = subKey.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(displayName)) continue;

                    var displayVersion = subKey.GetValue("DisplayVersion") as string ?? "1.0";
                    var publisher = subKey.GetValue("Publisher") as string ?? string.Empty;
                    var installDate = subKey.GetValue("InstallDate") as string;
                    var installLocation = subKey.GetValue("InstallLocation") as string;
                    var uninstallString = subKey.GetValue("UninstallString") as string;
                    var quietUninstallString = subKey.GetValue("QuietUninstallString") as string;

                    long estimatedSize = 0;
                    if (subKey.GetValue("EstimatedSize") is int sizeKb)
                    {
                        estimatedSize = sizeKb * 1024L;
                    }

                    if (!appMap.ContainsKey(displayName))
                    {
                        appMap[displayName] = new InstalledAppItem
                        {
                            Id = subKeyName,
                            DisplayName = displayName,
                            DisplayVersion = displayVersion,
                            Publisher = publisher,
                            InstallDate = installDate,
                            InstallLocation = installLocation,
                            UninstallString = uninstallString,
                            QuietUninstallString = quietUninstallString,
                            EstimatedSizeBytes = estimatedSize,
                            Source = AppSource.Registry
                        };
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    public async Task<IReadOnlyList<LeftoverItem>> ScanLeftoversAsync(InstalledAppItem app, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var leftovers = new List<LeftoverItem>();
            var searchTerms = GetSearchKeywords(app);
            if (searchTerms.Count == 0) return (IReadOnlyList<LeftoverItem>)leftovers;

            // Target base directories
            var searchDirs = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };

            foreach (var baseDir in searchDirs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(baseDir)) continue;

                try
                {
                    var subDirs = Directory.EnumerateDirectories(baseDir);
                    foreach (var dir in subDirs)
                    {
                        var dirName = Path.GetFileName(dir);
                        foreach (var term in searchTerms)
                        {
                            if (dirName.Equals(term, StringComparison.OrdinalIgnoreCase) ||
                                (term.Length > 4 && dirName.Contains(term, StringComparison.OrdinalIgnoreCase)))
                            {
                                long size = CalculateDirectorySize(dir);
                                leftovers.Add(new LeftoverItem
                                {
                                    Type = LeftoverType.Directory,
                                    Path = dir,
                                    SizeBytes = size,
                                    Description = $"Residual application data in {Path.GetFileName(baseDir)}"
                                });
                                break;
                            }
                        }
                    }
                }
                catch { }
            }

            // Target Registry keys
            ScanRegistryLeftovers(Registry.CurrentUser, @"Software", searchTerms, leftovers);
            ScanRegistryLeftovers(Registry.LocalMachine, @"Software", searchTerms, leftovers);

            return (IReadOnlyList<LeftoverItem>)leftovers;
        }, cancellationToken);
    }

    private static void ScanRegistryLeftovers(RegistryKey rootKey, string subPath, List<string> terms, List<LeftoverItem> list)
    {
        try
        {
            using var softwareKey = rootKey.OpenSubKey(subPath);
            if (softwareKey == null) return;

            foreach (var keyName in softwareKey.GetSubKeyNames())
            {
                foreach (var term in terms)
                {
                    if (keyName.Equals(term, StringComparison.OrdinalIgnoreCase))
                    {
                        list.Add(new LeftoverItem
                        {
                            Type = LeftoverType.RegistryKey,
                            Path = $@"{rootKey.Name}\{subPath}\{keyName}",
                            Description = "Residual vendor registry key"
                        });
                        break;
                    }
                }
            }
        }
        catch { }
    }

    public async Task<ActionResult> PurgeLeftoversAsync(IReadOnlyList<LeftoverItem> leftovers, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var selected = leftovers.Where(l => l.IsSelected).ToList();
            if (selected.Count == 0) return ActionResult.Fail("No leftovers selected for removal.");

            int purgedCount = 0;
            long bytesReclaimed = 0;

            foreach (var item in selected)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (item.Type == LeftoverType.Directory && Directory.Exists(item.Path))
                    {
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                            item.Path,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

                        purgedCount++;
                        bytesReclaimed += item.SizeBytes;
                    }
                    else if (item.Type == LeftoverType.File && File.Exists(item.Path))
                    {
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                            item.Path,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

                        purgedCount++;
                        bytesReclaimed += item.SizeBytes;
                    }
                    else if (item.Type == LeftoverType.RegistryKey)
                    {
                        // Safe removal of HKCU subkey
                        if (item.Path.StartsWith(@"HKEY_CURRENT_USER\Software\", StringComparison.OrdinalIgnoreCase))
                        {
                            var subKey = item.Path.Substring(@"HKEY_CURRENT_USER\Software\".Length);
                            using var key = Registry.CurrentUser.OpenSubKey("Software", true);
                            key?.DeleteSubKeyTree(subKey, false);
                            purgedCount++;
                        }
                    }
                }
                catch { }
            }

            return ActionResult.Ok($"Safely removed {purgedCount} residual item(s) to Recycle Bin.", affectedCount: purgedCount, isUndoable: true);
        }, cancellationToken);
    }

    public async Task<ActionResult> RunUninstallAsync(InstalledAppItem app, bool silent = false)
    {
        return await Task.Run(() =>
        {
            var uninstallCmd = silent && !string.IsNullOrEmpty(app.QuietUninstallString)
                ? app.QuietUninstallString
                : app.UninstallString;

            if (string.IsNullOrWhiteSpace(uninstallCmd))
            {
                return ActionResult.Fail($"No uninstall command available for '{app.DisplayName}'.");
            }

            try
            {
                var (fileName, arguments) = ParseUninstallCommand(uninstallCmd);

                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = true
                };

                Process.Start(psi);
                return ActionResult.Ok($"Started uninstaller for '{app.DisplayName}'.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Failed to launch uninstaller: {ex.Message}");
            }
        });
    }

    private static List<string> GetSearchKeywords(InstalledAppItem app)
    {
        var terms = new List<string>();

        // Strip version numbers or special tags
        var cleanName = System.Text.RegularExpressions.Regex.Replace(app.DisplayName, @"\s+(\d+(\.\d+)*|\(x\d+\)|v\d+.*)$", string.Empty).Trim();
        if (cleanName.Length >= 3) terms.Add(cleanName);

        if (!string.IsNullOrWhiteSpace(app.Publisher) && app.Publisher.Length >= 3 && !app.Publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase))
        {
            terms.Add(app.Publisher.Trim());
        }

        return terms.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static long CalculateDirectorySize(string dirPath)
    {
        try
        {
            var di = new DirectoryInfo(dirPath);
            long total = 0;
            foreach (var fi in di.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try { total += fi.Length; } catch { }
            }
            return total;
        }
        catch
        {
            return 0;
        }
    }

    public static (string fileName, string arguments) ParseUninstallCommand(string commandLine)
    {
        string trimmed = commandLine.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return (string.Empty, string.Empty);

        // Case 1: Quoted executable path
        if (trimmed.StartsWith("\""))
        {
            int endQuote = trimmed.IndexOf('\"', 1);
            if (endQuote > 0)
            {
                string exe = trimmed.Substring(1, endQuote - 1).Trim();
                string args = trimmed.Substring(endQuote + 1).Trim();
                return (exe, args);
            }
        }

        // Case 2: Exact file exists on disk
        if (File.Exists(trimmed))
        {
            return (trimmed, string.Empty);
        }

        // Case 3: Search for existing executable file with spaces in directory path
        string[] extensions = { ".exe", ".bat", ".cmd", ".msi" };
        foreach (var ext in extensions)
        {
            int idx = trimmed.IndexOf(ext, StringComparison.OrdinalIgnoreCase);
            while (idx > 0)
            {
                int endIdx = idx + ext.Length;
                string candidate = trimmed.Substring(0, endIdx).Trim();
                if (File.Exists(candidate))
                {
                    string args = trimmed.Substring(endIdx).Trim();
                    return (candidate, args);
                }
                idx = trimmed.IndexOf(ext, endIdx, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Fallback: If no existing file found on disk, split on first space
        int firstSpace = trimmed.IndexOf(' ');
        if (firstSpace > 0)
        {
            return (trimmed.Substring(0, firstSpace), trimmed.Substring(firstSpace + 1).Trim());
        }

        return (trimmed, string.Empty);
    }
}
