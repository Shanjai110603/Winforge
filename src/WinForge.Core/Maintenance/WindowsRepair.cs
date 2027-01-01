using System.ComponentModel;
using System.Diagnostics;
using WinForge.Common.Models;

namespace WinForge.Core.Maintenance;

/// <summary>Starts the repair tools of Windows: DISM renews the store of system files, then SFC repairs from it.</summary>
public static class WindowsRepair
{
    /// <summary>Both run in a visible window, because they take long and only they know how far they are.</summary>
    public static string GetArguments(string systemFolder)
    {
        string dism = Path.Combine(systemFolder, "Dism.exe"), sfc = Path.Combine(systemFolder, "sfc.exe");
        // "&", so that SFC also runs if DISM found no internet connection
        return $"/d /s /c \"title WinForge - Repair Windows files & \"{dism}\" /Online /Cleanup-Image /RestoreHealth & \"{sfc}\" /scannow & pause\"";
    }

    public static ActionResult Start()
    {
        const int cancelledByUser = 1223;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), GetArguments(Environment.SystemDirectory))
            {
                UseShellExecute = true,
                Verb = "runas"
            });
            return ActionResult.Ok("The repair runs in its own window and shows its result there. Do not turn off the PC until it is done.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == cancelledByUser)
        {
            return ActionResult.Fail("The repair was not started, because administrator permission was not given.");
        }
        catch (Win32Exception ex)
        {
            return ActionResult.Fail($"The repair could not be started: {ex.Message}");
        }
    }
}
