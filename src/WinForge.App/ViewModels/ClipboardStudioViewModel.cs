using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Windows.ApplicationModel.DataTransfer;
using WinForge.Core.Clipboard;
using WinForge.Settings;

namespace WinForge.App.ViewModels;

public partial class ClipboardStudioViewModel : ObservableObject
{
    private readonly IClipboardStudioService _clipboardService;

    private readonly IClipboardMonitor _monitor;
    private readonly ISettingsManager _settings;

    public ClipboardStudioViewModel(IClipboardStudioService clipboardService, IClipboardMonitor monitor, ISettingsManager settings)
    {
        _clipboardService = clipboardService;
        _monitor = monitor;
        _settings = settings;
        _isRecording = monitor.IsRunning;
        _statusMessage = DescribeRecording(_isRecording);
        RefreshHistory();

        var dispatcher = DispatcherQueue.GetForCurrentThread();
        _clipboardService.HistoryChanged += () => dispatcher.TryEnqueue(RefreshHistory);
    }

    [ObservableProperty]
    private bool _isRecording;

    partial void OnIsRecordingChanged(bool value)
    {
        if (value && !_monitor.Start())
        {
            StatusMessage = "Windows did not allow WinForge to watch the clipboard.";
            return;
        }
        if (!value) _monitor.Stop();
        _settings.UpdateGeneral(g => g with { RecordClipboard = value });
        StatusMessage = DescribeRecording(value);
    }

    private static string DescribeRecording(bool isRecording) => isRecording
        ? "Text you copy is added to this list."
        : "Recording is off. Turn it on to list the text you copy.";

    [RelayCommand]
    public void CopyItem(ClipboardItem item)
    {
        if (item == null) return;
        try
        {
            var data = new DataPackage();
            data.SetText(item.Text);
            Clipboard.SetContent(data);
            Clipboard.Flush(); // Keeps it pasteable after WinForge closes
            StatusMessage = "Copied.";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            StatusMessage = "Another program is using the clipboard. Try again.";
        }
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
    private string _statusMessage;

    [RelayCommand]
    public void RefreshHistory()
    {
        var selected = SelectedItem;
        HistoryItems.Clear();
        foreach (var item in _clipboardService.GetHistory())
        {
            HistoryItems.Add(item);
        }
        SelectedItem = selected != null && HistoryItems.Contains(selected) ? selected : null;
    }

    [RelayCommand]
    public async Task AddCustomEntryAsync()
    {
        if (string.IsNullOrWhiteSpace(CustomInputText)) return;

        var item = await _clipboardService.AddItemAsync(CustomInputText.Trim());
        CustomInputText = string.Empty;
        StatusMessage = "Added.";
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
