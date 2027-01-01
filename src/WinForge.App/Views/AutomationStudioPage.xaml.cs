using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;
using WinForge.Core.Automation;

namespace WinForge.App.Views;

public sealed partial class AutomationStudioPage : Page
{
    public AutomationStudioViewModel ViewModel { get; }

    public AutomationStudioPage()
    {
        ViewModel = App.Services.GetRequiredService<AutomationStudioViewModel>();
        InitializeComponent();
    }

    private void Trigger_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is not TriggerChoice choice || choice == ViewModel.NewTrigger) return;
        ViewModel.NewTrigger = choice;
        ViewModel.NewTriggerValue = string.Empty;
    }

    private void Action_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is not ActionChoice choice || choice == ViewModel.NewAction) return;
        ViewModel.NewAction = choice;
        ViewModel.NewActionValue = string.Empty;
    }

    private void RunRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is WorkflowRule rule)
        {
            ViewModel.RunWorkflowCommand.Execute(rule);
        }
    }

    private void ToggleRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is WorkflowRule rule)
        {
            ViewModel.ToggleWorkflowCommand.Execute(rule);
        }
    }

    private void DeleteRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is WorkflowRule rule)
        {
            ViewModel.DeleteWorkflowCommand.Execute(rule);
        }
    }
}
