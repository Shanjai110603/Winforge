using Microsoft.Win32;
using WinForge.Common.Models;

namespace WinForge.Core.Privacy;

public interface IPrivacyService
{
    IReadOnlyList<PrivacySettingItem> GetPrivacySettings();
    Task<ActionResult> ToggleSettingAsync(string id);
    Task<ActionResult> ApplyAllRecommendationsAsync();
}

public class PrivacyService : IPrivacyService
{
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
        var actHistory = ReadDword(Registry.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", defaultValue: 1);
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
        var appDiag = ReadString(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\DeviceAccess\Global\{C1D23ACC-752B-4BE4-BDAE-7D37F3927074}", "Value", defaultValue: "Allow");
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

    public Task<ActionResult> ToggleSettingAsync(string id)
    {
        var settings = GetPrivacySettings();
        var item = settings.FirstOrDefault(s => s.Id == id);
        if (item == null) return Task.FromResult(ActionResult.Fail("Setting not found."));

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
                    WriteDword(Registry.CurrentUser, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", targetPrivate ? 0 : 1);
                    break;

                case "app-diagnostics":
                    WriteString(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\DeviceAccess\Global\{C1D23ACC-752B-4BE4-BDAE-7D37F3927074}", "Value", targetPrivate ? "Deny" : "Allow");
                    break;

                default:
                    return Task.FromResult(ActionResult.Fail($"Setting {id} requires administrative elevation."));
            }

            return Task.FromResult(ActionResult.Ok($"Updated {item.Title} to {(targetPrivate ? "Protected (Private)" : "Default")}."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ActionResult.Fail($"Failed to update setting: {ex.Message}"));
        }
    }

    public async Task<ActionResult> ApplyAllRecommendationsAsync()
    {
        int applied = 0;
        var settings = GetPrivacySettings();

        foreach (var s in settings.Where(x => !x.IsPrivate))
        {
            var res = await ToggleSettingAsync(s.Id);
            if (res.Success) applied++;
        }

        return ActionResult.Ok($"Successfully hardened {applied} Windows privacy & telemetry settings.");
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

    private static void WriteString(RegistryKey root, string subKey, string valueName, string val)
    {
        using var key = root.CreateSubKey(subKey);
        key.SetValue(valueName, val, RegistryValueKind.String);
    }
}
