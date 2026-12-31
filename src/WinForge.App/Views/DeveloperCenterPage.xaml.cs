using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;

namespace WinForge.App.Views;

public sealed partial class DeveloperCenterPage : Page
{
    public DeveloperCenterViewModel ViewModel { get; }

    public DeveloperCenterPage()
    {
        ViewModel = App.Services.GetRequiredService<DeveloperCenterViewModel>();
        InitializeComponent();
    }
}
