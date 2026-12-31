using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;
using WinForge.Core.Plugins;

namespace WinForge.App.Views;

public sealed partial class PluginCenterPage : Page
{
    public PluginCenterViewModel ViewModel { get; }

    public PluginCenterPage()
    {
        ViewModel = App.Services.GetRequiredService<PluginCenterViewModel>();
        InitializeComponent();
    }

    private void TogglePlugin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is PluginItem plugin)
        {
            ViewModel.TogglePluginCommand.Execute(plugin);
        }
    }
}
