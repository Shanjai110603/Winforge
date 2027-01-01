using System.Runtime.InteropServices;

namespace WinForge.Core.Profiles;

public enum PowerMode
{
    Balanced,
    HighPerformance,
    PowerSaver
}

public interface IPowerModeController
{
    /// <summary>What Windows uses now, or null if it cannot be read.</summary>
    PowerMode? GetMode();

    /// <summary>True only if Windows accepted the change.</summary>
    bool SetMode(PowerMode mode);
}

/// <summary>
/// Switches the Windows power plan. Many laptops only have the Balanced plan and use a
/// "power mode" on top of it instead, so that is used where the plan does not exist.
/// </summary>
public class WindowsPowerModeController : IPowerModeController
{
    private static readonly Guid BalancedPlan = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid HighPerformancePlan = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly Guid PowerSaverPlan = new("a1841308-3541-4fab-bc81-f71556f20b4a");

    private static readonly Guid BalancedOverlay = Guid.Empty;
    private static readonly Guid BestPerformanceOverlay = new("ded574b5-45a0-4f42-8737-46345c09c238");
    private static readonly Guid BestEfficiencyOverlay = new("961cc777-2547-4f9d-8174-7d86181b8a7a");

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr rootKey, out IntPtr activePolicy);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr rootKey, in Guid scheme);

    [DllImport("powrprof.dll")]
    private static extern uint PowerEnumerate(IntPtr rootKey, IntPtr scheme, IntPtr subGroup, uint accessFlags, uint index, out Guid buffer, ref uint bufferSize);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveOverlayScheme(Guid overlay);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActualOverlayScheme(out Guid overlay);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    public PowerMode? GetMode()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var plan = GetActivePlan();
        if (plan == null) return null;
        if (plan == HighPerformancePlan) return PowerMode.HighPerformance;
        if (plan == PowerSaverPlan) return PowerMode.PowerSaver;

        var overlay = GetOverlay();
        if (overlay == BestPerformanceOverlay) return PowerMode.HighPerformance;
        if (overlay == BestEfficiencyOverlay) return PowerMode.PowerSaver;
        return PowerMode.Balanced;
    }

    public bool SetMode(PowerMode mode)
    {
        if (!OperatingSystem.IsWindows()) return false;

        if (mode != PowerMode.Balanced)
        {
            var plan = mode == PowerMode.HighPerformance ? HighPerformancePlan : PowerSaverPlan;
            if (PlanExists(plan) && SetPlan(plan)) return true;
        }

        if (!SetPlan(BalancedPlan)) return false;
        var overlaySet = SetOverlay(mode switch
        {
            PowerMode.HighPerformance => BestPerformanceOverlay,
            PowerMode.PowerSaver => BestEfficiencyOverlay,
            _ => BalancedOverlay
        });
        // Desktops have no power modes. For Balanced the plan alone is enough.
        return overlaySet || mode == PowerMode.Balanced;
    }

    private static bool SetPlan(Guid plan) => PowerSetActiveScheme(IntPtr.Zero, plan) == 0 && GetActivePlan() == plan;

    private static Guid? GetActivePlan()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var pointer) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(pointer); }
        finally { LocalFree(pointer); }
    }

    private static bool PlanExists(Guid plan)
    {
        const uint accessScheme = 16;
        for (uint index = 0; ; index++)
        {
            uint size = 16;
            if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, accessScheme, index, out var found, ref size) != 0) return false;
            if (found == plan) return true;
        }
    }

    private static bool SetOverlay(Guid overlay)
    {
        try { return PowerSetActiveOverlayScheme(overlay) == 0; }
        catch (EntryPointNotFoundException) { return false; }
    }

    private static Guid? GetOverlay()
    {
        try { return PowerGetActualOverlayScheme(out var overlay) == 0 ? overlay : null; }
        catch (EntryPointNotFoundException) { return null; }
    }
}
