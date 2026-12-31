using System.Diagnostics;
using Microsoft.Win32;
using WinForge.Common.Models;

namespace WinForge.Core.Shell;

public interface IExplorerContextMenuManager
{
    bool IsRegistered();
    ActionResult Register();
    ActionResult Unregister();
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class ExplorerContextMenuManager : IExplorerContextMenuManager
{
    private const string FileSubKey = @"Software\Classes\*\shell\WinForge";
    private const string FileHashSubKey = @"Software\Classes\*\shell\WinForgeHash";
    private const string DirSubKey = @"Software\Classes\Directory\shell\WinForge";
    private const string DirRenameSubKey = @"Software\Classes\Directory\shell\WinForgeRename";
    private const string BackgroundSubKey = @"Software\Classes\Directory\Background\shell\WinForge";

    public bool IsRegistered()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(FileSubKey, false);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    public ActionResult Register()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath))
            {
                exePath = Process.GetCurrentProcess().MainModule?.FileName ?? "WinForge.App.exe";
            }

            // 1. All Files context entry
            using (var fileKey = Registry.CurrentUser.CreateSubKey(FileSubKey))
            {
                fileKey.SetValue("", "Open in WinForge PowerTools");
                fileKey.SetValue("Icon", $"\"{exePath}\"");
                using var cmdKey = fileKey.CreateSubKey("command");
                cmdKey.SetValue("", $"\"{exePath}\" \"%1\"");
            }

            // 2. All Files Checksum / Hash Verifier
            using (var hashKey = Registry.CurrentUser.CreateSubKey(FileHashSubKey))
            {
                hashKey.SetValue("", "Verify Checksums in WinForge");
                hashKey.SetValue("Icon", $"\"{exePath}\"");
                using var cmdKey = hashKey.CreateSubKey("command");
                cmdKey.SetValue("", $"\"{exePath}\" --hash \"%1\"");
            }

            // 3. Directory Storage Analysis context entry
            using (var dirKey = Registry.CurrentUser.CreateSubKey(DirSubKey))
            {
                dirKey.SetValue("", "Analyze in WinForge Storage Studio");
                dirKey.SetValue("Icon", $"\"{exePath}\"");
                using var cmdKey = dirKey.CreateSubKey("command");
                cmdKey.SetValue("", $"\"{exePath}\" --analyze \"%1\"");
            }

            // 4. Directory Bulk Rename context entry
            using (var renameKey = Registry.CurrentUser.CreateSubKey(DirRenameSubKey))
            {
                renameKey.SetValue("", "Bulk Rename with WinForge");
                renameKey.SetValue("Icon", $"\"{exePath}\"");
                using var cmdKey = renameKey.CreateSubKey("command");
                cmdKey.SetValue("", $"\"{exePath}\" --rename \"%1\"");
            }

            // 5. Directory Background context entry
            using (var bgKey = Registry.CurrentUser.CreateSubKey(BackgroundSubKey))
            {
                bgKey.SetValue("", "WinForge PowerTools Here");
                bgKey.SetValue("Icon", $"\"{exePath}\"");
                using var cmdKey = bgKey.CreateSubKey("command");
                cmdKey.SetValue("", $"\"{exePath}\" --dir \"%V\"");
            }

            return ActionResult.Ok("WinForge Explorer context menu entries registered successfully in HKCU.");
        }
        catch (Exception ex)
        {
            return ActionResult.Fail($"Failed to register context menu: {ex.Message}");
        }
    }

    public ActionResult Unregister()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(FileSubKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(FileHashSubKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(DirSubKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(DirRenameSubKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(BackgroundSubKey, false);
            return ActionResult.Ok("WinForge Explorer context menu entries removed cleanly.");
        }
        catch (Exception ex)
        {
            return ActionResult.Fail($"Failed to unregister context menu: {ex.Message}");
        }
    }
}
