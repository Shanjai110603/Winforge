using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinForge.App.ViewModels;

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
        if (sender is Button { Tag: string path }) Advisor.OpenLocation(path);
    }

    private void Folder_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is WinForge.Core.Storage.StorageNode folder) ViewModel.OpenFolder(folder);
    }

    private void AlwaysKeep_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path }) Advisor.AlwaysKeep(path);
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
