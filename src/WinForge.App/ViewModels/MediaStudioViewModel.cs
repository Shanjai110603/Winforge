using System.Collections.ObjectModel;
using System.Drawing;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Media;

namespace WinForge.App.ViewModels;

public partial class MediaStudioViewModel : ObservableObject
{
    private readonly IMediaStudioService _mediaService;
    private readonly IScreenColorPickerService _colorPickerService;

    public MediaStudioViewModel(
        IMediaStudioService mediaService,
        IScreenColorPickerService colorPickerService)
    {
        _mediaService = mediaService;
        _colorPickerService = colorPickerService;
        RefreshCaptures();

        // Sample initial default
        SampledColor = _colorPickerService.SampleColorAt(100, 100);
    }

    [ObservableProperty]
    private ObservableCollection<CapturedImageItem> _recentCaptures = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedCapture))]
    private CapturedImageItem? _selectedCapture;

    public bool HasSelectedCapture => SelectedCapture != null;

    [ObservableProperty]
    private bool _isCapturing;

    [ObservableProperty]
    private string _statusMessage = "Choose a picture, then drag over the part to hide.";

    [RelayCommand]
    public void RefreshCaptures()
    {
        RecentCaptures.Clear();
        foreach (var c in _mediaService.GetRecentCaptures())
        {
            RecentCaptures.Add(c);
        }
    }

    [RelayCommand]
    public async Task CaptureFullScreenAsync()
    {
        IsCapturing = true;
        StatusMessage = "Capturing display pixels...";

        try
        {
            var item = await _mediaService.CaptureFullScreenAsync();
            StatusMessage = $"Saved {item.FileName} ({item.FormattedDimensions}).";
            RefreshCaptures();
            SelectedCapture = item;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Capture failed: {ex.Message}";
        }
        finally
        {
            IsCapturing = false;
        }
    }

    /// <summary>Blackens part of the chosen picture, in the pixels of that picture.</summary>
    public async Task<bool> RedactAsync(Rectangle area)
    {
        if (SelectedCapture is not { } capture) return false;
        IsCapturing = true;
        try
        {
            var result = await _mediaService.RedactRegionAsync(capture.FilePath, area);
            StatusMessage = result.Message;
            return result.Success;
        }
        finally
        {
            IsCapturing = false;
        }
    }

    [RelayCommand]
    public void OpenCapturesFolder()
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_mediaService.CapturesFolder) { UseShellExecute = true });
    }

    #region Screen Color Eyedropper State

    [ObservableProperty]
    private string _pickColorText = "Pick a color";

    [ObservableProperty]
    private ScreenColorResult _sampledColor = new(0, 0, 79, 70, 229, "#4F46E5", "rgb(79, 70, 229)", "hsl(244, 75%, 59%)", "cmyk(65%, 69%, 0%, 10%)");

    [ObservableProperty]
    private ObservableCollection<ScreenColorResult> _colorHistory = new();

    [RelayCommand]
    public async Task PickColorAtCursorAsync()
    {
        // Time to move the mouse from this button to the colour
        for (var seconds = 3; seconds > 0; seconds--)
        {
            PickColorText = $"Point at the color... {seconds}";
            await Task.Delay(1000);
        }
        PickColorText = "Pick a color";

        var result = _colorPickerService.SampleColorAtCursor();
        SampledColor = result;

        // Add to history if not duplicate
        if (!ColorHistory.Any(c => c.Hex.Equals(result.Hex, StringComparison.OrdinalIgnoreCase)))
        {
            ColorHistory.Insert(0, result);
            if (ColorHistory.Count > 15)
            {
                ColorHistory.RemoveAt(ColorHistory.Count - 1);
            }
        }

        StatusMessage = $"Sampled {result.Hex} at ({result.X}, {result.Y}).";
    }

    [RelayCommand]
    public void SelectColorFromHistory(ScreenColorResult color)
    {
        if (color != null)
        {
            SampledColor = color;
            StatusMessage = $"Selected {color.Hex} from palette history.";
        }
    }

    #endregion
}

