using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;
using WinForge.Core.Clipboard;

namespace WinForge.App.Views;

public sealed partial class ClipboardStudioPage : Page
{
    public ClipboardStudioViewModel ViewModel { get; }

    public ClipboardStudioPage()
    {
        ViewModel = App.Services.GetRequiredService<ClipboardStudioViewModel>();
        InitializeComponent();
    }

    private void ToggleMask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is ClipboardItem item)
        {
            ViewModel.ToggleMaskCommand.Execute(item);
        }
    }

    private void CopyItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is ClipboardItem item)
        {
            ViewModel.CopyItemCommand.Execute(item);
        }
    }

    private void TogglePin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is ClipboardItem item)
        {
            ViewModel.TogglePinCommand.Execute(item);
        }
    }

    private void DeleteItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is ClipboardItem item)
        {
            ViewModel.DeleteItemCommand.Execute(item);
        }
    }

    private void TransformTrim_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyTransformCommand.Execute("Trim");
    private void TransformLower_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyTransformCommand.Execute("LowerCase");
    private void TransformUpper_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyTransformCommand.Execute("UpperCase");
    private void TransformTitle_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyTransformCommand.Execute("TitleCase");
    private void TransformJson_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyTransformCommand.Execute("JsonStringify");
    private void TransformUrl_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyTransformCommand.Execute("UrlEncode");
    private void TransformBase64_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyTransformCommand.Execute("Base64Encode");
    private void TransformStripMd_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyTransformCommand.Execute("StripMarkdown");
}
