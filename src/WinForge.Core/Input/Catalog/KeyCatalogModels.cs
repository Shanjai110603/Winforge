using System.ComponentModel;
using System.Runtime.CompilerServices;
using WinForge.Common.Models;

namespace WinForge.Core.Input.Catalog;

public enum KeyCategory
{
    Alphanumeric,
    Modifiers,
    Function,
    Navigation,
    SystemControl,
    NumberPad,
    MediaConsumer,
    ApplicationLaunch,
    RegionalOem,
    GamingMacro
}

public enum HardwareControlState
{
    Active,     // Normal physical pass-through
    Disabled,   // Intercepted and blocked at kernel hook layer (0ms latency)
    Customized  // Rebound to custom action/macro
}

public enum KeyboardLayoutProfile
{
    FullLaptop96,       // Full keyboard on 15.6"+ laptops with integrated NumPad flush
    FullDesktop100,     // Full 104/108 desktop keyboard with separated NumPad
    CompactLaptop75,    // Compact laptop keyboard without NumPad
    Tenkeyless87,       // Desktop TKL without NumPad
    Minimal60,          // 60%/65% ultra-compact
    AppleMagic          // Mac keyboard layout
}

public enum NumPadStyle
{
    None,               // NumPad hidden
    LaptopCondensed,    // Flush against Enter/Arrows without 1U gap (96% / 1800)
    DesktopSeparated    // Full 1U separation gap
}

public enum MouseLayoutProfile
{
    Standard3Button,
    Ergonomic5Button,
    Gaming8Button,
    MmoGrid12Button
}

public record CatalogKeyDefinition
{
    public string KeyId { get; init; } = string.Empty;       // e.g. "VK_CAPITAL", "VK_NUMPAD0"
    public uint VirtualKey { get; init; }                     // e.g. 0x14
    public ushort PrimaryScanCode { get; init; }              // e.g. 0x003A
    public bool IsExtendedKey { get; init; }                  // true for E0 extended keys
    public string DisplayLabel { get; init; } = string.Empty; // e.g. "Caps Lock", "Num 0"
    public string SecondaryLabel { get; init; } = string.Empty;// e.g. "~", "Ins"
    public KeyCategory Category { get; init; }
    public double DefaultWidthUnits { get; init; } = 1.0;     // 1.0 = standard 1U, 1.25U, 1.5U, 1.75U, 2.0U, 2.25U, 6.25U
    public int DefaultRow { get; init; }
    public int DefaultColumn { get; init; }
    public string PhysicalBlock { get; init; } = "Alpha";     // "Alpha", "Function", "Nav", "NumPad", "Media", "Macro"
}

public class VisualKeyModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public string KeyId { get; init; } = string.Empty;
    public uint VirtualKey { get; init; }
    public ushort ScanCode { get; init; }
    public bool IsExtendedKey { get; init; }
    public string DisplayLabel { get; set; } = string.Empty;
    public string SecondaryLabel { get; set; } = string.Empty;
    public int Row { get; set; }
    public int Column { get; set; }
    public double WidthUnits { get; set; } = 1.0;
    public string PhysicalBlock { get; set; } = "Alpha";

    private HardwareControlState _state = HardwareControlState.Active;
    public HardwareControlState State
    {
        get => _state;
        set
        {
            if (_state != value)
            {
                _state = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusBadge));
                OnPropertyChanged(nameof(StateColor));
                OnPropertyChanged(nameof(BorderColor));
                OnPropertyChanged(nameof(IsDisabled));
            }
        }
    }

    public string? CustomAction { get; set; }

    private bool _isPhysicallyVerified = true;
    public bool IsPhysicallyVerified
    {
        get => _isPhysicallyVerified;
        set
        {
            if (_isPhysicallyVerified != value)
            {
                _isPhysicallyVerified = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(OpacityValue));
            }
        }
    }

    private bool _isActuated;
    public bool IsActuated
    {
        get => _isActuated;
        set
        {
            if (_isActuated != value)
            {
                _isActuated = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StateColor));
                OnPropertyChanged(nameof(BorderColor));
            }
        }
    }

    public bool IsSpacer { get; set; }
    public double OpacityValue => IsSpacer ? 0.0 : (IsPhysicallyVerified ? 1.0 : 0.45);
    public bool IsInteractive => !IsSpacer;

    public double KeyWidthPixels => IsSpacer ? Math.Max(2.0, WidthUnits * 42.0) : Math.Max(38.0, WidthUnits * 42.0);

    public string StateColor => State switch
    {
        HardwareControlState.Disabled => "#52161D",
        HardwareControlState.Customized => "#341748",
        _ => IsActuated ? "#00695C" : (PhysicalBlock == "Alpha" ? "#22252C" : "#1A1D23")
    };

    public string BorderColor => State switch
    {
        HardwareControlState.Disabled => "#FF4D4F",
        HardwareControlState.Customized => "#BA68C8",
        _ => IsActuated ? "#00E5FF" : "#363C47"
    };

    public string TextColor => State switch
    {
        HardwareControlState.Disabled => "#FFA39E",
        HardwareControlState.Customized => "#E1BEE7",
        _ => IsActuated ? "#E0F7FA" : "#FFFFFF"
    };

    public string StatusBadge => State switch
    {
        HardwareControlState.Disabled => "🔒",
        HardwareControlState.Customized => "✨",
        _ => ""
    };

    public string TooltipText => IsSpacer ? "" : $"{DisplayLabel} ({KeyId}) | State: {State}\nClick to toggle Disable/Active";

    public bool IsDisabled => State == HardwareControlState.Disabled;
}

public class VisualMouseButtonModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public string ButtonId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;

    private HardwareControlState _state = HardwareControlState.Active;
    public HardwareControlState State
    {
        get => _state;
        set
        {
            if (_state != value)
            {
                _state = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StateColor));
                OnPropertyChanged(nameof(BorderColor));
                OnPropertyChanged(nameof(IsDisabled));
            }
        }
    }

    public string? CustomAction { get; set; }

    private bool _isActuated;
    public bool IsActuated
    {
        get => _isActuated;
        set
        {
            if (_isActuated != value)
            {
                _isActuated = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BorderColor));
            }
        }
    }

    public string StateColor => State == HardwareControlState.Disabled ? "#52161D" : (IsActuated ? "#00695C" : "#22252C");
    public string BorderColor => State == HardwareControlState.Disabled ? "#FF4D4F" : (IsActuated ? "#00E5FF" : "#363C47");
    public string TextColor => State == HardwareControlState.Disabled ? "#FFA39E" : "#FFFFFF";
    public string StatusText => State == HardwareControlState.Disabled ? "Disabled (Blocked) 🔒" : "Active (Pass-Through) 🟢";
    public bool IsDisabled => State == HardwareControlState.Disabled;
}

public class VisualTrackpadGestureModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public string GestureId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string GestureDescription { get; init; } = string.Empty;
    public string Glyph { get; init; } = string.Empty;

    private HardwareControlState _state = HardwareControlState.Active;
    public HardwareControlState State
    {
        get => _state;
        set
        {
            if (_state != value)
            {
                _state = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StateColor));
                OnPropertyChanged(nameof(BorderColor));
                OnPropertyChanged(nameof(TextColor));
                OnPropertyChanged(nameof(IsDisabled));
            }
        }
    }

    public string StateColor => State == HardwareControlState.Disabled ? "#52161D" : "#22252C";
    public string BorderColor => State == HardwareControlState.Disabled ? "#FF4D4F" : "#363C47";
    public string TextColor => State == HardwareControlState.Disabled ? "#FFA39E" : "#FFFFFF";
    public string StatusText => State == HardwareControlState.Disabled ? "Disabled 🔒" : "Enabled 🟢";
    public bool IsDisabled => State == HardwareControlState.Disabled;
}

public class AdaptiveDeviceLayout
{
    public InputDeviceItem Device { get; init; } = null!;
    public KeyboardLayoutProfile KeyboardProfile { get; set; } = KeyboardLayoutProfile.FullLaptop96;
    public NumPadStyle CurrentNumPadStyle { get; set; } = NumPadStyle.LaptopCondensed;
    public MouseLayoutProfile MouseProfile { get; set; } = MouseLayoutProfile.Ergonomic5Button;
    public bool HasCopilotKey { get; set; }
    public bool IsIsoLayout { get; set; }
    public List<VisualKeyModel> Keys { get; set; } = new();
    public List<VisualMouseButtonModel> MouseButtons { get; set; } = new();
    public List<VisualTrackpadGestureModel> Gestures { get; set; } = new();
}

public class DeviceCalibratedProfile
{
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public KeyboardLayoutProfile PreferredKeyboardProfile { get; set; } = KeyboardLayoutProfile.FullLaptop96;
    public NumPadStyle PreferredNumPadStyle { get; set; } = NumPadStyle.LaptopCondensed;
    public MouseLayoutProfile PreferredMouseProfile { get; set; } = MouseLayoutProfile.Ergonomic5Button;
    public bool HasCopilotKey { get; set; }
    public bool IsIsoLayout { get; set; }
    public HashSet<string> VerifiedKeyIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> DisabledKeyIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> DisabledMouseButtons { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> DisabledGestures { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CustomKeyActions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTime LastCalibratedUtc { get; set; } = DateTime.UtcNow;
}
