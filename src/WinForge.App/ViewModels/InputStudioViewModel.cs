using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Input;
using WinForge.Core.Input.Catalog;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class InputStudioViewModel : ObservableObject
{
    private readonly IInputHookService _inputService;
    private readonly IAuditRepository _auditRepository;
    private DispatcherQueue? _dispatcher;
    private readonly SemaphoreSlim _layoutLock = new(1, 1);
    private KeyDiscoverySession? _currentDiscoverySession;
    private bool _isInternalDeviceSwitch;

    public InputStudioViewModel(IInputHookService inputService, IAuditRepository auditRepository)
    {
        _inputService = inputService;
        _auditRepository = auditRepository;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        _inputService.DeviceKeyActuated += OnDeviceKeyActuated;

        try
        {
            RefreshDevices();
            RefreshRules();

            MouseSettings = _inputService.GetMouseSettings();
            VerticalScrollLines = MouseSettings.VerticalScrollLines;
            PointerSensitivity = MouseSettings.PointerSensitivity;

            if (Devices.Count > 0)
            {
                _selectedDevice = Devices[0];
                IsKeyboardSelected = _selectedDevice.DeviceType == InputDeviceType.Keyboard;
                IsMouseSelected = _selectedDevice.DeviceType == InputDeviceType.Mouse;
                IsTrackpadSelected = _selectedDevice.DeviceType == InputDeviceType.Trackpad;
                _selectedDeviceTypeIndex = _selectedDevice.DeviceType switch
                {
                    InputDeviceType.Keyboard => 0,
                    InputDeviceType.Mouse => 1,
                    InputDeviceType.Trackpad => 2,
                    _ => 0
                };
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Error initializing InputStudioViewModel");
        }
    }

    public async Task InitializeAsync()
    {
        if (SelectedDevice != null)
        {
            await LoadAdaptiveLayoutAsync(SelectedDevice.Id);
        }
    }

    public void EnsureDispatcher()
    {
        _dispatcher ??= DispatcherQueue.GetForCurrentThread();
    }

    private void RunOnUIThread(Action action)
    {
        EnsureDispatcher();
        if (_dispatcher == null || _dispatcher.HasThreadAccess)
        {
            action();
        }
        else
        {
            _dispatcher.TryEnqueue(() => action());
        }
    }

    #region Observable Properties

    [ObservableProperty]
    private ObservableCollection<InputDeviceItem> _devices = new();

    [ObservableProperty]
    private InputDeviceItem? _selectedDevice;

    [ObservableProperty]
    private ObservableCollection<VisualKeyModel> _visualKeys = new();

    [ObservableProperty]
    private ObservableCollection<VisualMouseButtonModel> _mouseButtons = new();

    [ObservableProperty]
    private ObservableCollection<VisualTrackpadGestureModel> _trackpadGestures = new();

    // Legacy row collections
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _row0Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _row1Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _row2Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _row3Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _row4Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _row5Keys = new();

    // Precision Island Cluster Collections
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _alphaRow0Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _alphaRow1Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _alphaRow2Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _alphaRow3Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _alphaRow4Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _alphaRow5Keys = new();

    [ObservableProperty] private ObservableCollection<VisualKeyModel> _navRow0Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _navRow1Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _navRow2Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _navRow3Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _navRow4Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _navRow5Keys = new();

    [ObservableProperty] private ObservableCollection<VisualKeyModel> _numPadRow0Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _numPadRow1Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _numPadRow2Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _numPadRow3Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _numPadRow4Keys = new();
    [ObservableProperty] private ObservableCollection<VisualKeyModel> _numPadRow5Keys = new();

    public Visibility NavClusterVisibility =>
        (SelectedKeyboardProfile == KeyboardLayoutProfile.Minimal60 ||
         SelectedKeyboardProfile == KeyboardLayoutProfile.FullLaptop96)
            ? Visibility.Collapsed
            : Visibility.Visible;

    public Visibility NumPadClusterVisibility =>
        (SelectedKeyboardProfile == KeyboardLayoutProfile.Minimal60 ||
         SelectedKeyboardProfile == KeyboardLayoutProfile.Tenkeyless87 ||
         SelectedKeyboardProfile == KeyboardLayoutProfile.CompactLaptop75 ||
         SelectedNumPadStyle == NumPadStyle.None)
            ? Visibility.Collapsed
            : Visibility.Visible;

    public double ClusterSpacing =>
        SelectedKeyboardProfile == KeyboardLayoutProfile.FullLaptop96 ? 4.0 : 14.0;

    [ObservableProperty]
    private KeyboardLayoutProfile _selectedKeyboardProfile = KeyboardLayoutProfile.FullLaptop96;

    partial void OnSelectedKeyboardProfileChanged(KeyboardLayoutProfile value)
    {
        OnPropertyChanged(nameof(NavClusterVisibility));
        OnPropertyChanged(nameof(NumPadClusterVisibility));
        OnPropertyChanged(nameof(ClusterSpacing));
    }

    [ObservableProperty]
    private NumPadStyle _selectedNumPadStyle = NumPadStyle.LaptopCondensed;

    partial void OnSelectedNumPadStyleChanged(NumPadStyle value)
    {
        OnPropertyChanged(nameof(NumPadClusterVisibility));
    }

    [ObservableProperty]
    private bool _hasCopilotKey;

    [ObservableProperty]
    private bool _isIsoLayout;

    [ObservableProperty]
    private bool _isKeyboardSelected = true;

    [ObservableProperty]
    private bool _isMouseSelected;

    [ObservableProperty]
    private bool _isTrackpadSelected;

    [ObservableProperty]
    private int _selectedDeviceTypeIndex;

    partial void OnSelectedDeviceTypeIndexChanged(int value)
    {
        if (_isInternalDeviceSwitch) return;
        _isInternalDeviceSwitch = true;
        try
        {
            switch (value)
            {
                case 0:
                    IsKeyboardSelected = true;
                    IsMouseSelected = false;
                    IsTrackpadSelected = false;
                    var kb = Devices.FirstOrDefault(d => d.DeviceType == InputDeviceType.Keyboard);
                    if (kb != null && SelectedDevice != kb) SelectedDevice = kb;
                    break;
                case 1:
                    IsKeyboardSelected = false;
                    IsMouseSelected = true;
                    IsTrackpadSelected = false;
                    var ms = Devices.FirstOrDefault(d => d.DeviceType == InputDeviceType.Mouse);
                    if (ms != null && SelectedDevice != ms) SelectedDevice = ms;
                    break;
                case 2:
                    IsKeyboardSelected = false;
                    IsMouseSelected = false;
                    IsTrackpadSelected = true;
                    var tp = Devices.FirstOrDefault(d => d.DeviceType == InputDeviceType.Trackpad);
                    if (tp != null && SelectedDevice != tp) SelectedDevice = tp;
                    break;
            }
        }
        finally
        {
            _isInternalDeviceSwitch = false;
        }
    }

    public Visibility KeyboardVisibility => IsKeyboardSelected ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MouseVisibility => IsMouseSelected ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TrackpadVisibility => IsTrackpadSelected ? Visibility.Visible : Visibility.Collapsed;

    partial void OnIsKeyboardSelectedChanged(bool value) => OnPropertyChanged(nameof(KeyboardVisibility));
    partial void OnIsMouseSelectedChanged(bool value) => OnPropertyChanged(nameof(MouseVisibility));
    partial void OnIsTrackpadSelectedChanged(bool value) => OnPropertyChanged(nameof(TrackpadVisibility));

    [ObservableProperty]
    private int _disabledKeyCount;

    [ObservableProperty]
    private bool _isDeviceDisabled;

    [ObservableProperty]
    private bool _isProbingActive;

    [ObservableProperty]
    private int _probedKeyCount;

    [ObservableProperty]
    private string _probeStatusText = "Hardware Key Probe ready. Strike physical keys to test detection.";

    [ObservableProperty]
    private ObservableCollection<RemapRuleItem> _remapRules = new();

    [ObservableProperty]
    private ObservableCollection<KeyChordItem> _chords = new();

    [ObservableProperty]
    private MouseEnhancementSettings _mouseSettings = new();

    [ObservableProperty]
    private int _verticalScrollLines = 3;

    [ObservableProperty]
    private int _pointerSensitivity = 10;

    [ObservableProperty]
    private bool _reverseScrollDirection;

    [ObservableProperty]
    private bool _palmRejectionEnabled = true;

    [ObservableProperty]
    private bool _disableTrackpadWhenMouseConnected;

    [ObservableProperty]
    private string _newTriggerKey = string.Empty;

    [ObservableProperty]
    private string _newTargetAction = string.Empty;

    [ObservableProperty]
    private bool _newIsHoldModifier;

    [ObservableProperty]
    private string _newChordKey1 = string.Empty;

    [ObservableProperty]
    private string _newChordKey2 = string.Empty;

    [ObservableProperty]
    private string _newChordAction = string.Empty;

    [ObservableProperty]
    private string _statusMessage = "Input Studio ready. Precision hardware canvas loaded.";

    #endregion

    partial void OnSelectedDeviceChanged(InputDeviceItem? value)
    {
        if (value == null) return;

        IsKeyboardSelected = value.DeviceType == InputDeviceType.Keyboard;
        IsMouseSelected = value.DeviceType == InputDeviceType.Mouse;
        IsTrackpadSelected = value.DeviceType == InputDeviceType.Trackpad;

        int newIdx = value.DeviceType switch
        {
            InputDeviceType.Keyboard => 0,
            InputDeviceType.Mouse => 1,
            InputDeviceType.Trackpad => 2,
            _ => 0
        };

        if (SelectedDeviceTypeIndex != newIdx && !_isInternalDeviceSwitch)
        {
            _isInternalDeviceSwitch = true;
            try
            {
                SelectedDeviceTypeIndex = newIdx;
            }
            finally
            {
                _isInternalDeviceSwitch = false;
            }
        }

        _ = LoadAdaptiveLayoutAsync(value.Id);
    }

    [RelayCommand]
    public async Task LoadAdaptiveLayoutAsync(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return;

        await _layoutLock.WaitAsync();
        try
        {
            var layout = await _inputService.GetAdaptiveLayoutAsync(deviceId);

            RunOnUIThread(() =>
            {
                SelectedKeyboardProfile = layout.KeyboardProfile;
                SelectedNumPadStyle = layout.CurrentNumPadStyle;
                HasCopilotKey = layout.HasCopilotKey;
                IsIsoLayout = layout.IsIsoLayout;

                VisualKeys.Clear();
                Row0Keys.Clear(); Row1Keys.Clear(); Row2Keys.Clear(); Row3Keys.Clear(); Row4Keys.Clear(); Row5Keys.Clear();
                AlphaRow0Keys.Clear(); AlphaRow1Keys.Clear(); AlphaRow2Keys.Clear(); AlphaRow3Keys.Clear(); AlphaRow4Keys.Clear(); AlphaRow5Keys.Clear();
                NavRow0Keys.Clear(); NavRow1Keys.Clear(); NavRow2Keys.Clear(); NavRow3Keys.Clear(); NavRow4Keys.Clear(); NavRow5Keys.Clear();
                NumPadRow0Keys.Clear(); NumPadRow1Keys.Clear(); NumPadRow2Keys.Clear(); NumPadRow3Keys.Clear(); NumPadRow4Keys.Clear(); NumPadRow5Keys.Clear();

                foreach (var k in layout.Keys)
                {
                    VisualKeys.Add(k);

                    switch (k.Row)
                    {
                        case 0: Row0Keys.Add(k); break;
                        case 1: Row1Keys.Add(k); break;
                        case 2: Row2Keys.Add(k); break;
                        case 3: Row3Keys.Add(k); break;
                        case 4: Row4Keys.Add(k); break;
                        case 5: Row5Keys.Add(k); break;
                    }

                    if (k.PhysicalBlock == "Alpha" || k.PhysicalBlock == "Function")
                    {
                        switch (k.Row)
                        {
                            case 0: AlphaRow0Keys.Add(k); break;
                            case 1: AlphaRow1Keys.Add(k); break;
                            case 2: AlphaRow2Keys.Add(k); break;
                            case 3: AlphaRow3Keys.Add(k); break;
                            case 4: AlphaRow4Keys.Add(k); break;
                            case 5: AlphaRow5Keys.Add(k); break;
                        }
                    }
                    else if (k.PhysicalBlock == "Nav")
                    {
                        switch (k.Row)
                        {
                            case 0: NavRow0Keys.Add(k); break;
                            case 1: NavRow1Keys.Add(k); break;
                            case 2: NavRow2Keys.Add(k); break;
                            case 3: NavRow3Keys.Add(k); break;
                            case 4: NavRow4Keys.Add(k); break;
                            case 5: NavRow5Keys.Add(k); break;
                        }
                    }
                    else if (k.PhysicalBlock == "NumPad")
                    {
                        switch (k.Row)
                        {
                            case 0: NumPadRow0Keys.Add(k); break;
                            case 1: NumPadRow1Keys.Add(k); break;
                            case 2: NumPadRow2Keys.Add(k); break;
                            case 3: NumPadRow3Keys.Add(k); break;
                            case 4: NumPadRow4Keys.Add(k); break;
                            case 5: NumPadRow5Keys.Add(k); break;
                        }
                    }
                }

                MouseButtons.Clear();
                foreach (var b in layout.MouseButtons) MouseButtons.Add(b);

                TrackpadGestures.Clear();
                foreach (var g in layout.Gestures) TrackpadGestures.Add(g);

                DisabledKeyCount = layout.Keys.Count(k => !k.IsSpacer && k.State == HardwareControlState.Disabled);
                IsDeviceDisabled = DisabledKeyCount > 0 && DisabledKeyCount == layout.Keys.Count(k => !k.IsSpacer);
                StatusMessage = $"Loaded layout for {SelectedDevice?.Name ?? deviceId} ({VisualKeys.Count(k => !k.IsSpacer)} physical keys).";

                OnPropertyChanged(nameof(NavClusterVisibility));
                OnPropertyChanged(nameof(NumPadClusterVisibility));
                OnPropertyChanged(nameof(ClusterSpacing));
            });
        }
        catch (Exception ex)
        {
            RunOnUIThread(() =>
            {
                StatusMessage = $"Failed to load layout: {ex.Message}";
            });
        }
        finally
        {
            _layoutLock.Release();
        }
    }

    [RelayCommand]
    public async Task ToggleKeyAsync(string keyId)
    {
        if (SelectedDevice == null) return;

        var res = await _inputService.ToggleKeyDisabledAsync(SelectedDevice.Id, keyId);

        RunOnUIThread(() =>
        {
            StatusMessage = res.Message;

            var key = VisualKeys.FirstOrDefault(k => k.KeyId.Equals(keyId, StringComparison.OrdinalIgnoreCase));
            if (key != null)
            {
                key.State = key.State == HardwareControlState.Disabled
                    ? HardwareControlState.Active
                    : HardwareControlState.Disabled;
            }

            DisabledKeyCount = VisualKeys.Count(k => !k.IsSpacer && k.State == HardwareControlState.Disabled);
        });
    }

    [RelayCommand]
    public async Task ToggleMouseButtonAsync(string buttonId)
    {
        if (SelectedDevice == null) return;

        var res = await _inputService.ToggleMouseButtonDisabledAsync(SelectedDevice.Id, buttonId);

        RunOnUIThread(() =>
        {
            StatusMessage = res.Message;

            var btn = MouseButtons.FirstOrDefault(b => b.ButtonId.Equals(buttonId, StringComparison.OrdinalIgnoreCase));
            if (btn != null)
            {
                btn.State = btn.State == HardwareControlState.Disabled
                    ? HardwareControlState.Active
                    : HardwareControlState.Disabled;
            }
        });
    }

    [RelayCommand]
    public async Task ToggleGestureAsync(string gestureId)
    {
        if (SelectedDevice == null) return;

        var res = await _inputService.ToggleTrackpadGestureAsync(SelectedDevice.Id, gestureId);

        RunOnUIThread(() =>
        {
            StatusMessage = res.Message;

            var g = TrackpadGestures.FirstOrDefault(x => x.GestureId.Equals(gestureId, StringComparison.OrdinalIgnoreCase));
            if (g != null)
            {
                g.State = g.State == HardwareControlState.Disabled
                    ? HardwareControlState.Active
                    : HardwareControlState.Disabled;
            }
        });
    }

    [RelayCommand]
    public async Task ApplyPresetAsync(string presetName)
    {
        if (SelectedDevice == null) return;

        var res = await _inputService.ApplyPresetAsync(SelectedDevice.Id, presetName);
        RunOnUIThread(() => StatusMessage = res.Message);

        await LoadAdaptiveLayoutAsync(SelectedDevice.Id);
    }

    [RelayCommand]
    public async Task SaveProfileAsync()
    {
        if (SelectedDevice == null) return;

        var res = await _inputService.SaveCurrentProfileAsync(SelectedDevice.Id);
        RunOnUIThread(() =>
        {
            StatusMessage = $"✓ {res.Message}";
        });

        await _auditRepository.InsertAsync(new AuditEntry
        {
            ModuleId = "input_studio",
            ActionId = "save_profile",
            Target = SelectedDevice.Name,
            DetailsJson = "{}",
            RiskLevel = ActionRisk.Safe,
            Status = "Success"
        });
    }

    [RelayCommand]
    public async Task ToggleDeviceEnabledAsync()
    {
        if (SelectedDevice == null) return;

        if (IsDeviceDisabled)
        {
            // Restore all keys to active
            await _inputService.ApplyPresetAsync(SelectedDevice.Id, "resetall");
            StatusMessage = $"Re-enabled {SelectedDevice.Name}.";
        }
        else
        {
            // Block all keys on the device
            foreach (var k in VisualKeys.Where(k => !k.IsSpacer && k.State != HardwareControlState.Disabled))
            {
                await _inputService.ToggleKeyDisabledAsync(SelectedDevice.Id, k.KeyId);
            }
            StatusMessage = $"Locked entire device: {SelectedDevice.Name} (all input blocked).";
        }

        await LoadAdaptiveLayoutAsync(SelectedDevice.Id);
    }

    [RelayCommand]
    public async Task ToggleKeyProbeAsync()
    {
        if (SelectedDevice == null) return;

        if (IsProbingActive)
        {
            IsProbingActive = false;
            if (_currentDiscoverySession != null)
            {
                await _inputService.CompleteKeyDiscoveryAsync(SelectedDevice.Id, _currentDiscoverySession, SelectedKeyboardProfile, SelectedNumPadStyle);
                _currentDiscoverySession = null;
            }
            ProbeStatusText = $"Probe finished. Verified {ProbedKeyCount} keys on {SelectedDevice.Name}. Layout adapted to physical keyboard.";
            await LoadAdaptiveLayoutAsync(SelectedDevice.Id);
        }
        else
        {
            IsProbingActive = true;
            ProbedKeyCount = 0;
            _currentDiscoverySession = _inputService.StartKeyDiscovery(SelectedDevice.Id);
            ProbeStatusText = "LIVE PROBE ACTIVE: Strike physical keys on this hardware device to test detection...";
        }
    }

    [RelayCommand]
    public async Task ToggleNumPadAsync()
    {
        if (SelectedDevice == null) return;

        var newStyle = SelectedNumPadStyle switch
        {
            NumPadStyle.None => NumPadStyle.LaptopCondensed,
            NumPadStyle.LaptopCondensed => NumPadStyle.DesktopSeparated,
            _ => NumPadStyle.None
        };

        SelectedNumPadStyle = newStyle;
        await _inputService.SetKeyboardProfileAsync(SelectedDevice.Id, SelectedKeyboardProfile, newStyle);
        await LoadAdaptiveLayoutAsync(SelectedDevice.Id);
    }

    [RelayCommand]
    public async Task ToggleCopilotAsync()
    {
        if (SelectedDevice == null) return;

        HasCopilotKey = !HasCopilotKey;
        await _inputService.SetCopilotKeyAsync(SelectedDevice.Id, HasCopilotKey);
        await LoadAdaptiveLayoutAsync(SelectedDevice.Id);
    }

    [RelayCommand]
    public async Task ToggleIsoAsync()
    {
        if (SelectedDevice == null) return;

        IsIsoLayout = !IsIsoLayout;
        await _inputService.SetIsoLayoutAsync(SelectedDevice.Id, IsIsoLayout);
        await LoadAdaptiveLayoutAsync(SelectedDevice.Id);
    }

    [RelayCommand]
    public async Task SetKeyboardProfileAsync(string profileName)
    {
        if (SelectedDevice == null) return;

        if (Enum.TryParse<KeyboardLayoutProfile>(profileName, true, out var prof))
        {
            SelectedKeyboardProfile = prof;
            var numPad = prof == KeyboardLayoutProfile.FullLaptop96 ? NumPadStyle.LaptopCondensed :
                         (prof == KeyboardLayoutProfile.FullDesktop100 ? NumPadStyle.DesktopSeparated : NumPadStyle.None);
            SelectedNumPadStyle = numPad;

            await _inputService.SetKeyboardProfileAsync(SelectedDevice.Id, prof, numPad);
            await LoadAdaptiveLayoutAsync(SelectedDevice.Id);
        }
    }

    private void OnDeviceKeyActuated(string deviceId, string keyId)
    {
        RunOnUIThread(() =>
        {
            if (IsProbingActive)
            {
                ProbedKeyCount++;
                ProbeStatusText = $"Detected & Verified key: '{keyId}' ({ProbedKeyCount} keys probed)";
            }

            var key = VisualKeys.FirstOrDefault(k => k.KeyId.Equals(keyId, StringComparison.OrdinalIgnoreCase));
            if (key != null)
            {
                key.IsActuated = true;
                key.IsPhysicallyVerified = true;
                Task.Delay(140).ContinueWith(_ =>
                {
                    RunOnUIThread(() => key.IsActuated = false);
                });
            }

            var btn = MouseButtons.FirstOrDefault(b => b.ButtonId.Equals(keyId, StringComparison.OrdinalIgnoreCase));
            if (btn != null)
            {
                btn.IsActuated = true;
                Task.Delay(140).ContinueWith(_ =>
                {
                    RunOnUIThread(() => btn.IsActuated = false);
                });
            }
        });
    }

    [RelayCommand]
    public void RefreshDevices()
    {
        var list = _inputService.GetConnectedInputDevices();
        RunOnUIThread(() =>
        {
            Devices.Clear();
            foreach (var d in list) Devices.Add(d);
        });
    }

    [RelayCommand]
    public void RefreshRules()
    {
        var rules = _inputService.GetActiveRemapRules();
        var chords = _inputService.GetActiveChords();
        RunOnUIThread(() =>
        {
            RemapRules.Clear();
            foreach (var r in rules) RemapRules.Add(r);

            Chords.Clear();
            foreach (var c in chords) Chords.Add(c);
        });
    }

    [RelayCommand]
    public async Task AddRemapRuleAsync()
    {
        if (string.IsNullOrWhiteSpace(NewTriggerKey) || string.IsNullOrWhiteSpace(NewTargetAction))
        {
            StatusMessage = "Please specify both trigger key and target action.";
            return;
        }

        var rule = new RemapRuleItem
        {
            TriggerKey = NewTriggerKey.Trim(),
            TargetAction = NewTargetAction.Trim(),
            IsHoldModifier = NewIsHoldModifier,
            IsEnabled = true
        };

        var result = await _inputService.AddRemapRuleAsync(rule);
        StatusMessage = result.Message;
        if (!result.Success) return;

        NewTriggerKey = string.Empty;
        NewTargetAction = string.Empty;
        NewIsHoldModifier = false;

        RefreshRules();

        await _auditRepository.InsertAsync(new AuditEntry
        {
            ModuleId = "input_studio",
            ActionId = "add_remap",
            Target = rule.FormattedRule,
            DetailsJson = "{}",
            RiskLevel = ActionRisk.Safe,
            Status = "Success"
        });
    }

    [RelayCommand]
    public async Task RemoveRemapRuleAsync(RemapRuleItem rule)
    {
        if (rule == null) return;

        var result = await _inputService.RemoveRemapRuleAsync(rule.Id);
        StatusMessage = result.Message;
        RefreshRules();
    }

    public async Task SetRuleEnabledAsync(string id, bool isEnabled) =>
        StatusMessage = (await _inputService.SetRuleEnabledAsync(id, isEnabled)).Message;

    [RelayCommand]
    public async Task AddChordAsync()
    {
        if (string.IsNullOrWhiteSpace(NewChordKey1) || string.IsNullOrWhiteSpace(NewChordKey2) || string.IsNullOrWhiteSpace(NewChordAction))
        {
            StatusMessage = "Please specify Key 1, Key 2, and the resulting action.";
            return;
        }

        var chord = new KeyChordItem
        {
            Key1 = NewChordKey1.Trim(),
            Key2 = NewChordKey2.Trim(),
            ActionDescription = NewChordAction.Trim(),
            MaxDelayMs = 45,
            IsEnabled = true
        };

        var result = await _inputService.AddChordAsync(chord);
        StatusMessage = result.Message;
        if (!result.Success) return;

        NewChordKey1 = string.Empty;
        NewChordKey2 = string.Empty;
        NewChordAction = string.Empty;

        RefreshRules();

        await _auditRepository.InsertAsync(new AuditEntry
        {
            ModuleId = "input_studio",
            ActionId = "add_chord",
            Target = chord.FormattedChord,
            DetailsJson = "{}",
            RiskLevel = ActionRisk.Safe,
            Status = "Success"
        });
    }

    [RelayCommand]
    public async Task RemoveChordAsync(KeyChordItem chord)
    {
        if (chord == null) return;

        var result = await _inputService.RemoveChordAsync(chord.Id);
        StatusMessage = result.Message;
        RefreshRules();
    }

    [RelayCommand]
    public async Task ApplyMouseSettingsAsync()
    {
        MouseSettings.VerticalScrollLines = VerticalScrollLines;
        MouseSettings.PointerSensitivity = PointerSensitivity;

        var result = await _inputService.ApplyMouseSettingsAsync(MouseSettings);
        StatusMessage = result.Message;
    }
}
