using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;

namespace WinForge.App.Views;

public sealed partial class PerformancePage : Page
{
    public ProcessManagerViewModel ViewModel { get; }

    public PerformancePage()
    {
        ViewModel = App.Services.GetRequiredService<ProcessManagerViewModel>();
        InitializeComponent();

        Loaded += (_, _) =>
        {
            if (ViewModel.FilteredProcesses.Count == 0)
            {
                ViewModel.RefreshProcessesCommand.Execute(null);
            }
        };
    }
}
