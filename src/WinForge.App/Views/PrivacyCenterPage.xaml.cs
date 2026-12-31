using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;
using WinForge.Core.Privacy;

namespace WinForge.App.Views;

public sealed partial class PrivacyCenterPage : Page
{
    public PrivacyCenterViewModel ViewModel { get; }

    public PrivacyCenterPage()
    {
        ViewModel = App.Services.GetRequiredService<PrivacyCenterViewModel>();
        InitializeComponent();
    }

    private void ToggleSetting_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is PrivacySettingItem item)
        {
            ViewModel.ToggleSettingCommand.Execute(item);
        }
    }
}
