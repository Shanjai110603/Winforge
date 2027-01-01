using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Serilog;
using WinForge.App.Services;
using WinForge.App.ViewModels;
using WinForge.Common;
using WinForge.Core.Actions;
using WinForge.Core.Events;
using WinForge.Core.Modules;
using WinForge.Core.Operations;
using WinForge.Core.Security;
using WinForge.Database;
using WinForge.Database.Repositories;
using WinForge.Settings;

namespace WinForge.App;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;
    public static Window MainWindow { get; private set; } = null!;

    public App()
    {
        // A second copy would mean two tray icons, and every key rule applied twice. Explorer's menu
        // starts WinForge for each click, so hand what it asks for to the copy that is running.
        var first = Microsoft.Windows.AppLifecycle.AppInstance.FindOrRegisterForKey("WinForge");
        if (!first.IsCurrent)
        {
            var request = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
            Task.Run(async () => await first.RedirectActivationToAsync(request)).Wait(TimeSpan.FromSeconds(10));
            Environment.Exit(0);
        }
        first.Activated += OnSecondCopyStarted;

        InitializeComponent();

        // 1. Structured Logging setup
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var logDir = Path.Combine(localAppData, "WinForge", "logs");
        Directory.CreateDirectory(logDir);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.Debug()
            .WriteTo.File(Path.Combine(logDir, "winforge-.log"), rollingInterval: RollingInterval.Day)
            .CreateLogger();

        Log.Information("WinForge starting up — Local-First Native Windows 11 Suite");

        UnhandledException += (sender, e) =>
        {
            Log.Error(e.Exception, "Unhandled XAML exception caught and handled: {Message}", e.Message);
            e.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                Log.Fatal(ex, "AppDomain UnhandledException: {Message}", ex.Message);
            }
            else
            {
                Log.Fatal("AppDomain UnhandledException: {Obj}", e.ExceptionObject);
            }
            Log.CloseAndFlush();
        };

        TaskScheduler.UnobservedTaskException += (sender, e) =>
        {
            Log.Fatal(e.Exception, "TaskScheduler UnobservedTaskException: {Message}", e.Exception.Message);
            Log.CloseAndFlush();
        };

        // 2. Dependency Injection configuration
        var services = new ServiceCollection();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();
    }

    private static void OnSecondCopyStarted(object? sender, Microsoft.Windows.AppLifecycle.AppActivationArguments request)
    {
        if (MainWindow is not MainWindow window) return; // Still starting, and about to show itself
        var commandLine = (request.Data as global::Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs)?.Arguments ?? string.Empty;
        var arguments = CommandLine.Split(commandLine);

        // Windows may or may not put the program itself first
        if (arguments.Length == 0 || !arguments[0].EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) arguments = arguments.Prepend("WinForge.App.exe").ToArray();

        // This arrives on a background thread
        window.DispatcherQueue.TryEnqueue(() =>
        {
            window.RestoreFromTray();
            window.HandleCommandLineArgs(arguments);
        });
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        // Core Engine & Patterns
        services.AddSingleton<IEventBus, EventBus>();
        services.AddSingleton<IActionEngine, ActionEngine>();
        services.AddSingleton<IOperationQueue, OperationQueue>();
        services.AddSingleton<IPermissionManager, PermissionManager>();
        services.AddSingleton<IModuleRegistry, ModuleRegistry>();

        // Database & Repositories
        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();
        services.AddSingleton<IAuditRepository, AuditRepository>();
        services.AddSingleton<ISettingsRepository, SettingsRepository>();
        services.AddSingleton<IResourceHistoryRepository, ResourceHistoryRepository>();

        // Settings Manager
        services.AddSingleton<ISettingsManager, SettingsManager>();

        // System Monitoring
        services.AddSingleton<WinForge.Core.Hardware.IGpuUsageReader, WinForge.Core.Hardware.GpuUsageReader>();
        services.AddSingleton<ISystemMonitoringService, SystemMonitoringService>();

        // Phase 1 Engines
        services.AddSingleton<WinForge.Core.Files.IBulkRenameEngine, WinForge.Core.Files.BulkRenameEngine>();
        services.AddSingleton<WinForge.Core.Files.IDuplicateDetector, WinForge.Core.Files.DuplicateDetector>();
        services.AddSingleton<WinForge.Core.Files.IFileChecksumService, WinForge.Core.Files.FileChecksumService>();
        services.AddSingleton<WinForge.Core.Files.IFileOrganizerService, WinForge.Core.Files.FileOrganizerService>();
        services.AddSingleton<WinForge.Core.Storage.IStorageAnalyzer, WinForge.Core.Storage.StorageAnalyzer>();
        services.AddSingleton<WinForge.Core.Storage.IEmptyFolderFinder, WinForge.Core.Storage.EmptyFolderFinder>();
        services.AddSingleton<WinForge.Core.Storage.IDeletionAdvisor, WinForge.Core.Storage.DeletionAdvisor>();
        services.AddSingleton<DeletionAdvisorViewModel>();
        services.AddSingleton<WinForge.Core.Storage.ICommandRunner, WinForge.Core.Storage.CommandRunner>();
        services.AddSingleton<WinForge.Core.Storage.ISpaceReclaimer, WinForge.Core.Storage.SpaceReclaimer>();
        services.AddSingleton<SpaceReclaimViewModel>();
        services.AddSingleton<WinForge.Core.Storage.IElevatedStorageScanner, WinForge.Core.Storage.ElevatedStorageScanner>();
        services.AddSingleton<WinForge.Core.Storage.IStorageHistoryStore, StorageHistoryRepository>();
        services.AddSingleton<WinForge.Core.Storage.IStorageHistoryService>(p => new WinForge.Core.Storage.StorageHistoryService(
            p.GetRequiredService<WinForge.Core.Storage.IStorageHistoryStore>(),
            p.GetRequiredService<WinForge.Core.Storage.IStorageAnalyzer>()));
        services.AddSingleton<StorageGrowthMonitor>();
        services.AddSingleton<WinForge.Core.Processes.IProcessManager, WinForge.Core.Processes.ProcessManager>();
        services.AddSingleton<WinForge.Core.Maintenance.ISystemCleaner, WinForge.Core.Maintenance.SystemCleaner>();

        // Phase 2 Engines
        services.AddSingleton<WinForge.Core.IPC.IBrokerClient, WinForge.Core.IPC.BrokerClient>();
        services.AddSingleton<WinForge.Core.Windows.IWindowManagerService, WinForge.Core.Windows.WindowManagerService>();
        services.AddSingleton<WinForge.Core.Windows.IWorkspaceStore>(_ => new WinForge.Core.Windows.WorkspaceStore());
        services.AddSingleton<WinForge.Core.Input.Catalog.IKeyCatalogStorage, WinForge.Core.Input.Catalog.KeyCatalogStorage>();
        services.AddSingleton<WinForge.Core.Input.IInputHookService>(p => new WinForge.Core.Input.InputHookService(
            p.GetRequiredService<WinForge.Core.Input.Catalog.IKeyCatalogStorage>(),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinForge", "key-rules.json")));
        services.AddSingleton<WinForge.Core.Input.IGlobalHotkey, WinForge.Core.Input.GlobalHotkey>();

        // Phase 3 Engines
        services.AddSingleton<WinForge.Core.Applications.IAppManagerService, WinForge.Core.Applications.AppManagerService>();
        services.AddSingleton<WinForge.Core.Clipboard.IClipboardStudioService, WinForge.Core.Clipboard.ClipboardStudioService>();
        services.AddSingleton<WinForge.Core.Clipboard.IClipboardMonitor, WinForge.Core.Clipboard.ClipboardMonitor>();
        services.AddSingleton<WinForge.Core.Media.IMediaStudioService, WinForge.Core.Media.MediaStudioService>();
        services.AddSingleton<WinForge.Core.Media.IScreenColorPickerService, WinForge.Core.Media.ScreenColorPickerService>();

        // Phase 4 Engines
        services.AddSingleton<WinForge.Core.Developer.IDeveloperService, WinForge.Core.Developer.DeveloperService>();
        services.AddSingleton<WinForge.Core.Network.INetworkService, WinForge.Core.Network.NetworkService>();
        services.AddSingleton<WinForge.Core.Audio.IAudioStudioService, WinForge.Core.Audio.AudioStudioService>();
        services.AddSingleton<WinForge.Core.Privacy.IPrivacyService, WinForge.Core.Privacy.PrivacyService>();

        // Phase 5 Engines
        services.AddSingleton<WinForge.Core.Profiles.IPowerModeController, WinForge.Core.Profiles.WindowsPowerModeController>();
        services.AddSingleton<WinForge.Core.Profiles.IProfileService>(p => new WinForge.Core.Profiles.ProfileService(
            p.GetRequiredService<WinForge.Core.Profiles.IPowerModeController>(),
            p.GetRequiredService<IEventBus>(),
            Enum.TryParse<WinForge.Common.Enums.ProfileType>(p.GetRequiredService<ISettingsManager>().General.LastProfile, out var last) ? last : null));
        services.AddSingleton<WinForge.Core.Automation.IAutomationRuleStore, AutomationRuleRepository>();
        services.AddSingleton<WinForge.Core.Automation.IAutomationSignals>(_ => new WinForge.Core.Automation.WindowsAutomationSignals(
            () => global::Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()?.ProfileName));
        services.AddSingleton(p => new WinForge.Core.Automation.AutomationTriggerMonitor(
            p.GetRequiredService<WinForge.Core.Automation.IAutomationEngineService>(),
            p.GetRequiredService<WinForge.Core.Automation.IAutomationSignals>(),
            ex => Log.Warning(ex, "Automation check failed")));
        services.AddSingleton<WinForge.Core.Automation.IAutomationEngineService, WinForge.Core.Automation.AutomationEngineService>();
        services.AddSingleton<WinForge.Core.Plugins.IPluginManagerService, WinForge.Core.Plugins.PluginManagerService>();
        services.AddSingleton<WinForge.Core.Startup.IStartupManagerService, WinForge.Core.Startup.StartupManagerService>();
        services.AddSingleton<WinForge.Core.Shell.IExplorerContextMenuManager, WinForge.Core.Shell.ExplorerContextMenuManager>();

        // Advanced Suites (Device Health, Security, Logging, Virtualization)
        services.AddSingleton<WinForge.Core.Hardware.IDeviceHealthService, WinForge.Core.Hardware.DeviceHealthService>();
        services.AddSingleton<WinForge.Core.Security.ISecurityMonitorService, WinForge.Core.Security.SecurityMonitorService>();
        services.AddSingleton<WinForge.Core.Logging.ISmartLogMonitorService, WinForge.Core.Logging.SmartLogMonitorService>();
        services.AddSingleton<WinForge.Core.Virtualization.IVirtualizationService, WinForge.Core.Virtualization.VirtualizationService>();

        // System Tray & Notifications (Milestone 2)
        services.AddSingleton<ISystemTrayService, SystemTrayService>();
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<IConfirmationService, ConfirmationService>();

        // ViewModels (Singletons to preserve tab states and support CLI background execution)
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<CommandPaletteViewModel>();
        services.AddSingleton<AuditLogViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<FileIntelligenceViewModel>();
        services.AddSingleton<StorageViewModel>();
        services.AddSingleton<ProcessManagerViewModel>();
        services.AddSingleton<SystemMaintenanceViewModel>();
        services.AddSingleton<WindowWorkspaceViewModel>();
        services.AddSingleton<InputStudioViewModel>();
        services.AddSingleton<AppManagerViewModel>();
        services.AddSingleton<ClipboardStudioViewModel>();
        services.AddSingleton<MediaStudioViewModel>();
        services.AddSingleton<DeveloperCenterViewModel>();
        services.AddSingleton<NetworkCenterViewModel>();
        services.AddSingleton<SecurityCenterViewModel>();
        services.AddSingleton<SmartLogViewModel>();
        services.AddSingleton<VirtualMachineViewModel>();
        services.AddSingleton<AudioStudioViewModel>();
        services.AddSingleton<PrivacyCenterViewModel>();
        services.AddSingleton<AutomationStudioViewModel>();
        services.AddSingleton<PluginCenterViewModel>();
        services.AddSingleton<GamingCenterViewModel>();
    }

    private static void StartBackgroundFeatures()
    {
        var events = Services.GetRequiredService<IEventBus>();
        var settings = Services.GetRequiredService<ISettingsManager>();
        var audit = Services.GetRequiredService<IAuditRepository>();
        events.Subscribe<AuditLoggedEvent>(e => audit.Insert(e.Entry));
        events.Subscribe<ProfileActivatedEvent>(e => settings.UpdateGeneral(g => g with { LastProfile = e.ProfileType.ToString() }));

        WinForge.Core.Actions.FileUndoActions.Register(
            Services.GetRequiredService<IActionEngine>(),
            Services.GetRequiredService<WinForge.Core.Files.IBulkRenameEngine>(),
            Services.GetRequiredService<WinForge.Core.Files.IFileOrganizerService>());

        // Key rules and blocked keys work from the start, not only once Input Studio has been opened.
        // Finding the keyboards takes a moment, so the window does not wait for it.
        _ = Task.Run(() =>
        {
            try { Services.GetRequiredService<WinForge.Core.Input.IInputHookService>(); }
            catch (Exception ex) { Log.Error(ex, "Key rules could not start"); }
        });

        Services.GetRequiredService<WinForge.Core.Automation.AutomationTriggerMonitor>().Start();
        if (settings.General.RecordClipboard && !Services.GetRequiredService<WinForge.Core.Clipboard.IClipboardMonitor>().Start())
        {
            Log.Warning("Windows did not allow clipboard history to start");
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            // Initialize database schema
            var db = Services.GetRequiredService<IDatabaseInitializer>();
            db.Initialize();
            WinForge.Core.Safety.PathGuard.SetKeptPaths(Services.GetRequiredService<ISettingsManager>().Storage.AlwaysKeep);
            Log.Information("Local SQLite database initialized at {DbPath}", db.DatabasePath);

            // Start live system metrics telemetry
            var monitor = Services.GetRequiredService<ISystemMonitoringService>();
            monitor.Start();

            // Create MainWindow
            var mainWin = new MainWindow();
            MainWindow = mainWin;

            // Initialize Notifications Service
            var notifService = Services.GetRequiredService<INotificationService>();
            notifService.Initialize();
            Services.GetRequiredService<StorageGrowthMonitor>().Start();
            StartBackgroundFeatures();

            var hotkey = Services.GetRequiredService<WinForge.Core.Input.IGlobalHotkey>();
            var shortcut = Services.GetRequiredService<ISettingsManager>().Hotkeys.UniversalSearchHotkey;
            hotkey.Pressed += mainWin.OpenSearch;
            var shortcutResult = hotkey.Set(shortcut);
            mainWin.ShowSearchShortcut(shortcutResult.Success ? shortcut : string.Empty);
            if (!shortcutResult.Success) Log.Warning("Search shortcut: {Message}", shortcutResult.Message);

            // Initialize System Tray
            var trayService = Services.GetRequiredService<ISystemTrayService>();
            var shellVm = Services.GetRequiredService<ShellViewModel>();
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(MainWindow);

            trayService.Initialize(
                hwnd,
                onRestoreRequested: () => mainWin.RestoreFromTray(),
                onProfileSwitchRequested: p => shellVm.SwitchProfileCommand.Execute(p.ToString()),
                onQuickCleanRequested: async () =>
                {
                    try
                    {
                        var maintenance = Services.GetRequiredService<SystemMaintenanceViewModel>();
                        var result = await maintenance.QuickCleanAsync();
                        notifService.ShowNotification("Quick Clean", result.Message);
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Quick clean from the tray failed");
                        notifService.ShowNotification("Quick Clean failed", ex.Message, "Error");
                    }
                },
                onExitRequested: () => mainWin.ForceExit());

            var cmdArgs = Environment.GetCommandLineArgs();
            bool startMinimized = cmdArgs.Any(a =>
                a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("--tray", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("--startup-delayed", StringComparison.OrdinalIgnoreCase)); // Written by earlier versions

            if (!startMinimized)
            {
                MainWindow.Activate();
                Log.Information("MainWindow successfully created and activated");
            }
            else
            {
                Log.Information("MainWindow started minimized to system tray");
            }

            mainWin.HandleCommandLineArgs(cmdArgs);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Fatal initialization error in WinForge");
            throw;
        }
    }
}
