using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;

namespace WinForge.App.Views;

public sealed partial class SystemMaintenancePage : Page
{
    public SystemMaintenanceViewModel ViewModel { get; }

    public SystemMaintenancePage()
    {
        ViewModel = App.Services.GetRequiredService<SystemMaintenanceViewModel>();
        InitializeComponent();

        Loaded += (_, _) =>
        {
            if (ViewModel.JunkCategories.Count == 0)
            {
                ViewModel.ScanJunkCommand.Execute(null);
            }
        };
    }
}
