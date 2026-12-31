using WinForge.Common.Models;

namespace WinForge.Core.Input;

public enum InputDeviceType
{
    Keyboard,
    Mouse,
    Trackpad
}

public record InputDeviceItem
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Manufacturer { get; init; } = string.Empty;
    public InputDeviceType DeviceType { get; init; }
    public bool IsPrimary { get; init; }
    public uint TotalReportedKeys { get; init; }
    public uint TotalReportedButtons { get; init; }
    public bool HasHorizontalWheel { get; init; }
}

public class RemapRuleItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string TriggerKey { get; set; } = string.Empty;
    public string TargetAction { get; set; } = string.Empty;
    public string TargetCategory { get; set; } = "Remap"; // "Remap", "Macro", "App Shortcut"
    public bool IsHoldModifier { get; set; }
    public string? AppSpecificFilter { get; set; }
    public bool IsEnabled { get; set; } = true;

    public string FormattedRule => $"{TriggerKey} ➔ {TargetAction}{(IsHoldModifier ? " (Hold)" : "")}";
}

public class KeyChordItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Key1 { get; set; } = string.Empty;
    public string Key2 { get; set; } = string.Empty;
    public int MaxDelayMs { get; set; } = 50;
    public string ActionDescription { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;

    public string FormattedChord => $"[{Key1} + {Key2}] simultaneously ➔ {ActionDescription}";
}

public class MouseEnhancementSettings
{
    public int PointerSensitivity { get; set; } = 10; // 1-20
    public bool EnhancedPrecision { get; set; } = true;
    public int VerticalScrollLines { get; set; } = 3;
    public bool SmoothScrollEnabled { get; set; } = true;
}
