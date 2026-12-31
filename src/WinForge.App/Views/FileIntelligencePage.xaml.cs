using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinForge.App.ViewModels;

namespace WinForge.App.Views;

public sealed partial class FileIntelligencePage : Page
{
    public FileIntelligenceViewModel ViewModel { get; }

    public FileIntelligencePage()
    {
        ViewModel = App.Services.GetRequiredService<FileIntelligenceViewModel>();
        InitializeComponent();
    }

    private async void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = await PickFolderAsync();
        if (!string.IsNullOrEmpty(folder))
        {
            ViewModel.RenameFolderPath = folder;
            ViewModel.RefreshRenamePreviewCommand.Execute(null);
        }
    }

    private async void BrowseDuplicateFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = await PickFolderAsync();
        if (!string.IsNullOrEmpty(folder))
        {
            ViewModel.DuplicateScanPath = folder;
        }
    }

    private async void BrowseChecksumFile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var filePicker = new FileOpenPicker();
            filePicker.SuggestedStartLocation = PickerLocationId.Downloads;
            filePicker.FileTypeFilter.Add("*");

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(filePicker, hwnd);

            var file = await filePicker.PickSingleFileAsync();
            if (file != null)
            {
                ViewModel.ChecksumFilePath = file.Path;
                await ViewModel.ComputeChecksumsAsync();
            }
        }
        catch { }
    }

    private async void BrowseOrganizerFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = await PickFolderAsync();
        if (!string.IsNullOrEmpty(folder))
        {
            ViewModel.OrganizerFolderPath = folder;
        }
    }

    private void CopyHash_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string text && !string.IsNullOrEmpty(text))
        {
            var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
            dp.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
        }
    }

    private async Task<string?> PickFolderAsync()
    {
        try
        {
            var folderPicker = new FolderPicker();
            folderPicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            folderPicker.FileTypeFilter.Add("*");

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(folderPicker, hwnd);

            var storageFolder = await folderPicker.PickSingleFolderAsync();
            return storageFolder?.Path;
        }
        catch
        {
            return null;
        }
    }
}
