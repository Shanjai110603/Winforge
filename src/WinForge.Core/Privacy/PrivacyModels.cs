using WinForge.Common.Models;

namespace WinForge.Core.Privacy;

public enum PrivacyCategory
{
    Telemetry,
    Advertising,
    Location,
    Diagnostics,
    Suggestions
}

public class PrivacySettingItem
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public PrivacyCategory Category { get; init; }
    public string CurrentState { get; set; } = string.Empty;
    public bool IsPrivate { get; set; }
    public string RecommendedValue { get; init; } = string.Empty;
    public string Impact { get; init; } = string.Empty;

    public string StatusBadge => IsPrivate ? "Protected (Private)" : "Tracking Enabled";
}
