using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Actions;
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
}

public partial class GamingCenterViewModel : ObservableObject
{
    private readonly IActionEngine _actionEngine;
    private readonly IAuditRepository _auditRepository;

    [ObservableProperty]
    private bool _isGameModeEnabled;

    [ObservableProperty]
    private bool _isHagsEnabled;

    [ObservableProperty]
    private bool _isNetworkOptimized;

    [ObservableProperty]
    private string _activePowerPlan = "Balanced (Windows Default)";

    [ObservableProperty]
    private string _statusMessage = "Gaming hardware and optimizations initialized.";

    [ObservableProperty]
    private bool _isBusy;

    public ObservableCollection<GameLauncherItem> DetectedLaunchers { get; } = new();
    public ObservableCollection<RunningGameItem> ActiveGames { get; } = new();

    public GamingCenterViewModel(IActionEngine actionEngine, IAuditRepository auditRepository)
    {
        _actionEngine = actionEngine;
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
            IsGameModeEnabled = val != null && Convert.ToInt32(val) == 1;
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
            IsInstalled = File.Exists(xboxPath) || Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps")),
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

        // 4. Scan for running game processes
        ActiveGames.Clear();
        var knownGameSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "steam", "epicgameslauncher", "riotclientservices", "valorant", "leagueclient", "cs2",
            "dota2", "fortniteclient-win64-shipping", "gta5", "minecraft", "overwatch", "genshinimpact",
            "cyberpunk2077", "eldenring", "starfield", "destiny2", "apexlegends", "rocketleague"
        };

        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (knownGameSignatures.Contains(proc.ProcessName) ||
                        (!string.IsNullOrWhiteSpace(proc.MainWindowTitle) && proc.WorkingSet64 > 500 * 1024 * 1024 && !proc.ProcessName.StartsWith("WinForge", StringComparison.OrdinalIgnoreCase)))
                    {
                        ActiveGames.Add(new RunningGameItem
                        {
                            ProcessId = proc.Id,
                            ProcessName = proc.ProcessName,
                            WindowTitle = string.IsNullOrWhiteSpace(proc.MainWindowTitle) ? proc.ProcessName : proc.MainWindowTitle,
                            RamMb = Math.Round((double)proc.WorkingSet64 / (1024 * 1024), 1)
                        });
                    }
                }
                catch { }
            }
        }
        catch { }

        StatusMessage = $"Hardware telemetry verified. {DetectedLaunchers.Count(l => l.IsInstalled)} launchers and {ActiveGames.Count} game instances detected.";
    }

    [RelayCommand]
    public async Task BoostGamingPerformanceAsync()
    {
        IsBusy = true;
        StatusMessage = "Applying real-time gaming optimization profile...";

        try
        {
            await Task.Run(() =>
            {
                // 1. Trim non-essential working sets to free RAM for games
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.ProcessName.StartsWith("WinForge") || p.Id == Process.GetCurrentProcess().Id) continue;
                        if (p.MainWindowHandle == IntPtr.Zero && p.WorkingSet64 > 100 * 1024 * 1024)
                        {
                            // Reduce background process working set
                            EmptyWorkingSet(p.Handle);
                        }
                    }
                    catch { }
                }

                // 2. Elevate active games priority
                foreach (var game in ActiveGames)
                {
                    try
                    {
                        using var gp = Process.GetProcessById(game.ProcessId);
                        gp.PriorityClass = ProcessPriorityClass.High;
                    }
                    catch { }
                }
            });

            _auditRepository.Insert(new AuditEntry
            {
                Timestamp = DateTime.UtcNow,
                ModuleId = "GamingCenter",
                ActionId = "Game_Performance_Boost",
                Target = $"{ActiveGames.Count} Games / System",
                RiskLevel = ActionRisk.Safe,
                IsUndoable = false,
                Status = "Success"
            });

            StatusMessage = "Gaming Boost Applied: Background RAM trimmed, game priorities elevated.";
            RefreshHardwareAndGameStatus();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Boost warning: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [System.Runtime.InteropServices.DllImport("psapi.dll")]
    private static extern int EmptyWorkingSet(IntPtr hwProc);
}
