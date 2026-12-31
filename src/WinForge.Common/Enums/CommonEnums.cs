namespace WinForge.Common.Enums;

/// <summary>
/// Defines the safety and risk classification for any WinForge action.
/// WinForge principle: Never behave like a dangerous 'one-click booster'.
/// </summary>
public enum ActionRisk
{
    /// <summary>
    /// Purely informational or non-destructive action (e.g. read, copy path, analyze).
    /// </summary>
    Safe = 0,

    /// <summary>
    /// Modifies user-level files or configurations that can be reviewed first (e.g. rename, move, clean temp).
    /// </summary>
    Review = 1,

    /// <summary>
    /// Modifies system-level configurations, services, or uninstalls software (requires confirmation).
    /// </summary>
    Dangerous = 2,

    /// <summary>
    /// Irreversible actions (e.g. secure file shredding, permanent registry wipe).
    /// </summary>
    Irreversible = 3
}

public enum ModuleCategory
{
    Dashboard,
    Search,
    Files,
    Storage,
    Applications,
    Performance,
    System,
    Input,
    Windows,
    Clipboard,
    Media,
    Developer,
    Network,
    Audio,
    Privacy,
    Gaming,
    Automation,
    Plugins,
    Settings
}

public enum PermissionType
{
    FileRead,
    FileWrite,
    ProcessRead,
    ProcessControl,
    NetworkAccess,
    KeyboardInterception,
    MouseInterception,
    WindowManagement,
    RegistryRead,
    RegistryWrite,
    ServiceControl,
    AdministratorElevation
}

public enum ProfileType
{
    Balanced,
    Performance,
    Battery,
    Gaming,
    Developer,
    Recording,
    Custom
}

public enum OperationStatus
{
    Pending,
    Running,
    Paused,
    Completed,
    Failed,
    Cancelled
}
