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
    private string _statusMessage = "Media Studio ready for screen capture, OCR, and redaction.";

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

    [RelayCommand]
    public async Task RedactCenterAsync()
    {
        if (SelectedCapture == null) return;

        IsCapturing = true;
        StatusMessage = "Applying blackout redaction box to center of image...";

        try
        {
            // Center 400x150 region
            int rx = Math.Max(0, (SelectedCapture.Width / 2) - 200);
            int ry = Math.Max(0, (SelectedCapture.Height / 2) - 75);
            var rect = new Rectangle(rx, ry, 400, 150);

            var result = await _mediaService.RedactRegionAsync(SelectedCapture.FilePath, rect, blackout: true);
            StatusMessage = result.Message;
            RefreshCaptures();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Redaction failed: {ex.Message}";
        }
        finally
        {
            IsCapturing = false;
        }
    }

    #region Screen Color Eyedropper State

    [ObservableProperty]
    private ScreenColorResult _sampledColor = new(0, 0, 79, 70, 229, "#4F46E5", "rgb(79, 70, 229)", "hsl(244, 75%, 59%)", "cmyk(65%, 69%, 0%, 10%)");

    [ObservableProperty]
    private ObservableCollection<ScreenColorResult> _colorHistory = new();

    [RelayCommand]
    public void PickColorAtCursor()
    {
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

