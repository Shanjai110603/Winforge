using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using WinForge.App.ViewModels;

namespace WinForge.App.Views;

public sealed partial class MediaStudioPage : Page
{
    public MediaStudioViewModel ViewModel { get; }

    private global::Windows.Foundation.Point? _start;

    public MediaStudioPage()
    {
        ViewModel = App.Services.GetRequiredService<MediaStudioViewModel>();
        InitializeComponent();

        // The view model outlives this page.
        Loaded += (_, _) => { ViewModel.PropertyChanged += OnViewModelChanged; ShowPreview(); };
        Unloaded += (_, _) => ViewModel.PropertyChanged -= OnViewModelChanged;
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.SelectedCapture)) ShowPreview();
    }

    private void ShowPreview()
    {
        ClearSelection();
        Preview.Source = ViewModel.SelectedCapture is { } capture && System.IO.File.Exists(capture.FilePath)
            ? new BitmapImage { CreateOptions = BitmapCreateOptions.IgnoreImageCache, UriSource = new Uri(capture.FilePath) }
            : null;
    }

    private void ClearSelection()
    {
        _start = null;
        SelectionBox.Visibility = Visibility.Collapsed;
        HideArea.Visibility = Visibility.Collapsed;
    }

    private void Selection_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (Preview.Source == null) return;
        ClearSelection();
        _start = e.GetCurrentPoint(Selection).Position;
        Selection.CapturePointer(e.Pointer);
    }

    private void Selection_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_start is not { } start) return;
        var end = e.GetCurrentPoint(Selection).Position;
        double x = Math.Clamp(end.X, 0, Selection.ActualWidth), y = Math.Clamp(end.Y, 0, Selection.ActualHeight);
        Canvas.SetLeft(SelectionBox, Math.Min(start.X, x));
        Canvas.SetTop(SelectionBox, Math.Min(start.Y, y));
        SelectionBox.Width = Math.Abs(x - start.X);
        SelectionBox.Height = Math.Abs(y - start.Y);
        SelectionBox.Visibility = Visibility.Visible;
    }

    private void Selection_PointerReleased(object sender, PointerRoutedEventArgs e) => Selection.ReleasePointerCapture(e.Pointer);

    private void Selection_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _start = null;
        if (SelectionBox.Visibility == Visibility.Visible && SelectionBox.Width >= 4 && SelectionBox.Height >= 4) HideArea.Visibility = Visibility.Visible;
        else ClearSelection();
    }

    private async void HideArea_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedCapture is not { } capture || Selection.ActualWidth <= 0) return;

        // From the size on the page to the size of the picture. Rounded outwards, so no edge stays readable.
        double scaleX = capture.Width / Selection.ActualWidth, scaleY = capture.Height / Selection.ActualHeight;
        var area = System.Drawing.Rectangle.FromLTRB(
            (int)Math.Floor(Canvas.GetLeft(SelectionBox) * scaleX),
            (int)Math.Floor(Canvas.GetTop(SelectionBox) * scaleY),
            (int)Math.Ceiling((Canvas.GetLeft(SelectionBox) + SelectionBox.Width) * scaleX),
            (int)Math.Ceiling((Canvas.GetTop(SelectionBox) + SelectionBox.Height) * scaleY));
        HideArea.IsEnabled = false;
        try { await ViewModel.RedactAsync(area); }
        finally { HideArea.IsEnabled = true; }
        ShowPreview();
    }

    private void CopyColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string text && !string.IsNullOrEmpty(text))
        {
            var dp = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
            dp.SetText(text);
            global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
        }
    }
}
