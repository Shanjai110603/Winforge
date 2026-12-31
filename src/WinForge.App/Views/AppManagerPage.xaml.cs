using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;

namespace WinForge.App.Views;

public sealed partial class AppManagerPage : Page
{
    public AppManagerViewModel ViewModel { get; }

    public AppManagerPage()
    {
        ViewModel = App.Services.GetRequiredService<AppManagerViewModel>();
        InitializeComponent();

        Loaded += (_, _) =>
        {
            if (ViewModel.FilteredApps.Count == 0)
            {
                ViewModel.RefreshAppsCommand.Execute(null);
            }
        };
    }
}
