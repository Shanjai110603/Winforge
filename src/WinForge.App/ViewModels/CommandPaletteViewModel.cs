using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Actions;
using WinForge.Core.Applications;
using WinForge.Core.Hardware;
using WinForge.Core.Modules;
using WinForge.Core.Security;
using WinForge.Core.Virtualization;

namespace WinForge.App.ViewModels;

public class PaletteItem
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string Category { get; init; } = "General";
    public string IconGlyph { get; init; } = "\uE71D";
    public ActionRisk Risk { get; init; } = ActionRisk.Safe;
    public Func<Task<ActionResult>>? ActionToExecute { get; init; }
}

public partial class CommandPaletteViewModel : ObservableObject
{
    private readonly IModuleRegistry _moduleRegistry;
    private readonly IActionEngine _actionEngine;
    private readonly WinForge.Core.Maintenance.ISystemCleaner _cleaner;
    private readonly WinForge.Core.Network.INetworkService _networkService;
    private readonly WinForge.Core.Privacy.IPrivacyService _privacyService;
    private readonly WinForge.Core.Media.IScreenColorPickerService _colorPickerService;
    private readonly IAppManagerService _appManager;
    private readonly IDeviceHealthService _deviceHealthService;
    private readonly ISecurityMonitorService _securityMonitorService;
    private readonly IVirtualizationService _vmService;
    private readonly ShellViewModel _shellViewModel;

    private readonly List<PaletteItem> _builtinCommands = new();
    private readonly List<InstalledAppItem> _cachedApps = new();
    private bool _appsLoaded;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private PaletteItem? _selectedItem;

    [ObservableProperty]
    private string _executionFeedback = string.Empty;

    public ObservableCollection<PaletteItem> FilteredCommands { get; } = new();

    public CommandPaletteViewModel(
        IModuleRegistry moduleRegistry,
        IActionEngine actionEngine,
        WinForge.Core.Maintenance.ISystemCleaner cleaner,
        WinForge.Core.Network.INetworkService networkService,
        WinForge.Core.Privacy.IPrivacyService privacyService,
        WinForge.Core.Media.IScreenColorPickerService colorPickerService,
        IAppManagerService appManager,
        IDeviceHealthService deviceHealthService,
        ISecurityMonitorService securityMonitorService,
        IVirtualizationService vmService,
        ShellViewModel shellViewModel)
    {
        _moduleRegistry = moduleRegistry;
        _actionEngine = actionEngine;
        _cleaner = cleaner;
        _networkService = networkService;
        _privacyService = privacyService;
        _colorPickerService = colorPickerService;
        _appManager = appManager;
        _deviceHealthService = deviceHealthService;
        _securityMonitorService = securityMonitorService;
        _vmService = vmService;
        _shellViewModel = shellViewModel;

        SeedBuiltinCommands();
        ApplyFilter();
        _ = LoadInstalledAppsAsync();
    }

    private async Task LoadInstalledAppsAsync()
    {
        try
        {
            var apps = await _appManager.GetInstalledAppsAsync();
            _cachedApps.Clear();
            _cachedApps.AddRange(apps);
            _appsLoaded = true;
        }
        catch { }
    }

    private void SeedBuiltinCommands()
    {
        _builtinCommands.Clear();

        // 1. Navigation Commands across all Studio Pages
        AddNavigationCommand("Dashboard", "Telemetry Dashboard", "Live CPU, RAM, GPU, battery, and storage metrics", "\uE80F");
        AddNavigationCommand("Storage", "Storage Analyzer Studio", "Disk capacity, largest space-hogging files, and developer junk", "\uEDA2");
        AddNavigationCommand("Files", "File Intelligence Studio", "Regex bulk rename, partial/full SHA-256 duplicate finder", "\uE8B7");
        AddNavigationCommand("Apps", "Applications & Deep Uninstall", "Installed Win32 & UWP software, residual registry cleaner", "\uE71D");
        AddNavigationCommand("Performance", "Process & RAM Manager", "Real-time process monitor, working set RAM trimming, kill tree", "\uE9D9");
        AddNavigationCommand("System", "System Maintenance & Fix My PC", "DISM Component Store, SFC integrity, temporary files cleanup", "\uE90F");
        AddNavigationCommand("Input", "Input Studio", "Low-level keyboard and mouse button remapping, chord layers", "\uE961");
        AddNavigationCommand("Windows", "Window Manager & Workspaces", "Multi-zone snap layouts, Always-on-Top pinning, workspaces", "\uE737");
        AddNavigationCommand("Clipboard", "Clipboard Studio", "Searchable local encrypted clipboard history with image support", "\uF0E3");
        AddNavigationCommand("Media", "Media Studio & Screen Tools", "Area screen capture, local OCR text extraction, lossless compression", "\uE722");
        AddNavigationCommand("Developer", "Developer Center", "Zero-latency JSON/XML formatting, JWT inspector, Base64 converter", "\uE7BE");
        AddNavigationCommand("Network", "Network Diagnostics & Tools", "1-Click Internet Doctor, App bandwidth usage, DNS presets, Wi-Fi keys", "\uE88B");
        AddNavigationCommand("Security", "Security Health & Shield Monitor", "Antivirus, Firewall, BitLocker audit, and unsigned process detector", "\uE72E");
        AddNavigationCommand("Logs", "Smart Log Monitor (Event Viewer)", "Translates crashes, BSODs, and hardware warnings into plain English", "\uE7BA");
        AddNavigationCommand("VirtualMachines", "Virtual Machine & Safe Sandbox Studio", "Zero-risk disposable sandbox, WSL Linux distros, and Hyper-V VMs", "\uE7F4");
        AddNavigationCommand("Audio", "Audio Studio", "Per-application volume sliders, output device redirector", "\uE767");
        AddNavigationCommand("Privacy", "Privacy & Telemetry Shield", "One-click toggle to disable Windows diagnostics and advertising ID", "\uE72E");
        AddNavigationCommand("Gaming", "Gaming Optimization Center", "Game mode tweaks, high-performance power plan, GPU scheduling", "\uE7FC");
        AddNavigationCommand("Automation", "Automation Studio", "Adaptive battery rules, process trigger actions, profiles", "\uE945");
        AddNavigationCommand("Plugins", "Plugin Center", "Modular extension loader and third-party PowerTools hooks", "\uE7B8");
        AddNavigationCommand("Audit", "Audit Log & Undo Center", "Track every change performed and reverse modifications with one click", "\uE81C");
        AddNavigationCommand("Settings", "WinForge Settings", "Autostart, global hotkeys, theme preferences, backup database", "\uE713");

        // 2. Hardware & Device Health Built-in Actions
        _builtinCommands.Add(new PaletteItem
        {
            Id = "cmd:battery:health",
            Title = "Check Battery Health & Wear %",
            Subtitle = "Calculates actual vs design capacity, cycle count, and wear degradation",
            Category = "Device Health",
            IconGlyph = "\uE83F",
            Risk = ActionRisk.Safe,
            ActionToExecute = async () =>
            {
                var b = await _deviceHealthService.GetBatteryHealthAsync();
                if (!b.HasBattery) return ActionResult.Ok(b.FriendlyStatus);
                return ActionResult.Ok($"Battery Health: {b.BatteryHealthPercent:F1}% ({b.WearLevelPercent:F1}% Wear) • Cycles: {b.CycleCount ?? 0} • {b.FriendlyStatus}");
            }
        });

        _builtinCommands.Add(new PaletteItem
        {
            Id = "cmd:battery:report",
            Title = "Generate Official Windows Battery Report",
            Subtitle = "Creates and launches a full Windows HTML battery diagnostic report",
            Category = "Device Health",
            IconGlyph = "\uE83F",
            Risk = ActionRisk.Safe,
            ActionToExecute = async () =>
            {
                var path = await _deviceHealthService.GenerateBatteryReportAsync();
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                return ActionResult.Ok($"Opened official battery diagnostic report: {path}");
            }
        });

        _builtinCommands.Add(new PaletteItem
        {
            Id = "cmd:storage:smart",
            Title = "Check Drive SMART Health & Temperatures",
            Subtitle = "Queries predictive failure alerts, NVMe wear levels, and drive condition",
            Category = "Device Health",
            IconGlyph = "\uEDA2",
            Risk = ActionRisk.Safe,
            ActionToExecute = async () =>
            {
                var drives = await _deviceHealthService.GetDrivesHealthAsync();
                var msg = string.Join(" | ", drives.Select(d => $"{d.Model}: {d.SmartStatus} ({d.FormattedTemperature})"));
                return ActionResult.Ok(msg);
            }
        });

        _builtinCommands.Add(new PaletteItem
        {
            Id = "cmd:ram:inspect",
            Title = "Inspect RAM Slots & Channel Topology",
            Subtitle = "Displays physical stick layout, clock speeds, and dual-channel status",
            Category = "Device Health",
            IconGlyph = "\uE9D9",
            Risk = ActionRisk.Safe,
            ActionToExecute = async () =>
            {
                var ram = await _deviceHealthService.GetRamTopologyAsync();
                return ActionResult.Ok($"RAM: {ram.TotalPhysicalGb} GB Total ({ram.UsedPercent:F1}% Used) • {ram.ChannelMode} • {ram.InstalledSticks.Count} stick(s) installed.");
            }
        });

        _builtinCommands.Add(new PaletteItem
        {
            Id = "cmd:device:report",
            Title = "Full Hardware Component Health Audit",
            Subtitle = "Generates comprehensive hardware health score and condition summary",
            Category = "Device Health",
            IconGlyph = "\uE7BA",
            Risk = ActionRisk.Safe,
            ActionToExecute = async () =>
            {
                var report = await _deviceHealthService.GetFullHealthReportAsync();
                return ActionResult.Ok($"Health Score: {report.OverallHealthScore}/100 • {report.SummaryHeadline}");
            }
        });

        // 3. Network & Security Built-in Actions
        _builtinCommands.Add(new PaletteItem
        {
            Id = "cmd:network:doctor",
            Title = "Run 1-Click Internet Doctor & Repair",
            Subtitle = "Flushes DNS, deletes ARP cache, renews DHCP IP, and verifies connection",
            Category = "Network",
            IconGlyph = "\uE90F",
            Risk = ActionRisk.Safe,
            ActionToExecute = async () =>
            {
                var res = await _networkService.RunNetworkDoctorAsync();
                return ActionResult.Ok(res.DiagnosticSummary);
            }
        });

        _builtinCommands.Add(new PaletteItem
        {
            Id = "cmd:network:flushdns",
            Title = "Flush DNS Resolver Cache",
            Subtitle = "Clears and flushes the Windows DNS client cache",
            Category = "Network",
            IconGlyph = "\uE88B",
            Risk = ActionRisk.Safe,
            ActionToExecute = async () => await _networkService.FlushDnsCacheAsync()
        });

        _builtinCommands.Add(new PaletteItem
        {
            Id = "cmd:security:harden",
            Title = "1-Click Harden Security Defenses",
            Subtitle = "Enables firewall, configures UAC, and disables infected USB autorun",
            Category = "Security",
            IconGlyph = "\uE72E",
            Risk = ActionRisk.Review,
            ActionToExecute = async () => await _securityMonitorService.HardenSecuritySettingsAsync()
        });

        _builtinCommands.Add(new PaletteItem
        {
            Id = "cmd:sandbox:launch",
            Title = "Launch Disposable Windows Sandbox",
            Subtitle = "Opens an isolated zero-risk environment for testing untrusted files or links",
            Category = "Virtualization",
            IconGlyph = "\uE7F4",
            Risk = ActionRisk.Safe,
            ActionToExecute = async () => await _vmService.LaunchSandboxAsync()
        });

        _builtinCommands.Add(new PaletteItem
        {
            Id = "cmd:media:colorpicker",
            Title = "Sample Screen Pixel Color",
            Subtitle = "Grabs precise RGB and HEX hex color directly under current mouse pointer",
            Category = "Media",
            IconGlyph = "\uE790",
            Risk = ActionRisk.Safe,
            ActionToExecute = () =>
            {
                var color = _colorPickerService.SampleColorAtCursor();
                return Task.FromResult(ActionResult.Ok($"Sampled pixel at ({color.X}, {color.Y}): {color.Hex} | {color.RgbString}"));
            }
        });

        _builtinCommands.Add(new PaletteItem
        {
            Id = "cmd:clean:junk",
            Title = "Clean System Junk & Temp Files",
            Subtitle = "Safely removes Windows temporary files, crash dumps, and caches",
            Category = "Maintenance",
            IconGlyph = "\uE74D",
            Risk = ActionRisk.Safe,
            ActionToExecute = async () =>
            {
                var categories = await _cleaner.ScanJunkAsync();
                var res = await _cleaner.CleanJunkAsync(categories);
                return ActionResult.Ok($"Cleaned {res.TotalFilesDeleted} files, reclaiming {res.FormattedBytesReclaimed}.");
            }
        });
    }

    private void AddNavigationCommand(string tag, string title, string subtitle, string glyph)
    {
        _builtinCommands.Add(new PaletteItem
        {
            Id = $"nav:{tag.ToLowerInvariant()}",
            Title = title,
            Subtitle = subtitle,
            Category = "Navigation",
            IconGlyph = glyph,
            Risk = ActionRisk.Safe,
            ActionToExecute = () =>
            {
                _shellViewModel.NavigateTo(tag);
                _shellViewModel.IsCommandPaletteOpen = false;
                return Task.FromResult(ActionResult.Ok($"Navigated to {title}"));
            }
        });
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        FilteredCommands.Clear();
        var query = SearchText.Trim().ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(query))
        {
            foreach (var cmd in _builtinCommands)
            {
                FilteredCommands.Add(cmd);
            }
            return;
        }

        // Search matching builtin commands
        foreach (var cmd in _builtinCommands)
        {
            if (cmd.Title.ToLowerInvariant().Contains(query) ||
                cmd.Subtitle.ToLowerInvariant().Contains(query) ||
                cmd.Category.ToLowerInvariant().Contains(query))
            {
                FilteredCommands.Add(cmd);
            }
        }

        // Search matching installed applications
        if (_appsLoaded)
        {
            var matchedApps = _cachedApps
                .Where(a => a.DisplayName.ToLowerInvariant().Contains(query) ||
                            a.Publisher.ToLowerInvariant().Contains(query))
                .Take(15);

            foreach (var app in matchedApps)
            {
                FilteredCommands.Add(new PaletteItem
                {
                    Id = $"app:{app.DisplayName}",
                    Title = app.DisplayName,
                    Subtitle = $"Launch Application • {app.Publisher} (v{app.DisplayVersion})",
                    Category = "Installed Apps",
                    IconGlyph = "\uE71D",
                    Risk = ActionRisk.Safe,
                    ActionToExecute = () =>
                    {
                        try
                        {
                            if (!string.IsNullOrEmpty(app.InstallLocation))
                            {
                                Process.Start(new ProcessStartInfo
                                {
                                    FileName = app.InstallLocation,
                                    UseShellExecute = true
                                });
                                return Task.FromResult(ActionResult.Ok($"Launched {app.DisplayName}"));
                            }
                        }
                        catch { }
                        return Task.FromResult(ActionResult.Ok($"Found {app.DisplayName}"));
                    }
                });
            }
        }

        if (FilteredCommands.Count > 0)
        {
            SelectedItem = FilteredCommands[0];
        }
    }

    [RelayCommand]
    public async Task ExecuteSelectedAsync()
    {
        if (SelectedItem == null || SelectedItem.ActionToExecute == null)
            return;

        ExecutionFeedback = $"Executing '{SelectedItem.Title}'...";

        try
        {
            var result = await SelectedItem.ActionToExecute();
            ExecutionFeedback = result.Message;

            if (SelectedItem.Category == "Navigation")
            {
                _shellViewModel.IsCommandPaletteOpen = false;
            }
        }
        catch (Exception ex)
        {
            ExecutionFeedback = $"Execution failed: {ex.Message}";
        }
    }
}
