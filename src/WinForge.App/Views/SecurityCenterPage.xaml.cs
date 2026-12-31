using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;
using WinForge.Core.Security;

namespace WinForge.App.Views;

public sealed partial class SecurityCenterPage : Page
{
    public SecurityCenterViewModel ViewModel { get; }

    public SecurityCenterPage()
    {
        ViewModel = App.Services.GetRequiredService<SecurityCenterViewModel>();
        InitializeComponent();
    }

    private void OnEndProcessClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.DataContext is SuspiciousProcessItem item)
        {
            ViewModel.TerminateProcess(item);
        }
    }
}
