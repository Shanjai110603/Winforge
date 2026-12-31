using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;

namespace WinForge.App.Views;

public sealed partial class MediaStudioPage : Page
{
    public MediaStudioViewModel ViewModel { get; }

    public MediaStudioPage()
    {
        ViewModel = App.Services.GetRequiredService<MediaStudioViewModel>();
        InitializeComponent();
    }

    private void CopyColor_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string text && !string.IsNullOrEmpty(text))
        {
            var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
            dp.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
        }
    }
}
