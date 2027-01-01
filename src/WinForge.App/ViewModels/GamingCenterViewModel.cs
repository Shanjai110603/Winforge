using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Profiles;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public record GameLauncherItem
{
    public string Name { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public bool IsInstalled { get; init; }
    public string IconGlyph { get; init; } = "\uE7FC";
}

public record RunningGameItem
{
    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public double RamMb { get; init; }
    public string FormattedRam => $"{RamMb:N0} MB";
}

public partial class GamingCenterViewModel : ObservableObject
{
    private readonly WinForge.Core.Profiles.IProfileService _profiles;
    private readonly WinForge.Core.Profiles.IPowerModeController _power;
    private readonly IAuditRepository _auditRepository;

    [ObservableProperty]
    private bool _isGameModeEnabled;

    [ObservableProperty]
    private bool _isHagsEnabled;

    [ObservableProperty]
    private string _powerModeText = "Unknown";

    public static string OnOff(bool isOn) => isOn ? "On" : "Off";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    public ObservableCollection<GameLauncherItem> DetectedLaunchers { get; } = new();
    public ObservableCollection<RunningGameItem> ActiveGames { get; } = new();

    public GamingCenterViewModel(WinForge.Core.Profiles.IProfileService profiles, WinForge.Core.Profiles.IPowerModeController power, IAuditRepository auditRepository)
    {
        _profiles = profiles;
        _power = power;
        _auditRepository = auditRepository;

        RefreshHardwareAndGameStatus();
    }

    [RelayCommand]
    public void RefreshHardwareAndGameStatus()
    {
        // 1. Query Windows Game Mode from Registry
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar");
            var val = key?.GetValue("AutoGameModeEnabled");
            IsGameModeEnabled = val == null || Convert.ToInt32(val) != 0; // Windows has it on unless it was turned off
        }
        catch
        {
            IsGameModeEnabled = true;
        }

        // 2. Query Hardware-Accelerated GPU Scheduling (HAGS)
        try
        {
            using var hagsKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers");
            var hagsVal = hagsKey?.GetValue("HwSchMode");
            IsHagsEnabled = hagsVal != null && Convert.ToInt32(hagsVal) == 2;
        }
        catch
        {
            IsHagsEnabled = false;
        }

        PowerModeText = _power.GetMode() switch
        {
            PowerMode.HighPerformance => "Best performance",
            PowerMode.PowerSaver => "Power saving",
            PowerMode.Balanced => "Balanced",
            _ => "Unknown"
        };

        // 3. Scan Installed Game Launchers
        DetectedLaunchers.Clear();

        // Steam
        string steamPath = string.Empty;
        try
        {
            using var steamKey = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            steamPath = steamKey?.GetValue("SteamPath") as string ?? string.Empty;
        }
        catch { }
        if (string.IsNullOrEmpty(steamPath))
        {
            var defaultSteam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam", "steam.exe");
            if (File.Exists(defaultSteam)) steamPath = defaultSteam;
        }
        DetectedLaunchers.Add(new GameLauncherItem
        {
            Name = "Steam",
            Path = steamPath,
            IsInstalled = !string.IsNullOrEmpty(steamPath) && (Directory.Exists(steamPath) || File.Exists(steamPath)),
            IconGlyph = "\uE7FC"
        });

        // Epic Games
        var epicExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Epic Games", "Launcher", "Portal", "Binaries", "Win64", "EpicGamesLauncher.exe");
        DetectedLaunchers.Add(new GameLauncherItem
        {
            Name = "Epic Games Launcher",
            Path = epicExe,
            IsInstalled = File.Exists(epicExe),
            IconGlyph = "\uE71E"
        });

        // Xbox App / Microsoft Gaming Services
        var xboxPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "XboxPcApp.exe");
        DetectedLaunchers.Add(new GameLauncherItem
        {
            Name = "Xbox PC App",
            Path = xboxPath,
            IsInstalled = File.Exists(xboxPath),
            IconGlyph = "\uE7FC"
        });

        // Riot Games
        var riotExe = @"C:\Riot Games\Riot Client\RiotClientServices.exe";
        DetectedLaunchers.Add(new GameLauncherItem
        {
            Name = "Riot Client",
            Path = riotExe,
            IsInstalled = File.Exists(riotExe),
            IconGlyph = "\uE7BE"
        });

        foreach (var missing in DetectedLaunchers.Where(l => !l.IsInstalled).ToList()) DetectedLaunchers.Remove(missing);

        // 4. Running games
        ActiveGames.Clear();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.SessionId == 0 || !GameDetector.IsGame(process.MainModule?.FileName)) continue;
                    ActiveGames.Add(new RunningGameItem
                    {
                        ProcessId = process.Id,
                        ProcessName = process.ProcessName,
                        WindowTitle = string.IsNullOrWhiteSpace(process.MainWindowTitle) ? process.ProcessName : process.MainWindowTitle,
                        RamMb = Math.Round(process.WorkingSet64 / (1024.0 * 1024), 1)
                    });
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { } // Protected, or just closed
            }
        }

        StatusMessage = $"{DetectedLaunchers.Count} game launchers installed. {ActiveGames.Count} games running.";
    }

    [RelayCommand]
    public async Task BoostGamingPerformanceAsync()
    {
        IsBusy = true;
        try
        {
            RefreshHardwareAndGameStatus();
            var games = ActiveGames.ToList();
            var (profile, raised) = await Task.Run(() =>
            {
                var result = _profiles.Activate(ProfileType.Gaming);
                var count = 0;
                foreach (var game in games)
                {
                    try
                    {
                        // Not "High": that can take time away from sound and the mouse.
                        using var process = Process.GetProcessById(game.ProcessId);
                        process.PriorityClass = ProcessPriorityClass.AboveNormal;
                        count++;
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException) { }
                }
                return (result, count);
            });

            _auditRepository.Insert(new AuditEntry
            {
                Timestamp = DateTime.UtcNow,
                ModuleId = "GamingCenter",
                ActionId = "Game_Performance_Boost",
                Target = $"{raised} games",
                RiskLevel = ActionRisk.Safe,
                IsUndoable = false,
                Status = profile.Success ? "Success" : "Failed"
            });

            RefreshHardwareAndGameStatus();
            StatusMessage = profile.Message + (games.Count == 0
                ? " No game is running."
                : $" {raised} of {games.Count} running games got a higher priority until they close.");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
