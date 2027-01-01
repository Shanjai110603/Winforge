using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.App.ViewModels;
using WinForge.Core.Input;
using WinForge.Core.Input.Catalog;

namespace WinForge.App.Views;

public sealed partial class InputStudioPage : Page
{
    public InputStudioViewModel ViewModel { get; }

    public InputStudioPage()
    {
        try
        {
            ViewModel = App.Services.GetRequiredService<InputStudioViewModel>();
            ViewModel.EnsureDispatcher();
            InitializeComponent();

            Loaded += async (s, e) =>
            {
                try
                {
                    await ViewModel.InitializeAsync();
                }
                catch (Exception ex)
                {
                    Serilog.Log.Error(ex, "Error initializing InputStudioPage layout");
                }
            };
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Fatal error constructing InputStudioPage");
            throw;
        }
    }

    private void KeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem)
        {
            var keyId = (elem.DataContext as VisualKeyModel)?.KeyId ?? elem.Tag as string;
            if (!string.IsNullOrEmpty(keyId))
            {
                ViewModel.ToggleKeyCommand.Execute(keyId);
            }
        }
    }

    private void MouseButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem)
        {
            var btnId = (elem.DataContext as VisualMouseButtonModel)?.ButtonId ?? elem.Tag as string;
            if (!string.IsNullOrEmpty(btnId))
            {
                ViewModel.ToggleMouseButtonCommand.Execute(btnId);
            }
        }
    }

    private void Gesture_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem)
        {
            var gestureId = (elem.DataContext as VisualTrackpadGestureModel)?.GestureId ?? elem.Tag as string;
            if (!string.IsNullOrEmpty(gestureId))
            {
                ViewModel.ToggleGestureCommand.Execute(gestureId);
            }
        }
    }

    private void ProfilePill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.Tag is string profileName)
        {
            ViewModel.SetKeyboardProfileCommand.Execute(profileName);
        }
    }

    private void DeviceTypeTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.Tag is string tagStr && int.TryParse(tagStr, out int idx))
        {
            ViewModel.SelectedDeviceTypeIndex = idx;
        }
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SaveProfileCommand.Execute(null);
    }

    private void ToggleDeviceLock_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleDeviceEnabledCommand.Execute(null);
    }

    private void ToggleProbe_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleKeyProbeCommand.Execute(null);
    }

    private async void RuleEnabled_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box) return;
        var id = box.DataContext switch
        {
            RemapRuleItem rule => rule.Id,
            KeyChordItem chord => chord.Id,
            _ => null
        };
        if (id != null) await ViewModel.SetRuleEnabledAsync(id, box.IsChecked == true);
    }

    private void RemoveRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is RemapRuleItem rule)
        {
            ViewModel.RemoveRemapRuleCommand.Execute(rule);
        }
    }

    private void RemoveChord_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is KeyChordItem chord)
        {
            ViewModel.RemoveChordCommand.Execute(chord);
        }
    }

    private void SelectDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.DataContext is InputDeviceItem device)
        {
            ViewModel.SelectedDevice = device;
            PageScrollViewer?.ChangeView(null, 0, null);
        }
    }

    private void RefreshDevices_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.RefreshDevicesCommand.Execute(null);
    }

    private void ApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement elem && elem.Tag is string preset)
        {
            ViewModel.ApplyPresetCommand.Execute(preset);
        }
    }

    private void ToggleNumPad_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleNumPadCommand.Execute(null);
    }

    private void ToggleCopilot_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleCopilotCommand.Execute(null);
    }

    private void ToggleIso_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleIsoCommand.Execute(null);
    }

    private void AddRemapRule_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.AddRemapRuleCommand.Execute(null);
    }

    private void AddChord_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.AddChordCommand.Execute(null);
    }

    private void ApplyMouseSettings_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ApplyMouseSettingsCommand.Execute(null);
    }
}
