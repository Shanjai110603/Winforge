using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;
using WinForge.Common.Models;

namespace WinForge.App.Views;

public sealed partial class AuditLogPage : Page
{
    public AuditLogViewModel ViewModel { get; }

    public AuditLogPage()
    {
        ViewModel = App.Services.GetRequiredService<AuditLogViewModel>();
        InitializeComponent();
    }

    private void OnRefreshClicked(object sender, RoutedEventArgs e)
    {
        ViewModel.LoadLogs();
    }

    private async void OnUndoItemClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is AuditEntry entry)
        {
            await ViewModel.UndoActionCommand.ExecuteAsync(entry);
        }
    }
}
