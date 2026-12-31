using System;
using WinForge.Core.Hardware;

namespace WinForge.Core.Logging;

public enum SmartLogCategory
{
    AppCrash,
    SystemHardware,
    SecuritySignIn,
    WinForgeAudit
}

public class SmartLogItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public SmartLogCategory Category { get; init; } = SmartLogCategory.AppCrash;
    public HealthRating Severity { get; init; } = HealthRating.Warning;
    public string Title { get; init; } = string.Empty;
    public string SourceAppOrDevice { get; init; } = string.Empty;
    public int EventId { get; init; }
    public string PlainEnglishSummary { get; init; } = string.Empty;
    public string WhyItMatters { get; init; } = string.Empty;
    public string RecommendedAction { get; init; } = string.Empty;
    public string RawDetails { get; init; } = string.Empty;

    public string FormattedTime => Timestamp.ToLocalTime().ToString("g");

    public string SeverityIcon => Severity switch
    {
        HealthRating.Critical => "🔴",
        HealthRating.Warning => "🟡",
        HealthRating.Good => "🟢",
        _ => "ℹ️"
    };

    public string CategoryDisplayName => Category switch
    {
        SmartLogCategory.AppCrash => "App Crash",
        SmartLogCategory.SystemHardware => "System & Hardware",
        SmartLogCategory.SecuritySignIn => "Security & Sign-in",
        SmartLogCategory.WinForgeAudit => "WinForge Modification",
        _ => "General Log"
    };
}
