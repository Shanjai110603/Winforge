using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;
using WinForge.Core.Windows;

namespace WinForge.App.Views;

public sealed partial class WindowWorkspacePage : Page
{
    public WindowWorkspaceViewModel ViewModel { get; }

    public WindowWorkspacePage()
    {
        ViewModel = App.Services.GetRequiredService<WindowWorkspaceViewModel>();
        InitializeComponent();

        Loaded += (_, _) =>
        {
            if (ViewModel.OpenWindows.Count == 0)
            {
                ViewModel.RefreshWindowsCommand.Execute(null);
            }
        };
    }

    private void ToggleTopMost_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is CapturedWindowItem item)
        {
            ViewModel.ToggleAlwaysOnTopCommand.Execute(item);
        }
    }

    private void SnapZone1_Click(object sender, RoutedEventArgs e) => SnapToZoneIndex(sender, 0);
    private void SnapZone2_Click(object sender, RoutedEventArgs e) => SnapToZoneIndex(sender, 1);
    private void SnapZone3_Click(object sender, RoutedEventArgs e) => SnapToZoneIndex(sender, 2);

    private void SnapZone4_Click(object sender, RoutedEventArgs e) => SnapToZoneIndex(sender, 3);

    private void SnapToZoneIndex(object sender, int zoneIndex)
    {
        if (sender is FrameworkElement elem && elem.DataContext is CapturedWindowItem item)
        {
            var layout = ViewModel.SelectedLayout;
            if (layout != null && layout.Zones.Count > zoneIndex)
            {
                var zone = layout.Zones[zoneIndex];
                ViewModel.SnapToZoneCommand.Execute(Tuple.Create(item, zone));
            }
            else
            {
                ViewModel.StatusMessage = $"The chosen layout has no zone {zoneIndex + 1}.";
            }
        }
    }

    private void DeleteSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: WorkspaceSnapshot snapshot }) ViewModel.DeleteWorkspaceCommand.Execute(snapshot);
    }

    private void RestoreSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is WorkspaceSnapshot snap)
        {
            ViewModel.RestoreWorkspaceCommand.Execute(snap);
        }
    }
}
