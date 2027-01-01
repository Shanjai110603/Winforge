using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using WinForge.App.Services;
using WinForge.App.ViewModels;
using WinForge.App.Views;
using WinForge.Settings;

namespace WinForge.App;

public sealed partial class MainWindow : Window
{
    public ShellViewModel ShellViewModel { get; }
    public CommandPaletteViewModel PaletteViewModel { get; }

    public MainWindow()
    {
        ShellViewModel = App.Services.GetRequiredService<ShellViewModel>();
        PaletteViewModel = App.Services.GetRequiredService<CommandPaletteViewModel>();

        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        try
        {
            AppWindow.SetIcon("Assets/AppIcon.ico");
        }
        catch { }

        // Hook AppWindow Closing for minimize-to-tray
        AppWindow.Closing += MainWindow_Closing;

        // Hook NavigationRequested from ShellViewModel / Command Palette
        ShellViewModel.NavigationRequested += tag => NavigateToTag(tag);

        // Guard Navigation failures to prevent unhandled navigation crashes
        ContentFrame.NavigationFailed += (sender, args) =>
        {
            Serilog.Log.Error(args.Exception, "Navigation failed for {SourcePageType}: {Message}", args.SourcePageType?.FullName, args.Exception?.Message);
            args.Handled = true;
            try
            {
                ContentFrame.Navigate(typeof(DashboardPage));
            }
            catch { }
        };

        // Start on Dashboard
        ContentFrame.Navigate(typeof(DashboardPage));
        NavView.SelectedItem = NavView.MenuItems[0];
    }

    private void NavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        var tag = (args.InvokedItemContainer as NavigationViewItem)?.Tag as string
                  ?? args.InvokedItem as string;
        if (!string.IsNullOrEmpty(tag))
        {
            NavigateToTag(tag);
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is NavigationViewItem item && item.Tag is string tag)
        {
            NavigateToTag(tag);
        }
    }

    private void NavigateToTag(string tag)
    {
        try
        {
            SyncNavSelection(tag);

            switch (tag)
            {
                case "Dashboard":
                    ContentFrame.Navigate(typeof(DashboardPage));
                    break;
                case "Search":
                    ShellViewModel.IsCommandPaletteOpen = true;
                    break;
                case "Audit":
                    ContentFrame.Navigate(typeof(AuditLogPage));
                    break;
                case "Settings":
                    ContentFrame.Navigate(typeof(SettingsPage));
                    break;

                // Module placeholders with descriptive metadata from spec
                case "Files":
                    ContentFrame.Navigate(typeof(FileIntelligencePage));
                    break;
                case "Storage":
                    ContentFrame.Navigate(typeof(StoragePage));
                    break;
                case "Apps":
                    ContentFrame.Navigate(typeof(AppManagerPage));
                    break;
                case "Performance":
                    ContentFrame.Navigate(typeof(PerformancePage));
                    break;
                case "System":
                    ContentFrame.Navigate(typeof(SystemMaintenancePage));
                    break;
                case "Input":
                    ContentFrame.Navigate(typeof(InputStudioPage));
                    break;
                case "Windows":
                    ContentFrame.Navigate(typeof(WindowWorkspacePage));
                    break;
                case "Clipboard":
                    ContentFrame.Navigate(typeof(ClipboardStudioPage));
                    break;
                case "Media":
                    ContentFrame.Navigate(typeof(MediaStudioPage));
                    break;
                case "Developer":
                    ContentFrame.Navigate(typeof(DeveloperCenterPage));
                    break;
                case "Network":
                    ContentFrame.Navigate(typeof(NetworkCenterPage));
                    break;
                case "Security":
                    ContentFrame.Navigate(typeof(SecurityCenterPage));
                    break;
                case "Logs":
                    ContentFrame.Navigate(typeof(SmartLogPage));
                    break;
                case "VirtualMachines":
                    ContentFrame.Navigate(typeof(VirtualMachinePage));
                    break;
                case "Audio":
                    ContentFrame.Navigate(typeof(AudioStudioPage));
                    break;
                case "Privacy":
                    ContentFrame.Navigate(typeof(PrivacyCenterPage));
                    break;
                case "Gaming":
                    ContentFrame.Navigate(typeof(GamingCenterPage));
                    break;
                case "Automation":
                    ContentFrame.Navigate(typeof(AutomationStudioPage));
                    break;
                case "Plugins":
                    ContentFrame.Navigate(typeof(PluginCenterPage));
                    break;

                default:
                    ContentFrame.Navigate(typeof(DashboardPage));
                    break;
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Failed to navigate to tag {Tag}", tag);
            try
            {
                ContentFrame.Navigate(typeof(DashboardPage));
            }
            catch { }
        }
    }

    private void SyncNavSelection(string tag)
    {
        if (tag == "Search") return;

        foreach (var item in NavView.MenuItems)
        {
            if (item is NavigationViewItem nvi && (string?)nvi.Tag == tag)
            {
                if (!ReferenceEquals(NavView.SelectedItem, nvi))
                {
                    NavView.SelectedItem = nvi;
                }
                return;
            }
        }
        foreach (var item in NavView.FooterMenuItems)
        {
            if (item is NavigationViewItem nvi && (string?)nvi.Tag == tag)
            {
                if (!ReferenceEquals(NavView.SelectedItem, nvi))
                {
                    NavView.SelectedItem = nvi;
                }
                return;
            }
        }
    }

    private void OnProfileItemClicked(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem item && item.Tag is string profile)
        {
            ShellViewModel.SwitchProfileCommand.Execute(profile);
        }
    }

    private void OnSearchPillClicked(object sender, RoutedEventArgs e)
    {
        ShellViewModel.IsCommandPaletteOpen = true;
    }

    private void OnOverlayTapped(object sender, TappedRoutedEventArgs e)
    {
        ShellViewModel.IsCommandPaletteOpen = false;
    }

    private void OnPaletteCardTapped(object sender, TappedRoutedEventArgs e)
    {
        // Prevent background tap from closing when clicking inside the card
        e.Handled = true;
    }

    private void PaletteSearchBox_Loaded(object sender, RoutedEventArgs e)
    {
        PaletteSearchBox.Focus(FocusState.Programmatic);
    }

    private void OnPaletteSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            PaletteViewModel.SearchText = tb.Text;
        }
    }

    #region System Tray & Window Lifecycle

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_RESTORE = 9;

    private bool _isExplicitExit;

    public void ForceExit()
    {
        _isExplicitExit = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            App.Services.GetService<ISystemTrayService>()?.Dispose();
            Application.Current.Exit();
        });
    }

    public void RestoreFromTray()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            AppWindow.Show();
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            ShowWindow(hwnd, SW_RESTORE);
            SetForegroundWindow(hwnd);
        });
    }

    private void MainWindow_Closing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (_isExplicitExit) return;

        var settings = App.Services.GetService<ISettingsManager>();
        if (settings != null && settings.General.MinimizeToTray)
        {
            args.Cancel = true;
            sender.Hide();

            var notif = App.Services.GetService<INotificationService>();
            notif?.ShowNotification("WinForge PowerTools", "WinForge is running in the background. Click the taskbar tray icon to restore.");
        }
        else
        {
            App.Services.GetService<ISystemTrayService>()?.Dispose();
        }
    }

    public void HandleCommandLineArgs(string[] args)
    {
        if (args == null || args.Length <= 1) return;

        DispatcherQueue.TryEnqueue(() =>
        {
            for (int i = 1; i < args.Length; i++)
            {
                var arg = args[i];

                if (arg.Equals("--analyze", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    var targetPath = args[++i].Trim('\"');
                    NavigateToTag("Storage");
                    var storageVm = App.Services.GetService<StorageViewModel>();
                    if (storageVm != null && Directory.Exists(targetPath))
                    {
                        storageVm.SelectedPath = targetPath;
                        _ = storageVm.AnalyzeCommand.ExecuteAsync(null);
                    }
                    return;
                }

                if (arg.Equals("--rename", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    var targetPath = args[++i].Trim('\"');
                    NavigateToTag("Files");
                    var fileVm = App.Services.GetService<FileIntelligenceViewModel>();
                    if (fileVm != null)
                    {
                        var folder = Directory.Exists(targetPath) ? targetPath : Path.GetDirectoryName(targetPath);
                        if (!string.IsNullOrEmpty(folder))
                        {
                            fileVm.RenameFolderPath = folder;
                        }
                    }
                    return;
                }

                if (arg.Equals("--hash", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    var targetPath = args[++i].Trim('\"');
                    NavigateToTag("Developer");
                    var devVm = App.Services.GetService<DeveloperCenterViewModel>();
                    if (devVm != null && File.Exists(targetPath))
                    {
                        devVm.InputText = targetPath;
                        devVm.ComputeHash("sha256");
                    }
                    return;
                }

                if (arg.Equals("--dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    var targetPath = args[++i].Trim('\"');
                    NavigateToTag("Storage");
                    var storageVm = App.Services.GetService<StorageViewModel>();
                    if (storageVm != null && Directory.Exists(targetPath))
                    {
                        storageVm.SelectedPath = targetPath;
                    }
                    return;
                }

                if (!arg.StartsWith("-") && (File.Exists(arg) || Directory.Exists(arg)))
                {
                    var cleanPath = arg.Trim('\"');
                    if (Directory.Exists(cleanPath))
                    {
                        NavigateToTag("Storage");
                        var storageVm = App.Services.GetService<StorageViewModel>();
                        if (storageVm != null)
                        {
                            storageVm.SelectedPath = cleanPath;
                        }
                    }
                    else if (File.Exists(cleanPath))
                    {
                        NavigateToTag("Developer");
                        var devVm = App.Services.GetService<DeveloperCenterViewModel>();
                        if (devVm != null)
                        {
                            devVm.InputText = cleanPath;
                            devVm.ComputeHash("sha256");
                        }
                    }
                    return;
                }
            }
        });
    }

    #endregion
}
