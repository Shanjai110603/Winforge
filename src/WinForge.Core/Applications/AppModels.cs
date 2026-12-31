using WinForge.Common.Models;

namespace WinForge.Core.Applications;

public enum AppSource
{
    Registry,
    WinGet,
    StoreApp
}

public class InstalledAppItem
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string DisplayVersion { get; init; } = string.Empty;
    public string Publisher { get; init; } = string.Empty;
    public string? InstallDate { get; init; }
    public string? InstallLocation { get; init; }
    public string? UninstallString { get; init; }
    public string? QuietUninstallString { get; init; }
    public long EstimatedSizeBytes { get; init; }
    public AppSource Source { get; init; } = AppSource.Registry;
    public bool HasUpdateAvailable { get; set; }
    public string? AvailableVersion { get; set; }

    public string FormattedSize => FormatBytes(EstimatedSizeBytes);

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "Unknown size";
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

public enum LeftoverType
{
    Directory,
    File,
    RegistryKey
}

public class LeftoverItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public LeftoverType Type { get; init; }
    public string Path { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string Description { get; init; } = string.Empty;
    public bool IsSelected { get; set; } = true;

    public string FormattedSize
    {
        get
        {
            if (SizeBytes <= 0) return string.Empty;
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
