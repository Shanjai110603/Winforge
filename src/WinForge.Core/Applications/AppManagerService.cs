using System.Diagnostics;
using Microsoft.Win32;
using WinForge.Common.Models;
using WinForge.Core.Safety;

namespace WinForge.Core.Applications;

public interface IAppManagerService
{
    Task<IReadOnlyList<InstalledAppItem>> GetInstalledAppsAsync(CancellationToken cancellationToken = default);
    /// <summary>True while Windows still lists the app, so its folders are in use and not leftovers.</summary>
    Task<bool> IsInstalledAsync(InstalledAppItem app);
    Task<IReadOnlyList<LeftoverItem>> ScanLeftoversAsync(InstalledAppItem app, CancellationToken cancellationToken = default);
    Task<ActionResult> PurgeLeftoversAsync(IReadOnlyList<LeftoverItem> leftovers, CancellationToken cancellationToken = default);
    Task<ActionResult> RunUninstallAsync(InstalledAppItem app, bool silent = false);
}

public class AppManagerService : IAppManagerService
{
    private readonly IRecycleBin _recycleBin;

    public AppManagerService(IRecycleBin? recycleBin = null)
    {
        _recycleBin = recycleBin ?? new WindowsRecycleBin();
    }

    public async Task<bool> IsInstalledAsync(InstalledAppItem app)
    {
        var installed = await GetInstalledAppsAsync();
        return installed.Any(a => a.Id.Equals(app.Id, StringComparison.OrdinalIgnoreCase) ||
                                  a.DisplayName.Equals(app.DisplayName, StringComparison.OrdinalIgnoreCase));
    }

    public virtual async Task<IReadOnlyList<InstalledAppItem>> GetInstalledAppsAsync(CancellationToken cancellationToken = default)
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

    /// <summary>Folders in which installed apps normally keep their own folder.</summary>
    protected virtual IReadOnlyList<string> GetLeftoverBaseDirectories() => new[]
        {
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86
        }
        .Select(Environment.GetFolderPath)
        .Where(p => !string.IsNullOrEmpty(p))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    public async Task<IReadOnlyList<LeftoverItem>> ScanLeftoversAsync(InstalledAppItem app, CancellationToken cancellationToken = default)
    {
        var leftovers = new List<LeftoverItem>();
        var name = GetLeftoverName(app);
        if (name == null || await IsInstalledAsync(app)) return leftovers;

        var installed = await GetInstalledAppsAsync(cancellationToken);

        return await Task.Run(() =>
        {
            // Match "<app>" or "<publisher>\<app>" exactly. A publisher's own folder is shared by its other apps.
            var relativePaths = new List<string> { name };
            var publisher = app.Publisher.Trim();
            if (IsSafeFolderName(publisher)) relativePaths.Add(Path.Combine(publisher, name));

            foreach (var baseDir in GetLeftoverBaseDirectories())
            {
                foreach (var relative in relativePaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var dir = Path.Combine(baseDir, relative);
                    if (!IsRemovableLeftover(dir, installed)) continue;

                    leftovers.Add(new LeftoverItem
                    {
                        Type = LeftoverType.Directory,
                        Path = dir,
                        SizeBytes = CalculateDirectorySize(dir),
                        Description = $"Residual application data in {Path.GetFileName(baseDir)}"
                    });
                }
            }

            foreach (var subKey in relativePaths)
            {
                if (!OperatingSystem.IsWindows()) break;
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey($@"Software\{subKey}");
                    if (key == null) continue;
                    leftovers.Add(new LeftoverItem
                    {
                        Type = LeftoverType.RegistryKey,
                        Path = $@"HKEY_CURRENT_USER\Software\{subKey}",
                        Description = "Residual settings in the registry"
                    });
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    // Not readable, so not removable either
                }
            }

            return (IReadOnlyList<LeftoverItem>)leftovers;
        }, cancellationToken);
    }

    private bool IsRemovableLeftover(string path, IReadOnlyList<InstalledAppItem> installed)
    {
        if (!Directory.Exists(path) || PathGuard.IsLink(new DirectoryInfo(path))) return false;

        var full = PathGuard.Normalize(path);
        var parent = Path.GetDirectoryName(full) ?? string.Empty;
        var grandparent = Path.GetDirectoryName(parent) ?? string.Empty;
        if (!IsSafeFolderName(Path.GetFileName(full))) return false;
        if (!GetLeftoverBaseDirectories().Select(PathGuard.Normalize).Any(b =>
                b.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
                b.Equals(grandparent, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // Another installed app may live in, or around, the same folder.
        return !installed.Any(a =>
        {
            var location = a.InstallLocation?.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(location) || !Path.IsPathFullyQualified(location)) return false;
            var other = PathGuard.Normalize(location);
            return PathGuard.IsSameOrUnder(other, full);
        });
    }

    public async Task<ActionResult> PurgeLeftoversAsync(IReadOnlyList<LeftoverItem> leftovers, CancellationToken cancellationToken = default)
    {
        var selected = leftovers.Where(l => l.IsSelected).ToList();
        if (selected.Count == 0) return ActionResult.Fail("No leftovers selected for removal.");

        var installed = await GetInstalledAppsAsync(cancellationToken);

        return await Task.Run(() =>
        {
            int recycled = 0;
            int keysRemoved = 0;
            int failed = 0;
            string? firstError = null;

            foreach (var item in selected)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (item.Type == LeftoverType.RegistryKey)
                    {
                        RemoveRegistryKey(item.Path);
                        keysRemoved++;
                    }
                    else if (item.Type == LeftoverType.Directory && IsRemovableLeftover(item.Path, installed))
                    {
                        PathGuard.ThrowIfKept(item.Path);
                        _recycleBin.Recycle(item.Path);
                        recycled++;
                    }
                    else
                    {
                        throw new IOException($"'{item.Path}' is missing, protected or used by another app.");
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failed++;
                    firstError ??= ex.Message;
                }
            }

            var message = $"Moved {recycled} folders to the Recycle Bin.";
            if (keysRemoved > 0) message += $" Removed {keysRemoved} registry keys; backups are in {RegistryBackupDirectory}.";
            if (failed > 0) message += $" {failed} could not be removed: {firstError}";

            int total = recycled + keysRemoved;
            return total > 0 ? ActionResult.Ok(message, affectedCount: total) : ActionResult.Fail(message);
        }, cancellationToken);
    }

    private static string RegistryBackupDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinForge", "backups");

    // The registry has no Recycle Bin, so the key is exported first and kept if the export fails.
    private static void RemoveRegistryKey(string path)
    {
        const string prefix = @"HKEY_CURRENT_USER\Software\";
        var subKey = path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path[prefix.Length..].Trim('\\') : string.Empty;
        if (subKey.Length == 0 || subKey.Split('\\').Any(s => !IsSafeFolderName(s)))
        {
            throw new IOException($"'{path}' is not a removable registry key.");
        }

        Directory.CreateDirectory(RegistryBackupDirectory);
        var backup = Path.Combine(RegistryBackupDirectory, $"{subKey.Replace('\\', '_')}_{DateTime.Now:yyyyMMdd_HHmmss}.reg");

        var psi = new ProcessStartInfo("reg.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "export", $@"HKCU\Software\{subKey}", backup, "/y" }) psi.ArgumentList.Add(arg);
        using (var process = Process.Start(psi))
        {
            if (process == null || !process.WaitForExit(15000) || process.ExitCode != 0 || !File.Exists(backup))
            {
                throw new IOException($"Could not back up registry key '{path}', so it was kept.");
            }
        }

        using var software = Registry.CurrentUser.OpenSubKey("Software", writable: true);
        software?.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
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
                if (Path.GetFileNameWithoutExtension(fileName).Equals("msiexec", StringComparison.OrdinalIgnoreCase))
                {
                    // Many programs register "change" (/I) here, which opens their setup instead of removing them.
                    arguments = System.Text.RegularExpressions.Regex.Replace(arguments, @"^/I\s*(?=\{)", "/X", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                }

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

    private static readonly HashSet<string> SharedFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Windows", "Windows NT", "Common Files", "Classes", "Policies", "Packages", "Programs",
        "Temp", "Package Cache", "WindowsApps", "ModifiableWindowsApps", "Microsoft.NET", "dotnet", "WinForge"
    };

    private static bool IsSafeFolderName(string name) =>
        name.Length >= 3 && name.Trim('.', ' ').Length >= 3 &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Contains('\\') &&
        !SharedFolderNames.Contains(name);

    private static string? GetLeftoverName(InstalledAppItem app)
    {
        // Strip version numbers or architecture tags
        var name = System.Text.RegularExpressions.Regex.Replace(app.DisplayName, @"\s+(\d+(\.\d+)*|\(x\d+\)|v\d+.*)$", string.Empty).Trim();
        return IsSafeFolderName(name) ? name : null;
    }

    private static long CalculateDirectorySize(string dirPath)
    {
        try
        {
            long total = 0;
            foreach (var fi in PathGuard.EnumerateFiles(new DirectoryInfo(dirPath)))
            {
                try { total += fi.Length; } catch (IOException) { }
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
