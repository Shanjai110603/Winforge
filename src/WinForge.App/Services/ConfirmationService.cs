using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinForge.Common.Models;
using WinForge.Settings;

namespace WinForge.App.Services;

public interface IConfirmationService
{
    /// <summary>Shows what is about to happen and returns true only if the user agrees.</summary>
    Task<bool> ConfirmAsync(ActionPreview preview, string confirmButtonText);
}

public class ConfirmationService : IConfirmationService
{
    private const int MaxListedItems = 200;

    private readonly ISettingsManager _settings;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    public ConfirmationService(ISettingsManager settings)
    {
        _settings = settings;
    }

    public async Task<bool> ConfirmAsync(ActionPreview preview, string confirmButtonText)
    {
        if (!_settings.Safety.ConfirmDangerousActions) return true;

        // WinUI allows a single open dialog. A second request while one is open counts as "no".
        if (!await _oneAtATime.WaitAsync(0)) return false;
        try
        {
            var root = await GetXamlRootAsync();
            if (root == null) return false;

            var dialog = new ContentDialog
            {
                XamlRoot = root,
                RequestedTheme = (root.Content as FrameworkElement)?.RequestedTheme ?? ElementTheme.Default,
                Title = preview.Title,
                Content = BuildContent(preview),
                PrimaryButtonText = confirmButtonText,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    // The window may be hidden in the tray, in which case it has to be shown before asking.
    private static async Task<XamlRoot?> GetXamlRootAsync()
    {
        if (App.MainWindow is not MainWindow window) return null;
        if (!window.AppWindow.IsVisible) window.RestoreFromTray();

        for (int i = 0; i < 30; i++)
        {
            if (window.AppWindow.IsVisible && window.Content?.XamlRoot is { } root) return root;
            await Task.Delay(100);
        }
        return null;
    }

    private static UIElement BuildContent(ActionPreview preview)
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = preview.Explanation, TextWrapping = TextWrapping.Wrap });

        if (preview.AffectedItems.Count > 0)
        {
            var lines = preview.AffectedItems.Take(MaxListedItems).ToList();
            if (preview.AffectedItems.Count > MaxListedItems)
            {
                lines.Add($"… and {preview.AffectedItems.Count - MaxListedItems:N0} more");
            }

            panel.Children.Add(new ScrollViewer
            {
                MaxHeight = 240,
                Content = new TextBlock
                {
                    Text = string.Join("\n", lines),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true
                }
            });
        }

        foreach (var warning in preview.Warnings)
        {
            panel.Children.Add(new TextBlock { Text = warning, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
        }

        return panel;
    }
}
