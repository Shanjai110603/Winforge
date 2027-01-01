using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinForge.App.ViewModels;
using WinForge.Core.Storage;

namespace WinForge.App.Views;

public sealed partial class StoragePage : Page
{
    public StorageViewModel ViewModel { get; }
    public DeletionAdvisorViewModel Advisor { get; }
    public SpaceReclaimViewModel Reclaim { get; }

    public StoragePage()
    {
        ViewModel = App.Services.GetRequiredService<StorageViewModel>();
        Advisor = App.Services.GetRequiredService<DeletionAdvisorViewModel>();
        Reclaim = App.Services.GetRequiredService<SpaceReclaimViewModel>();
        InitializeComponent();
    }

    private async void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folderPicker = new FolderPicker();
            folderPicker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
            folderPicker.FileTypeFilter.Add("*");

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(folderPicker, hwnd);

            var storageFolder = await folderPicker.PickSingleFolderAsync();
            if (storageFolder != null)
            {
                ViewModel.SelectedPath = storageFolder.Path;
            }
        }
        catch { }
    }

    private void OpenLocation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) Advisor.OpenLocation(path);
    }

    // A click anywhere on a row ticks it. Shift also ticks everything since the last click.
    private void Advice_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is DeletionAdvice item) ListOf(item).Set(item, !item.IsSelected, IsShiftDown);
    }

    private void Advice_Ticked(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: DeletionAdvice item } box) ListOf(item).Set(item, box.IsChecked == true, IsShiftDown);
    }

    private void TickAllSuggestions_Click(object sender, RoutedEventArgs e) => TickAll(Advisor.Suggestions);
    private void TickAllLargest_Click(object sender, RoutedEventArgs e) => TickAll(ViewModel.LargestFiles);

    private static void TickAll(DeletionSelection list)
    {
        bool tick = list.AllTicked != true;
        list.SetAll(_ => tick);
    }

    private DeletionSelection ListOf(DeletionAdvice item) => ViewModel.LargestFiles.Items.Contains(item) ? ViewModel.LargestFiles : Advisor.Suggestions;

    private static bool IsShiftDown => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(global::Windows.System.VirtualKey.Shift)
        .HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);

    private async void AdviceAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DeletionAdvice item }) return;
        if (item.CanRecycle)
        {
            await Advisor.DeleteOneAsync(item);
            return;
        }

        switch (item.Place)
        {
            case CleanupPlace.Maintenance:
                (App.MainWindow as MainWindow)?.NavigateToTag("System");
                App.Services.GetRequiredService<SystemMaintenanceViewModel>().ScanJunkCommand.Execute(null);
                break;
            case CleanupPlace.MoreWays:
                MoreWays.StartBringIntoView();
                Reclaim.CheckCommand.Execute(null);
                break;
            case CleanupPlace.WindowsSettings:
                await global::Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:storagesense"));
                break;
        }
    }

    private void Folder_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is WinForge.Core.Storage.StorageNode folder) ViewModel.OpenFolder(folder);
    }

    private void AlwaysKeep_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) Advisor.AlwaysKeep(path);
    }

    private void StopKeeping_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path }) Advisor.StopKeeping(path);
    }

    private async void Reclaim_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WinForge.Core.Storage.ReclaimOption option }) await Reclaim.RunAsync(option);
    }

    private void QuickPath_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            ViewModel.SelectedPath = tag switch
            {
                "C:\\" => @"C:\",
                "User" => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                "Documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                _ => @"C:\"
            };
        }
    }
}
