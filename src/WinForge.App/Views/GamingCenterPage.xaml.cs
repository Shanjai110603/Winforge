using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;

namespace WinForge.App.Views;

public sealed partial class GamingCenterPage : Page
{
    public GamingCenterViewModel ViewModel { get; }

    public GamingCenterPage()
    {
        ViewModel = App.Services.GetRequiredService<GamingCenterViewModel>();
        InitializeComponent();
    }
}
