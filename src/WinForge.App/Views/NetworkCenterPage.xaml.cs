using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;
using WinForge.Core.Network;

namespace WinForge.App.Views;

public sealed partial class NetworkCenterPage : Page
{
    public NetworkCenterViewModel ViewModel { get; }

    public NetworkCenterPage()
    {
        ViewModel = App.Services.GetRequiredService<NetworkCenterViewModel>();
        InitializeComponent();
    }

    private async void OnRevealPasswordClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.DataContext is SavedWifiProfile profile)
        {
            await ViewModel.RevealWifiPasswordAsync(profile);
        }
    }
}
