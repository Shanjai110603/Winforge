# WinForge - find what is using disk space, including hidden and long-unused files.
# READ ONLY: this script never deletes, moves or changes anything, and sends nothing anywhere.
# Run as administrator to also see folders that Windows hides from normal accounts.

param(
    [string]$Path = "$env:SystemDrive\",
    [int]$UnusedDays = 180,
    [int]$MinFileMB = 100,
    [int]$MinFolderMB = 1024,
    [int]$Top = 25
)

$ErrorActionPreference = "Stop"

Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

public class HogFile { public string Path; public long Size; public DateTime LastUsed; public bool Hidden; }
public class HogFolder { public string Path; public long Size; public long LargestChild; public bool Hidden; }

public class HogScanner
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FindData
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint SizeHigh, SizeLow, ReparseTag, Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr FindFirstFileExW(string name, int level, out FindData data, int searchOp, IntPtr filter, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool FindNextFileW(IntPtr handle, out FindData data);
    [DllImport("kernel32.dll")]
    static extern bool FindClose(IntPtr handle);

    public Dictionary<string, long> Sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    public List<HogFile> Files = new List<HogFile>();
    public List<HogFolder> Folders = new List<HogFolder>();
    public long FileCount, Unreadable, CloudOnly;
    public long MinFile, MinFolder;

    static DateTime ToDate(System.Runtime.InteropServices.ComTypes.FILETIME t)
    {
        long ticks = ((long)t.dwHighDateTime << 32) | (uint)t.dwLowDateTime;
        try { return DateTime.FromFileTimeUtc(ticks); } catch { return DateTime.MinValue; }
    }

    public long Scan(string dir, bool hidden)
    {
        FindData d;
        string prefix = dir.EndsWith("\\") ? dir : dir + "\\";
        IntPtr h = FindFirstFileExW("\\\\?\\" + prefix + "*", 1, out d, 0, IntPtr.Zero, 2);
        if (h == new IntPtr(-1)) { Unreadable++; return 0; }

        long total = 0, largestChild = 0;
        var subs = new List<KeyValuePair<string, bool>>();
        try
        {
            do
            {
                if (d.Name == "." || d.Name == "..") continue;
                string full = prefix + d.Name;
                bool isHidden = hidden || (d.Attributes & 2) != 0;
                // Junctions and symbolic links lead to files that are counted elsewhere.
                bool link = (d.Attributes & 0x400) != 0 && (d.ReparseTag == 0xA0000003 || d.ReparseTag == 0xA000000C);
                if (link) continue;
                if ((d.Attributes & 0x10) != 0) { subs.Add(new KeyValuePair<string, bool>(full, isHidden)); continue; }

                FileCount++;
                if ((d.Attributes & (0x1000 | 0x40000 | 0x400000)) != 0) { CloudOnly++; continue; }
                long size = ((long)d.SizeHigh << 32) | d.SizeLow;
                total += size;
                if (size >= MinFile)
                {
                    DateTime used = ToDate(d.Written), a = ToDate(d.Accessed), c = ToDate(d.Created);
                    if (a > used) used = a;
                    if (c > used) used = c;
                    Files.Add(new HogFile { Path = full, Size = size, LastUsed = used, Hidden = isHidden });
                }
            } while (FindNextFileW(h, out d));
        }
        finally { FindClose(h); }

        foreach (var s in subs)
        {
            long child = Scan(s.Key, s.Value);
            total += child;
            if (child > largestChild) largestChild = child;
        }

        Sizes[dir.TrimEnd('\\')] = total;
        // Report the folder where the space really is, not every parent above it.
        if (total >= MinFolder && largestChild < total * 0.8)
            Folders.Add(new HogFolder { Path = dir, Size = total, LargestChild = largestChild, Hidden = hidden });
        return total;
    }
}
"@

function Format-Size([long]$Bytes) {
    if ($Bytes -ge 1GB) { return "{0:N1} GB" -f ($Bytes / 1GB) }
    return "{0:N0} MB" -f ($Bytes / 1MB)
}

$root = (Resolve-Path -LiteralPath $Path).ProviderPath
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)

Write-Host "Scanning $root - read only, nothing will be deleted. This can take a few minutes..." -ForegroundColor Cyan

$scanner = New-Object HogScanner
$scanner.MinFile = [long]$MinFileMB * 1MB
$scanner.MinFolder = [long]$MinFolderMB * 1MB
$total = $scanner.Scan($root, $false)

Write-Host ""
Write-Host "Found $(Format-Size $total) in $($scanner.FileCount.ToString('N0')) files."
if ($scanner.Unreadable -gt 0) {
    Write-Host "$($scanner.Unreadable) folders could not be read, so their size is missing." -ForegroundColor Yellow
    if (-not $isAdmin) { Write-Host "Run PowerShell as administrator to include them." -ForegroundColor Yellow }
}

# Places that are hidden or easy to miss, with the safe way to shrink each one.
$sys = $env:SystemDrive
$win = $env:windir
$local = $env:LOCALAPPDATA
$roam = $env:APPDATA
$user = $env:USERPROFILE
$data = $env:ProgramData
$known = @(
    @("Windows.old (previous Windows)", "$sys\Windows.old", "Settings > System > Storage > Temporary files"),
    @("Windows upgrade files", "$sys\`$WINDOWS.~BT", "Settings > System > Storage > Temporary files"),
    @("Recycle Bin", "$sys\`$Recycle.Bin", "Check it, then empty it"),
    @("Windows Update downloads", "$win\SoftwareDistribution\Download", "Settings > System > Storage > Temporary files"),
    @("Windows Installer cache", "$win\Installer", "DO NOT delete: needed to update and uninstall apps"),
    @("Windows component store", "$win\WinSxS", "DO NOT delete: size is overstated. Use Disk Cleanup"),
    @("Windows crash dumps", "$win\LiveKernelReports", "Disk Cleanup as administrator"),
    @("Installer package cache", "$data\Package Cache", "DO NOT delete: needed to repair and uninstall apps"),
    @("Your temp files", "$local\Temp", "WinForge > System cleanup"),
    @("App crash dumps", "$local\CrashDumps", "WinForge > System cleanup"),
    @("Chrome data", "$local\Google\Chrome\User Data", "Clear cached files in Chrome, not the folder"),
    @("Edge data", "$local\Microsoft\Edge\User Data", "Clear cached files in Edge, not the folder"),
    @("Discord", "$roam\discord", "Cache folders rebuild themselves"),
    @("iPhone and iPad backups", "$roam\Apple Computer\MobileSync\Backup", "Delete old backups in iTunes"),
    @("iPhone and iPad backups", "$user\Apple\MobileSync\Backup", "Delete old backups in Apple Devices"),
    @("Docker disks", "$local\Docker", "docker system prune, then compact the disk"),
    @("npm cache", "$local\npm-cache", "npm cache clean --force"),
    @("pip cache", "$local\pip\Cache", "pip cache purge"),
    @("NuGet packages", "$user\.nuget\packages", "dotnet nuget locals all --clear"),
    @("Gradle cache", "$user\.gradle", "Delete the caches folder inside; it downloads again"),
    @("Android emulators", "$user\.android\avd", "Remove unused devices in Android Studio"),
    @("Ollama AI models", "$user\.ollama", "ollama list, then ollama rm <model>"),
    @("Hugging Face AI models", "$user\.cache\huggingface", "Delete models you no longer use")
)

Write-Host ""
Write-Host "=== HIDDEN OR EASY-TO-MISS LOCATIONS ===" -ForegroundColor Green
$rows = foreach ($k in $known) {
    $size = [long]0
    if ($scanner.Sizes.TryGetValue($k[1], [ref]$size) -and $size -ge 100MB) {
        [pscustomobject]@{ Bytes = $size; Size = Format-Size $size; What = $k[0]; "How to shrink it" = $k[2] }
    }
}
foreach ($f in $scanner.Files) {
    $name = [IO.Path]::GetFileName($f.Path)
    $tip = $null
    if ($name -eq "hiberfil.sys") { $tip = "Hibernation. 'powercfg /h off' removes it, and turns off hibernate and fast startup" }
    elseif ($name -eq "pagefile.sys") { $tip = "DO NOT delete: virtual memory, managed by Windows" }
    elseif ($name -eq "MEMORY.DMP") { $tip = "Crash dump. Disk Cleanup as administrator" }
    elseif ($name -eq "ext4.vhdx") { $tip = "WSL Linux disk. Never shrinks by itself; clean up inside, then compact" }
    if ($tip) { $rows = @($rows) + [pscustomobject]@{ Bytes = $f.Size; Size = Format-Size $f.Size; What = $name; "How to shrink it" = $tip } }
}
$rows = @($rows | Where-Object { $_ })
if ($rows.Count) { $rows | Sort-Object Bytes -Descending | Format-Table Size, What, "How to shrink it" -AutoSize -Wrap | Out-String | Write-Host }
else { Write-Host "Nothing above 100 MB." }

Write-Host "=== BIGGEST FOLDERS ===" -ForegroundColor Green
$scanner.Folders | Sort-Object Size -Descending | Select-Object -First $Top |
    Select-Object @{ n = "Size"; e = { Format-Size $_.Size } }, @{ n = "Hidden"; e = { if ($_.Hidden) { "yes" } } }, Path |
    Format-Table -AutoSize -Wrap | Out-String | Write-Host

Write-Host "=== LARGE FILES NOT USED FOR $UnusedDays DAYS ===" -ForegroundColor Green
$cutoff = (Get-Date).ToUniversalTime().AddDays(-$UnusedDays)
$systemFolders = @($win, $env:ProgramFiles, ${env:ProgramFiles(x86)}, $data) | Where-Object { $_ }
$old = @($scanner.Files | Where-Object {
    $f = $_
    $f.LastUsed -lt $cutoff -and -not ($systemFolders | Where-Object { $f.Path.StartsWith("$_\", [StringComparison]::OrdinalIgnoreCase) })
} | Sort-Object Size -Descending)
if ($old.Count) {
    $old | Select-Object -First $Top |
        Select-Object @{ n = "Size"; e = { Format-Size $_.Size } }, @{ n = "Last used"; e = { $_.LastUsed.ToString("yyyy-MM-dd") } },
            @{ n = "Hidden"; e = { if ($_.Hidden) { "yes" } } }, Path |
        Format-Table -AutoSize -Wrap | Out-String | Write-Host
    Write-Host "$($old.Count) files, $(Format-Size (($old | Measure-Object Size -Sum).Sum)) in total."
}
else { Write-Host "None found." }

Write-Host ""
Write-Host "'Last used' is a hint, not proof: Windows may not record every time a file is opened." -ForegroundColor Yellow
Write-Host "Check a file before deleting it. Files inside AppData usually belong to an app." -ForegroundColor Yellow
