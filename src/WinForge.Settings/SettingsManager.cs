using System.Text.Json;
using WinForge.Database.Repositories;

namespace WinForge.Settings;

public record GeneralSettings
{
    public bool StartWithWindows { get; init; } = false;
    public bool MinimizeToTray { get; init; } = true;
    public bool CloseToTray { get; init; } = true;
    public bool EnableExplorerContextMenu { get; init; } = false;
    /// <summary>Keep copied text in Clipboard Studio. It stays in memory and is never written to disk.</summary>
    public bool RecordClipboard { get; init; } = true;
    public string LastProfile { get; init; } = string.Empty;
    public string Language { get; init; } = "en-US";
    public bool TelemetryEnabled { get; init; } = false; // Spec §118: Strictly default OFF
}

public record AppearanceSettings
{
    public string Theme { get; init; } = "System"; // Light, Dark, System
    public bool UseMicaBackdrop { get; init; } = true;
    public bool UseAcrylicFlyouts { get; init; } = true;
    public bool ShowSidebarIcons { get; init; } = true;
}

public record SafetySettings
{
    public bool ConfirmDangerousActions { get; init; } = true;
    public bool CreateUndoSnapshotByDefault { get; init; } = true;
    public bool PreventSystemFileModifications { get; init; } = true;
    public int MaxAuditLogRetentionDays { get; init; } = 90;
}

public record HotkeySettings
{
    public string UniversalSearchHotkey { get; init; } = "Alt+Space";
    public string QuickSnipHotkey { get; init; } = "Win+Shift+S";
    public string ClipboardStudioHotkey { get; init; } = "Win+V";
}

public record StorageSettings
{
    public int UnusedDays { get; init; } = 180;
    public int LargeFileMegabytes { get; init; } = 100;

    /// <summary>Off unless the user asks: it scans the whole system drive once a month.</summary>
    public bool MonthlyGrowthCheck { get; init; }
    public DateTime LastGrowthCheckUtc { get; init; }

    /// <summary>Files and folders no deletion tool may remove.</summary>
    public IReadOnlyList<string> AlwaysKeep { get; init; } = Array.Empty<string>();
}

public interface ISettingsManager
{
    StorageSettings Storage { get; }
    void UpdateStorage(Func<StorageSettings, StorageSettings> update);
    GeneralSettings General { get; }
    AppearanceSettings Appearance { get; }
    SafetySettings Safety { get; }
    HotkeySettings Hotkeys { get; }

    void UpdateGeneral(Func<GeneralSettings, GeneralSettings> update);
    void UpdateAppearance(Func<AppearanceSettings, AppearanceSettings> update);
    void UpdateSafety(Func<SafetySettings, SafetySettings> update);
    void UpdateHotkeys(Func<HotkeySettings, HotkeySettings> update);
    void LoadAll();
}

public class SettingsManager : ISettingsManager
{
    private readonly ISettingsRepository _repo;

    public GeneralSettings General { get; private set; } = new();
    public AppearanceSettings Appearance { get; private set; } = new();
    public SafetySettings Safety { get; private set; } = new();
    public HotkeySettings Hotkeys { get; private set; } = new();
    public StorageSettings Storage { get; private set; } = new();

    public SettingsManager(ISettingsRepository repo)
    {
        _repo = repo;
        LoadAll();
    }

    public void LoadAll()
    {
        General = LoadSection<GeneralSettings>("General");
        Appearance = LoadSection<AppearanceSettings>("Appearance");
        Safety = LoadSection<SafetySettings>("Safety");
        Hotkeys = LoadSection<HotkeySettings>("Hotkeys");
        Storage = LoadSection<StorageSettings>("Storage");
    }

    public void UpdateGeneral(Func<GeneralSettings, GeneralSettings> update)
    {
        General = update(General);
        SaveSection("General", General);
    }

    public void UpdateAppearance(Func<AppearanceSettings, AppearanceSettings> update)
    {
        Appearance = update(Appearance);
        SaveSection("Appearance", Appearance);
    }

    public void UpdateSafety(Func<SafetySettings, SafetySettings> update)
    {
        Safety = update(Safety);
        SaveSection("Safety", Safety);
    }

    public void UpdateHotkeys(Func<HotkeySettings, HotkeySettings> update)
    {
        Hotkeys = update(Hotkeys);
        SaveSection("Hotkeys", Hotkeys);
    }

    public void UpdateStorage(Func<StorageSettings, StorageSettings> update)
    {
        Storage = update(Storage);
        SaveSection("Storage", Storage);
    }

    private T LoadSection<T>(string section) where T : new()
    {
        var json = _repo.Get($"Section_{section}");
        if (string.IsNullOrEmpty(json)) return new T();
        try
        {
            return JsonSerializer.Deserialize<T>(json) ?? new T();
        }
        catch
        {
            return new T();
        }
    }

    private void SaveSection<T>(string section, T data)
    {
        var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
        _repo.Set($"Section_{section}", json);
    }
}
