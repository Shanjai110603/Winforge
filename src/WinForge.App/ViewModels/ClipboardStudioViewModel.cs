using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Clipboard;

namespace WinForge.App.ViewModels;

public partial class ClipboardStudioViewModel : ObservableObject
{
    private readonly IClipboardStudioService _clipboardService;

    public ClipboardStudioViewModel(IClipboardStudioService clipboardService)
    {
        _clipboardService = clipboardService;
        RefreshHistory();
    }

    [ObservableProperty]
    private ObservableCollection<ClipboardItem> _historyItems = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedItem))]
    private ClipboardItem? _selectedItem;

    public bool HasSelectedItem => SelectedItem != null;

    [ObservableProperty]
    private string _customInputText = string.Empty;

    [ObservableProperty]
    private string _transformedResult = string.Empty;

    [ObservableProperty]
    private string _statusMessage = "Encrypted local clipboard history active.";

    [RelayCommand]
    public void RefreshHistory()
    {
        HistoryItems.Clear();
        foreach (var item in _clipboardService.GetHistory())
        {
            HistoryItems.Add(item);
        }
    }

    [RelayCommand]
    public async Task AddCustomEntryAsync()
    {
        if (string.IsNullOrWhiteSpace(CustomInputText)) return;

        var item = await _clipboardService.AddItemAsync(CustomInputText.Trim());
        CustomInputText = string.Empty;
        StatusMessage = "Added entry to local clipboard history.";
        RefreshHistory();
    }

    [RelayCommand]
    public void ToggleMask(ClipboardItem item)
    {
        if (item == null) return;
        item.IsMasked = !item.IsMasked;
        RefreshHistory();
    }

    [RelayCommand]
    public async Task TogglePinAsync(ClipboardItem item)
    {
        if (item == null) return;
        await _clipboardService.SetPinnedAsync(item.Id, !item.IsPinned);
        RefreshHistory();
    }

    [RelayCommand]
    public async Task DeleteItemAsync(ClipboardItem item)
    {
        if (item == null) return;
        await _clipboardService.DeleteItemAsync(item.Id);
        RefreshHistory();
    }

    [RelayCommand]
    public async Task ClearHistoryAsync()
    {
        await _clipboardService.ClearHistoryAsync();
        StatusMessage = "Cleared unpinned clipboard history.";
        RefreshHistory();
    }

    [RelayCommand]
    public async Task ApplyTransformAsync(string transformName)
    {
        var textToTransform = SelectedItem?.Text ?? CustomInputText;
        if (string.IsNullOrEmpty(textToTransform))
        {
            StatusMessage = "Select a clipboard item or enter text to transform.";
            return;
        }

        if (Enum.TryParse<TextTransformType>(transformName, true, out var transform))
        {
            TransformedResult = await _clipboardService.TransformTextAsync(textToTransform, transform);
            StatusMessage = $"Applied {transformName} transformation.";
        }
    }
}
