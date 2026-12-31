using System.Diagnostics;
using Microsoft.Win32;
using WinForge.Common.Models;

namespace WinForge.Core.Startup;

public interface IStartupManagerService
{
    bool IsStartupEnabled();
    ActionResult EnableStartup(bool delayed = true);
    ActionResult DisableStartup();
}

public class StartupManagerService : IStartupManagerService
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "WinForge";

    public bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, false);
            var val = key?.GetValue(AppValueName) as string;
            return !string.IsNullOrEmpty(val);
        }
        catch
        {
            return false;
        }
    }

    public ActionResult EnableStartup(bool delayed = true)
    {
        try
        {
            var exePath = Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrEmpty(exePath))
            {
                exePath = Environment.ProcessPath ?? "WinForge.App.exe";
            }

            var command = delayed ? $"\"{exePath}\" --startup-delayed" : $"\"{exePath}\"";

            using var key = Registry.CurrentUser.CreateSubKey(RunSubKey);
            key.SetValue(AppValueName, command, RegistryValueKind.String);

            return ActionResult.Ok("WinForge registered for Windows startup" + (delayed ? " with delayed launch." : "."));
        }
        catch (Exception ex)
        {
            return ActionResult.Fail($"Failed to enable startup: {ex.Message}");
        }
    }

    public ActionResult DisableStartup()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, true);
            if (key != null && key.GetValue(AppValueName) != null)
            {
                key.DeleteValue(AppValueName, false);
                return ActionResult.Ok("WinForge removed from Windows startup.");
            }
            return ActionResult.Ok("WinForge is not currently registered for startup.");
        }
        catch (Exception ex)
        {
            return ActionResult.Fail($"Failed to disable startup: {ex.Message}");
        }
    }
}
