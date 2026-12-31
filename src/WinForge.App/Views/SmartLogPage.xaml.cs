using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;

namespace WinForge.App.Views;

public sealed partial class SmartLogPage : Page
{
    public SmartLogViewModel ViewModel { get; }

    public SmartLogPage()
    {
        ViewModel = App.Services.GetRequiredService<SmartLogViewModel>();
        InitializeComponent();
    }
}
