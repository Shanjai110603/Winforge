using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using WinForge.App.ViewModels;
using WinForge.Core.Audio;

namespace WinForge.App.Views;

public sealed partial class AudioStudioPage : Page
{
    public AudioStudioViewModel ViewModel { get; }

    public AudioStudioPage()
    {
        ViewModel = App.Services.GetRequiredService<AudioStudioViewModel>();
        InitializeComponent();
    }

    private void MuteButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is AudioSessionItem item)
        {
            ViewModel.ToggleMuteCommand.Execute(item);
        }
    }

    private void VolumeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is AudioSessionItem item)
        {
            ViewModel.SetVolumeCommand.Execute((item, (int)e.NewValue));
        }
    }
}
