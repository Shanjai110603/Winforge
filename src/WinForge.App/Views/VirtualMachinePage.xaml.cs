using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;
using WinForge.Core.Virtualization;

namespace WinForge.App.Views;

public sealed partial class VirtualMachinePage : Page
{
    public VirtualMachineViewModel ViewModel { get; }

    public VirtualMachinePage()
    {
        ViewModel = App.Services.GetRequiredService<VirtualMachineViewModel>();
        InitializeComponent();
    }

    private async void OnVmActionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: HyperVvmItem vm, Tag: string action }) await ViewModel.ControlHyperVvmAsync((vm.Name, action));
    }

    private async void OnStartDistroClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.DataContext is WslDistroItem item)
        {
            await ViewModel.StartWslDistroAsync(item.Name);
        }
    }

    private async void OnTerminateDistroClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.DataContext is WslDistroItem item)
        {
            await ViewModel.TerminateWslDistroAsync(item.Name);
        }
    }
}
