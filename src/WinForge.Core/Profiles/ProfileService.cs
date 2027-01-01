using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Events;

namespace WinForge.Core.Profiles;

public interface IProfileService
{
    ProfileType Current { get; }

    /// <summary>Changes the Windows power setting to match the profile, and announces the profile only if that worked.</summary>
    ActionResult Activate(ProfileType profile);
}

public class ProfileService : IProfileService
{
    private readonly IPowerModeController _power;
    private readonly IEventBus? _eventBus;
    private readonly object _lock = new();

    public ProfileType Current { get; private set; }

    /// <param name="lastUsed">Kept if Windows still has the matching setting. Several profiles share one, so Windows alone cannot tell which it was.</param>
    public ProfileService(IPowerModeController power, IEventBus? eventBus = null, ProfileType? lastUsed = null)
    {
        _power = power;
        _eventBus = eventBus;
        var mode = power.GetMode();
        if (lastUsed is { } last && mode != null && Describe(last)?.Mode == mode)
        {
            Current = last;
            return;
        }
        Current = mode switch
        {
            PowerMode.HighPerformance => ProfileType.Performance,
            PowerMode.PowerSaver => ProfileType.Battery,
            _ => ProfileType.Balanced
        };
    }

    public ActionResult Activate(ProfileType profile)
    {
        if (Describe(profile) is not { } setting) return ActionResult.Fail($"The {profile} profile has no settings to apply.");

        lock (_lock)
        {
            if (!_power.SetMode(setting.Mode)) return ActionResult.Fail($"Windows did not accept the change to {setting.Name}. The profile was not switched.");
            Current = profile;
        }

        _eventBus?.Publish(new ProfileActivatedEvent(profile.ToString().ToLowerInvariant(), profile, profile.ToString()));
        return ActionResult.Ok($"{profile} profile is on: Windows now uses {setting.Name}.");
    }

    private static (PowerMode Mode, string Name)? Describe(ProfileType profile) => profile switch
    {
        ProfileType.Balanced or ProfileType.Developer => (PowerMode.Balanced, "balanced power"),
        ProfileType.Performance or ProfileType.Gaming or ProfileType.Recording => (PowerMode.HighPerformance, "best performance"),
        ProfileType.Battery => (PowerMode.PowerSaver, "power saving"),
        _ => null
    };
}
