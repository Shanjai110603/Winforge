using Microsoft.Win32;
using WinForge.Common.Models;
using WinForge.Core.Storage;

namespace WinForge.Core.Privacy;

public interface IPrivacyService
{
    IReadOnlyList<PrivacySettingItem> GetPrivacySettings();
    Task<ActionResult> ToggleSettingAsync(string id);
    Task<ActionResult> ApplyAllRecommendationsAsync();
}

public class PrivacyService : IPrivacyService
{
    private const string AppDiagnosticsKey = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\appDiagnostics";
    private const string ActivityPolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\System";

    private readonly ICommandRunner _commands;

    public PrivacyService(ICommandRunner? commands = null)
    {
        _commands = commands ?? new CommandRunner();
    }

    public IReadOnlyList<PrivacySettingItem> GetPrivacySettings()
    {
        var list = new List<PrivacySettingItem>();

        // 1. Advertising ID
        var adEnabled = ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", defaultValue: 1);
        list.Add(new PrivacySettingItem
        {
            Id = "advertising-id",
            Title = "Personalized Advertising ID",
            Description = "Let apps use advertising ID to provide personalized ads across Microsoft Store apps.",
            Category = PrivacyCategory.Advertising,
            CurrentState = adEnabled == 0 ? "Disabled" : "Enabled",
            IsPrivate = adEnabled == 0,
            RecommendedValue = "Disabled",
            Impact = "Prevents ad networks from creating a persistent profile across Windows apps."
        });

        // 2. Tailored Experiences
        var tailored = ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", defaultValue: 1);
        list.Add(new PrivacySettingItem
        {
            Id = "tailored-experiences",
            Title = "Tailored Diagnostic Experiences",
            Description = "Allow Microsoft to use your diagnostic data to offer personalized tips, ads, and recommendations.",
            Category = PrivacyCategory.Suggestions,
            CurrentState = tailored == 0 ? "Disabled" : "Enabled",
            IsPrivate = tailored == 0,
            RecommendedValue = "Disabled",
            Impact = "Stops targeted product recommendations based on device telemetry."
        });

        // 3. Feedback Frequency
        var siuf = ReadDword(Registry.CurrentUser, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", defaultValue: 1);
        list.Add(new PrivacySettingItem
        {
            Id = "feedback-frequency",
            Title = "Windows Feedback Prompts",
            Description = "Controls how often Windows requests user feedback and survey prompts in the background.",
            Category = PrivacyCategory.Diagnostics,
            CurrentState = siuf == 0 ? "Never" : "Automatic",
            IsPrivate = siuf == 0,
            RecommendedValue = "Never",
            Impact = "Disables intrusive background feedback notification popups."
        });

        // 4. Activity History
        var actHistory = ReadDword(Registry.LocalMachine, ActivityPolicyKey, "PublishUserActivities", defaultValue: 1);
        list.Add(new PrivacySettingItem
        {
            Id = "activity-history",
            Title = "Publish User Activity History",
            Description = "Broadcasts local user app launch and document activity history to the Windows activity feed.",
            Category = PrivacyCategory.Telemetry,
            CurrentState = actHistory == 0 ? "Disabled" : "Enabled",
            IsPrivate = actHistory == 0,
            RecommendedValue = "Disabled",
            Impact = "Keeps your timeline and recent application usage local to this machine."
        });

        // 5. App Diagnostics Access
        var appDiag = ReadString(Registry.CurrentUser, AppDiagnosticsKey, "Value", defaultValue: "Allow");
        list.Add(new PrivacySettingItem
        {
            Id = "app-diagnostics",
            Title = "Third-Party App Diagnostics Access",
            Description = "Allow installed desktop and store apps to access diagnostic information about other apps.",
            Category = PrivacyCategory.Diagnostics,
            CurrentState = appDiag.Equals("Deny", StringComparison.OrdinalIgnoreCase) ? "Deny" : "Allow",
            IsPrivate = appDiag.Equals("Deny", StringComparison.OrdinalIgnoreCase),
            RecommendedValue = "Deny",
            Impact = "Prevents third-party software from peeking into other running software metadata."
        });

        return list;
    }

    public async Task<ActionResult> ToggleSettingAsync(string id)
    {
        var settings = GetPrivacySettings();
        var item = settings.FirstOrDefault(s => s.Id == id);
        if (item == null) return ActionResult.Fail("Setting not found.");

        bool targetPrivate = !item.IsPrivate;

        try
        {
            switch (id)
            {
                case "advertising-id":
                    WriteDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", targetPrivate ? 0 : 1);
                    break;

                case "tailored-experiences":
                    WriteDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", targetPrivate ? 0 : 1);
                    break;

                case "feedback-frequency":
                    if (targetPrivate) WriteDword(Registry.CurrentUser, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0);
                    else DeleteValue(Registry.CurrentUser, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod");
                    break;

                case "app-diagnostics":
                    WriteString(Registry.CurrentUser, AppDiagnosticsKey, "Value", targetPrivate ? "Deny" : "Allow");
                    break;

                case "activity-history":
                    // For the whole PC, so Windows asks for administrator permission.
                    var arguments = targetPrivate
                        ? $"add \"HKLM\\{ActivityPolicyKey}\" /v PublishUserActivities /t REG_DWORD /d 0 /f"
                        : $"delete \"HKLM\\{ActivityPolicyKey}\" /v PublishUserActivities /f";
                    var exitCode = await _commands.RunElevatedAsync(Path.Combine(Environment.SystemDirectory, "reg.exe"), arguments);
                    if (exitCode == null) return ActionResult.Fail($"{item.Title} was not changed, because administrator permission was not given.");
                    break;

                default:
                    return ActionResult.Fail($"{item.Title} cannot be changed here.");
            }

            // Work settings can be locked by an administrator, so look at what Windows uses now.
            return GetPrivacySettings().First(s => s.Id == id).IsPrivate == targetPrivate
                ? ActionResult.Ok($"{item.Title}: {(targetPrivate ? "turned off" : "back to the Windows default")}.")
                : ActionResult.Fail($"Windows did not accept the change to {item.Title}.");
        }
        catch (Exception ex)
        {
            return ActionResult.Fail($"{item.Title} could not be changed: {ex.Message}");
        }
    }

    public async Task<ActionResult> ApplyAllRecommendationsAsync()
    {
        int applied = 0;
        var failures = new List<string>();
        foreach (var setting in GetPrivacySettings().Where(s => !s.IsPrivate))
        {
            var result = await ToggleSettingAsync(setting.Id);
            if (result.Success) applied++;
            else failures.Add(result.Message);
        }

        if (failures.Count > 0) return ActionResult.Fail($"{applied} settings changed. {string.Join(" ", failures)}");
        return ActionResult.Ok(applied == 0 ? "All settings were private already." : $"{applied} settings changed.", applied);
    }

    private static int ReadDword(RegistryKey root, string subKey, string valueName, int defaultValue)
    {
        try
        {
            using var key = root.OpenSubKey(subKey);
            return key?.GetValue(valueName) as int? ?? defaultValue;
        }
        catch
        {
            return defaultValue;
        }
    }

    private static string ReadString(RegistryKey root, string subKey, string valueName, string defaultValue)
    {
        try
        {
            using var key = root.OpenSubKey(subKey);
            return key?.GetValue(valueName) as string ?? defaultValue;
        }
        catch
        {
            return defaultValue;
        }
    }

    private static void WriteDword(RegistryKey root, string subKey, string valueName, int val)
    {
        using var key = root.CreateSubKey(subKey);
        key.SetValue(valueName, val, RegistryValueKind.DWord);
    }

    private static void DeleteValue(RegistryKey root, string subKey, string valueName)
    {
        using var key = root.OpenSubKey(subKey, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    private static void WriteString(RegistryKey root, string subKey, string valueName, string val)
    {
        using var key = root.CreateSubKey(subKey);
        key.SetValue(valueName, val, RegistryValueKind.String);
    }
}
