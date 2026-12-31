using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;

namespace WinForge.App.Views;

public sealed partial class DashboardPage : Page
{
    public DashboardViewModel ViewModel { get; }

    public DashboardPage()
    {
        ViewModel = App.Services.GetRequiredService<DashboardViewModel>();
        InitializeComponent();
    }

    private void NavigateTo(string tag)
    {
        var shell = App.Services.GetRequiredService<ShellViewModel>();
        shell.RequestNavigation(tag);
    }

    private void OnCpuCardTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) => NavigateTo("Performance");
    private void OnRamCardTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) => NavigateTo("Performance");
    private void OnStorageCardTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) => NavigateTo("Storage");
    private void OnGpuCardTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) => NavigateTo("Gaming");
    private void OnNetworkCardTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) => NavigateTo("Network");

    private void OnOpenSearchClicked(object sender, RoutedEventArgs e)
    {
        var shell = App.Services.GetRequiredService<ShellViewModel>();
        shell.IsCommandPaletteOpen = true;
    }

    private void OnBulkRenameClicked(object sender, RoutedEventArgs e) => NavigateTo("Files");
    private void OnDuplicateScanClicked(object sender, RoutedEventArgs e) => NavigateTo("Files");
    private void OnDeepUninstallClicked(object sender, RoutedEventArgs e) => NavigateTo("Apps");
    private void OnStorageTreemapClicked(object sender, RoutedEventArgs e) => NavigateTo("Storage");
    private void OnFixMyPcClicked(object sender, RoutedEventArgs e) => NavigateTo("System");

    private void OnRecommendationActionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string cmd)
        {
            switch (cmd)
            {
                case "clean:temp":
                case "clean_temp":
                    NavigateTo("System");
                    break;
                case "startup:review":
                case "review_startup":
                    NavigateTo("Apps");
                    break;
                case "storage:analyze":
                case "storage_cleanup":
                    NavigateTo("Storage");
                    break;
                default:
                    NavigateTo("System");
                    break;
            }
        }
    }

    private void OnViewAuditHistoryClicked(object sender, RoutedEventArgs e) => NavigateTo("Audit");
}
