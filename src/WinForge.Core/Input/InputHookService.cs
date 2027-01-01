using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using WinForge.Common.Models;
using WinForge.Core.Input.Catalog;

namespace WinForge.Core.Input;

public interface IInputHookService
{
    IReadOnlyList<InputDeviceItem> GetConnectedInputDevices();
    IReadOnlyList<RemapRuleItem> GetActiveRemapRules();
    IReadOnlyList<KeyChordItem> GetActiveChords();
    MouseEnhancementSettings GetMouseSettings();
    Task<ActionResult> AddRemapRuleAsync(RemapRuleItem rule);
    Task<ActionResult> RemoveRemapRuleAsync(string ruleId);
    Task<ActionResult> AddChordAsync(KeyChordItem chord);
    Task<ActionResult> RemoveChordAsync(string chordId);
    Task<ActionResult> ApplyMouseSettingsAsync(MouseEnhancementSettings settings);

    /// <summary>Turns a remap rule or a chord on or off.</summary>
    Task<ActionResult> SetRuleEnabledAsync(string id, bool isEnabled);

    // Adaptive Visualizer & Universal Key Catalog methods
    Task<AdaptiveDeviceLayout> GetAdaptiveLayoutAsync(string deviceId);
    Task<ActionResult> ToggleKeyDisabledAsync(string deviceId, string keyId);
    Task<ActionResult> ToggleMouseButtonDisabledAsync(string deviceId, string buttonId);
    Task<ActionResult> ToggleTrackpadGestureAsync(string deviceId, string gestureId);
    Task<ActionResult> ToggleGestureDisabledAsync(string deviceId, string gestureId);
    Task<ActionResult> ApplyPresetAsync(string deviceId, string presetName);
    Task<ActionResult> SetKeyboardProfileAsync(string deviceId, KeyboardLayoutProfile profile, NumPadStyle numPadStyle);
    Task<ActionResult> SetCopilotKeyAsync(string deviceId, bool hasCopilot);
    Task<ActionResult> SetIsoLayoutAsync(string deviceId, bool isIso);
    Task<ActionResult> SaveCurrentProfileAsync(string deviceId);
    KeyDiscoverySession StartKeyDiscovery(string deviceId);
    Task<ActionResult> CompleteKeyDiscoveryAsync(string deviceId, KeyDiscoverySession session, KeyboardLayoutProfile profile, NumPadStyle numPadStyle);

    event Action<string, string>? DeviceKeyActuated;
}

public class InputHookService : IInputHookService, IDisposable
{
    #region Win32 P/Invoke & Structures

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICELIST
    {
        public IntPtr hDevice;
        public uint dwType; // 0 = RIM_TYPEMOUSE, 1 = RIM_TYPEKEYBOARD, 2 = RIM_TYPEHID
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct RID_DEVICE_INFO
    {
        [FieldOffset(0)] public uint cbSize;
        [FieldOffset(4)] public uint dwType;
        [FieldOffset(8)] public RID_DEVICE_INFO_MOUSE mouse;
        [FieldOffset(8)] public RID_DEVICE_INFO_KEYBOARD keyboard;
        [FieldOffset(8)] public RID_DEVICE_INFO_HID hid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RID_DEVICE_INFO_MOUSE
    {
        public uint dwId;
        public uint dwNumberOfButtons;
        public uint dwSampleRate;
        public int fHasHorizontalWheel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RID_DEVICE_INFO_KEYBOARD
    {
        public uint dwType;
        public uint dwSubType;
        public uint dwKeyboardMode;
        public uint dwNumberOfFunctionKeys;
        public uint dwNumberOfIndicators;
        public uint dwNumberOfKeysTotal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RID_DEVICE_INFO_HID
    {
        public uint dwVendorId;
        public uint dwProductId;
        public uint dwVersionNumber;
        public ushort usUsagePage;
        public ushort usUsage;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWKEYBOARD
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VKey;
        public uint Message;
        public uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWMOUSE
    {
        public ushort usFlags;
        public uint ulButtons;
        public ushort usButtonFlags;
        public ushort usButtonData;
        public uint ulRawButtons;
        public int lLastX;
        public int lLastY;
        public uint ulExtraInformation;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct RAWINPUT
    {
        [FieldOffset(0)] public RAWINPUTHEADER header;
        [FieldOffset(24)] public RAWKEYBOARD keyboard;
        [FieldOffset(24)] public RAWMOUSE mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public int ptX;
        public int ptY;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceList(
        [In, Out] RAWINPUTDEVICELIST[]? pRawInputDeviceList,
        ref uint puiNumDevices,
        uint cbSize);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetRawInputDeviceInfoW(
        IntPtr hDevice,
        uint uiCommand,
        IntPtr pData,
        ref uint pcbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(
        [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] RAWINPUTDEVICE[] pRawInputDevices,
        uint uiNumDevices,
        uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(
        IntPtr hRawInput,
        uint uiCommand,
        IntPtr pData,
        ref uint pcbSize,
        uint cbSizeHeader);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, Delegate lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] private static extern uint MapVirtualKey(uint key, uint kind);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern UIntPtr SetTimer(IntPtr window, UIntPtr id, uint milliseconds, IntPtr callback);
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr window, UIntPtr id);

    // A keyboard INPUT. Windows measures it by its largest variant, the mouse one.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public ushort vk;
        [FieldOffset(10)] public ushort scan;
        [FieldOffset(12)] public uint flags;
        [FieldOffset(16)] public uint time;
        [FieldOffset(24)] public IntPtr extraInfo;
    }

    /// <summary>Marks the keys WinForge presses itself, so it does not remap them again.</summary>
    private static readonly IntPtr SentByWinForge = new(0x57464B52);
    private const uint WM_TIMER = 0x0113;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYUP = 0x0105;

    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_XBUTTONDOWN = 0x020B;

    private const uint WM_INPUT = 0x00FF;
    private const uint WM_CLOSE = 0x0010;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint PM_REMOVE = 0x0001;
    private const IntPtr HWND_MESSAGE = -3;

    private const uint RIDI_DEVICENAME = 0x20000007;
    private const uint RIDI_DEVICEINFO = 0x2000000b;

    private const uint SPI_GETWHEELSCROLLLINES = 0x0068;
    private const uint SPI_SETWHEELSCROLLLINES = 0x0069;
    private const uint SPI_GETMOUSESPEED = 0x0070;
    private const uint SPI_SETMOUSESPEED = 0x0071;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDCHANGE = 0x02;

    private const uint RIM_TYPEMOUSE = 0;
    private const uint RIM_TYPEKEYBOARD = 1;
    private const uint RIM_TYPEHID = 2;

    #endregion

    private readonly IKeyCatalogStorage _storage;
    private readonly string? _rulesPath;
    private readonly KeyRemapper _remapper;
    private readonly object _rulesLock = new();
    private readonly List<RemapRuleItem> _rules = new();
    private readonly List<KeyChordItem> _chords = new();

    // Isolated per-device profiles and hardware mappings
    private readonly ConcurrentDictionary<IntPtr, string> _hDeviceToStableId = new();
    private readonly ConcurrentDictionary<string, IntPtr> _stableIdToHDevice = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DeviceCalibratedProfile> _deviceProfiles = new(StringComparer.OrdinalIgnoreCase);

    // Fast local hashsets for current active UI device preview
    private readonly HashSet<uint> _globallyDisabledVirtualKeys = new();
    private readonly HashSet<string> _globallyDisabledMouseButtons = new(StringComparer.OrdinalIgnoreCase);

    private string? _lastKeyboardDeviceId;
    private string? _lastMouseDeviceId;

    private static readonly ConcurrentDictionary<IntPtr, InputHookService> s_activeHwndServices = new();
    private static readonly ConcurrentDictionary<IntPtr, InputHookService> s_activeHookServices = new();
    private static readonly WndProcDelegate s_staticWndProcDelegate = StaticRawInputWndProc;
    private static readonly LowLevelKeyboardProc s_staticKeyboardProc = StaticHookCallbackKeyboard;
    private static readonly LowLevelMouseProc s_staticMouseProc = StaticHookCallbackMouse;
    private static bool s_classRegistered;
    private static readonly object s_classLock = new();

    private Thread? _hookThread;
    private IntPtr _rawInputHwnd = IntPtr.Zero;
    private IntPtr _keyboardHook = IntPtr.Zero;
    private IntPtr _mouseHook = IntPtr.Zero;
    private readonly ManualResetEventSlim _hookInitializedEvent = new(false);

    private KeyDiscoverySession? _activeDiscoverySession;
    private string _activeDeviceId = "KB_PRIMARY";

    public event Action<string, string>? DeviceKeyActuated;

    /// <param name="rulesPath">Where remaps and chords are kept. Without it they last until WinForge closes.</param>
    public InputHookService(IKeyCatalogStorage? storage = null, string? rulesPath = null)
    {
        _storage = storage ?? new KeyCatalogStorage();
        _rulesPath = rulesPath;
        _remapper = new KeyRemapper(SendKey, () => IsKeyDown(KeyCombination.Ctrl) || IsKeyDown(KeyCombination.Alt) || IsKeyDown(KeyCombination.Win) || IsKeyDown(0x5C));
        if (!LoadRules()) AddExampleRules();
        _remapper.SetRules(_rules, _chords);

        // Initialize connected devices and preload their profiles
        try
        {
            var devs = GetConnectedInputDevices();
            foreach (var d in devs)
            {
                var profile = _storage.GetProfile(d.Id, d.Name);
                _deviceProfiles[d.Id] = profile;
            }
        }
        catch { }

        StartHookThread();
    }

    // Examples only. They would change what every keyboard types, so the user turns them on.
    private void AddExampleRules()
    {
        _rules.Add(new RemapRuleItem
        {
            TriggerKey = "Caps Lock",
            TargetAction = "Escape (Tap) / Ctrl (Hold)",
            TargetCategory = "Remap",
            IsHoldModifier = true,
            IsEnabled = false
        });

        _chords.Add(new KeyChordItem
        {
            Key1 = "J",
            Key2 = "K",
            MaxDelayMs = 45,
            ActionDescription = "Send Escape Key (Vim Style)",
            IsEnabled = false
        });
    }

    private record SavedRules(List<RemapRuleItem> Remaps, List<KeyChordItem> Chords);

    private bool LoadRules()
    {
        if (_rulesPath == null || !File.Exists(_rulesPath)) return false;
        try
        {
            var saved = System.Text.Json.JsonSerializer.Deserialize<SavedRules>(File.ReadAllText(_rulesPath));
            if (saved?.Remaps == null || saved.Chords == null) return false;
            _rules.AddRange(saved.Remaps);
            _chords.AddRange(saved.Chords);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    // Call inside the lock. Returns null, or why the rules will be gone after a restart.
    private string? ApplyRules()
    {
        _remapper.SetRules(_rules, _chords);
        if (_rulesPath == null) return null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_rulesPath)!);
            File.WriteAllText(_rulesPath, System.Text.Json.JsonSerializer.Serialize(new SavedRules(_rules, _chords)));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $" It could not be saved: {ex.Message}";
        }
    }

    private static bool IsKeyDown(uint key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;

    private void SendKey(uint key, bool isDown)
    {
        const uint extended = 1, release = 2;
        var isExtended = key is (>= 0x21 and <= 0x28) or 0x2C or 0x2D or 0x2E or 0x5B or 0x5C or 0x5D or 0x6F or 0x90 or 0xA3 or 0xA5 or (>= 0xA6 and <= 0xB7);
        var input = new INPUT
        {
            type = 1,
            vk = (ushort)key,
            scan = (ushort)MapVirtualKey(key, 0),
            flags = (isExtended ? extended : 0) | (isDown ? 0 : release),
            extraInfo = SentByWinForge
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    #region Hook & Raw Input Background Thread

    private void StartHookThread()
    {
        _hookThread = new Thread(HookThreadProc)
        {
            IsBackground = true,
            Name = "WinForgeInputInterceptionThread"
        };
        _hookThread.SetApartmentState(ApartmentState.STA);
        _hookThread.Start();

        _hookInitializedEvent.Wait(TimeSpan.FromSeconds(3));
    }

    private static IntPtr StaticRawInputWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (s_activeHwndServices.TryGetValue(hWnd, out var service))
        {
            return service.RawInputWndProc(hWnd, msg, wParam, lParam);
        }
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private static IntPtr StaticHookCallbackKeyboard(int nCode, IntPtr wParam, IntPtr lParam)
    {
        foreach (var svc in s_activeHookServices.Values.Distinct()) // Each one is listed for its keyboard and its mouse hook
        {
            var res = svc.HookCallbackKeyboard(nCode, wParam, lParam);
            if (res != IntPtr.Zero) return res;
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private static IntPtr StaticHookCallbackMouse(int nCode, IntPtr wParam, IntPtr lParam)
    {
        foreach (var svc in s_activeHookServices.Values.Distinct()) // Each one is listed for its keyboard and its mouse hook
        {
            var res = svc.HookCallbackMouse(nCode, wParam, lParam);
            if (res != IntPtr.Zero) return res;
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private void HookThreadProc()
    {
        try
        {
            lock (s_classLock)
            {
                if (!s_classRegistered)
                {
                    var wndClass = new WNDCLASSEX
                    {
                        cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                        lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_staticWndProcDelegate),
                        hInstance = GetModuleHandle(null),
                        lpszClassName = "WinForgeRawInputSinkClass"
                    };
                    RegisterClassEx(ref wndClass);
                    s_classRegistered = true;
                }
            }

            _rawInputHwnd = CreateWindowEx(
                0, "WinForgeRawInputSinkClass", "WinForgeSink",
                0, 0, 0, 0, 0,
                HWND_MESSAGE, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);

            if (_rawInputHwnd != IntPtr.Zero)
            {
                s_activeHwndServices[_rawInputHwnd] = this;
            }

            // Register raw input devices with RIDEV_INPUTSINK to monitor physical devices
            var rids = new RAWINPUTDEVICE[2];
            rids[0].usUsagePage = 0x01; // Generic Desktop Controls
            rids[0].usUsage = 0x06;     // Keyboard
            rids[0].dwFlags = RIDEV_INPUTSINK;
            rids[0].hwndTarget = _rawInputHwnd;

            rids[1].usUsagePage = 0x01; // Generic Desktop Controls
            rids[1].usUsage = 0x02;     // Mouse
            rids[1].dwFlags = RIDEV_INPUTSINK;
            rids[1].hwndTarget = _rawInputHwnd;

            RegisterRawInputDevices(rids, (uint)rids.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());

            using var process = Process.GetCurrentProcess();
            using var module = process.MainModule;
            var hModule = GetModuleHandle(module?.ModuleName);

            _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, s_staticKeyboardProc, hModule, 0);
            if (_keyboardHook != IntPtr.Zero)
            {
                s_activeHookServices[_keyboardHook] = this;
            }

            _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, s_staticMouseProc, hModule, 0);
            if (_mouseHook != IntPtr.Zero)
            {
                s_activeHookServices[_mouseHook] = this;
            }
        }
        catch { }
        finally
        {
            _hookInitializedEvent.Set();
        }

        // Dedicated message pump
        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WM_CLOSE) break;
            if (msg.message == WM_TIMER && msg.hwnd == IntPtr.Zero)
            {
                KillTimer(IntPtr.Zero, (UIntPtr)(nuint)(nint)msg.wParam);
                _remapper.CheckWaiting(Environment.TickCount64);
                continue;
            }
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
        _remapper.ReleaseAll();

        if (_keyboardHook != IntPtr.Zero)
        {
            s_activeHookServices.TryRemove(_keyboardHook, out _);
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        if (_mouseHook != IntPtr.Zero)
        {
            s_activeHookServices.TryRemove(_mouseHook, out _);
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        if (_rawInputHwnd != IntPtr.Zero)
        {
            s_activeHwndServices.TryRemove(_rawInputHwnd, out _);
            DestroyWindow(_rawInputHwnd);
            _rawInputHwnd = IntPtr.Zero;
        }
    }

    private IntPtr RawInputWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_INPUT)
        {
            ProcessRawInputHandle(lParam);
        }
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private string? ProcessRawInputHandle(IntPtr hRawInput)
    {
        try
        {
            uint size = 0;
            uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
            if (GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize) != unchecked((uint)-1) && size > 0)
            {
                var pData = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (GetRawInputData(hRawInput, RID_INPUT, pData, ref size, headerSize) == size)
                    {
                        var raw = Marshal.PtrToStructure<RAWINPUT>(pData);
                        var hDev = raw.header.hDevice;

                        if (_hDeviceToStableId.TryGetValue(hDev, out var stableId))
                        {
                            if (raw.header.dwType == RIM_TYPEKEYBOARD)
                            {
                                _lastKeyboardDeviceId = stableId;
                            }
                            else if (raw.header.dwType == RIM_TYPEMOUSE)
                            {
                                _lastMouseDeviceId = stableId;
                            }
                            return stableId;
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(pData);
                }
            }
        }
        catch { }

        return null;
    }

    #endregion

    #region Hook Callbacks with Device Discrimination

    private IntPtr HookCallbackKeyboard(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return IntPtr.Zero;
        var pressed = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
        if (pressed.dwExtraInfo == SentByWinForge) return IntPtr.Zero;
        if (FilterKeyDown(nCode, wParam, lParam) != IntPtr.Zero) return (IntPtr)1;

        var isDown = wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN;
        if (!isDown && wParam != (IntPtr)WM_KEYUP && wParam != (IntPtr)WM_SYSKEYUP) return IntPtr.Zero;

        var now = Environment.TickCount64;
        var isHandled = _remapper.Handle(pressed.vkCode, isDown, now);
        if (isDown && _remapper.WaitingUntil is { } until) SetTimer(IntPtr.Zero, UIntPtr.Zero, (uint)Math.Max(10, until - now), IntPtr.Zero);
        return isHandled ? (IntPtr)1 : IntPtr.Zero;
    }

    private IntPtr FilterKeyDown(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
        {
            var kbd = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            uint vk = kbd.vkCode;
            ushort scan = (ushort)kbd.scanCode;
            bool isExtended = (kbd.flags & 1) != 0;

            // Drain pending Raw Input message to get the exact physical source keyboard
            string? sourceDevId = null;
            for (int i = 0; i < 15; i++)
            {
                if (PeekMessage(out MSG rawMsg, IntPtr.Zero, WM_INPUT, WM_INPUT, PM_REMOVE))
                {
                    sourceDevId = ProcessRawInputHandle(rawMsg.lParam);
                    if (!string.IsNullOrEmpty(sourceDevId)) break;
                }
                else if (_rawInputHwnd != IntPtr.Zero && PeekMessage(out MSG rawHwndMsg, _rawInputHwnd, WM_INPUT, WM_INPUT, PM_REMOVE))
                {
                    sourceDevId = ProcessRawInputHandle(rawHwndMsg.lParam);
                    if (!string.IsNullOrEmpty(sourceDevId)) break;
                }
                else
                {
                    Thread.SpinWait(20);
                }
            }

            sourceDevId ??= _lastKeyboardDeviceId ?? _activeDeviceId;

            var catalogKey = UniversalKeyCatalog.GetByVirtualKey(vk);
            string keyId = catalogKey?.KeyId ?? $"VK_{vk}";

            // Live actuation event for UI glow on this specific device
            DeviceKeyActuated?.Invoke(sourceDevId, keyId);

            // Active calibration discovery probe
            if (_activeDiscoverySession != null && _activeDiscoverySession.IsActive)
            {
                _activeDiscoverySession.ProcessKeyInput(vk, scan, isExtended);
            }

            // PER-DEVICE ISOLATION: Check if key is disabled ONLY for this specific physical device
            if (!string.IsNullOrWhiteSpace(sourceDevId) && _deviceProfiles.TryGetValue(sourceDevId, out var profile))
            {
                if (profile.DisabledKeyIds.Contains(keyId))
                {
                    return (IntPtr)1; // Drop key event immediately (0ms) on this device!
                }
            }
            else if (!string.IsNullOrWhiteSpace(_activeDeviceId) && _deviceProfiles.TryGetValue(_activeDeviceId, out var activeProf))
            {
                if (activeProf.DisabledKeyIds.Contains(keyId))
                {
                    return (IntPtr)1; // Drop key event if locked on the active monitored device!
                }
            }
            else if (_globallyDisabledVirtualKeys.Contains(vk))
            {
                // Safety fallback for single device or test setups
                if (string.Equals(_activeDeviceId, sourceDevId, StringComparison.OrdinalIgnoreCase))
                {
                    return (IntPtr)1;
                }
            }
        }

        return IntPtr.Zero; // The caller passes it on
    }

    private IntPtr HookCallbackMouse(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = (int)wParam;
            string? buttonId = null;

            if (msg == WM_LBUTTONDOWN) buttonId = "Left";
            else if (msg == WM_RBUTTONDOWN) buttonId = "Right";
            else if (msg == WM_MBUTTONDOWN) buttonId = "Middle";
            else if (msg == WM_XBUTTONDOWN)
            {
                var ms = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                int hiword = (int)((ms.mouseData >> 16) & 0xFFFF);
                buttonId = hiword == 1 ? "Thumb1" : "Thumb2";
            }

            if (buttonId != null)
            {
                string? sourceDevId = null;
                for (int i = 0; i < 15; i++)
                {
                    if (PeekMessage(out MSG rawMsg, IntPtr.Zero, WM_INPUT, WM_INPUT, PM_REMOVE))
                    {
                        sourceDevId = ProcessRawInputHandle(rawMsg.lParam);
                        if (!string.IsNullOrEmpty(sourceDevId)) break;
                    }
                    else if (_rawInputHwnd != IntPtr.Zero && PeekMessage(out MSG rawHwndMsg, _rawInputHwnd, WM_INPUT, WM_INPUT, PM_REMOVE))
                    {
                        sourceDevId = ProcessRawInputHandle(rawHwndMsg.lParam);
                        if (!string.IsNullOrEmpty(sourceDevId)) break;
                    }
                    else
                    {
                        Thread.SpinWait(20);
                    }
                }

                sourceDevId ??= _lastMouseDeviceId ?? _activeDeviceId;

                DeviceKeyActuated?.Invoke(sourceDevId, buttonId);
                if (buttonId == "Left") return IntPtr.Zero; // Never blocked, or nobody could click it back on

                // PER-DEVICE ISOLATION: Check if button is disabled ONLY for this physical mouse/trackpad
                if (!string.IsNullOrWhiteSpace(sourceDevId) && _deviceProfiles.TryGetValue(sourceDevId, out var mProfile))
                {
                    if (mProfile.DisabledMouseButtons.Contains(buttonId))
                    {
                        return (IntPtr)1; // Drop mouse click ONLY for this device!
                    }
                }
                else if (!string.IsNullOrWhiteSpace(_activeDeviceId) && _deviceProfiles.TryGetValue(_activeDeviceId, out var activeProf))
                {
                    if (activeProf.DisabledMouseButtons.Contains(buttonId))
                    {
                        return (IntPtr)1;
                    }
                }
                else if (_globallyDisabledMouseButtons.Contains(buttonId))
                {
                    if (string.Equals(_activeDeviceId, sourceDevId, StringComparison.OrdinalIgnoreCase))
                    {
                        return (IntPtr)1;
                    }
                }
            }
        }

        return IntPtr.Zero; // The caller passes it on
    }

    #endregion

    #region Device Enumeration & Stable ID Generation

    public static string GenerateStableDeviceId(string devicePath, InputDeviceType type, int index)
    {
        string prefix = type switch
        {
            InputDeviceType.Keyboard => "KB",
            InputDeviceType.Mouse => "MS",
            InputDeviceType.Trackpad => "TP",
            _ => "DEV"
        };

        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return $"{prefix}_DEVICE_{index}";
        }

        string clean = devicePath.Replace(@"\\?\", "").Replace(@"\\.\", "");
        var upper = clean.ToUpperInvariant();

        using var sha = SHA256.Create();
        var hash = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(upper)))[..10];

        string tag = "DEVICE";
        if (upper.Contains("ACPI"))
        {
            var m = Regex.Match(upper, @"ACPI[#\\]([A-Z0-9_]+)");
            tag = m.Success ? $"ACPI_{m.Groups[1].Value}" : "ACPI_INTERNAL";
        }
        else if (upper.Contains("VID_"))
        {
            var m = Regex.Match(upper, @"VID_([A-Z0-9]+)&PID_([A-Z0-9]+)");
            tag = m.Success ? $"VID_{m.Groups[1].Value}_PID_{m.Groups[2].Value}" : "HID_DEVICE";
        }
        else if (upper.Contains("TOUCHPAD") || upper.Contains("SYNAPTICS") || upper.Contains("ELAN") || upper.Contains("DELL"))
        {
            tag = "PRECISION_PAD";
        }

        return $"{prefix}_{tag}_{hash}";
    }

    public IReadOnlyList<InputDeviceItem> GetConnectedInputDevices()
    {
        var devices = new List<InputDeviceItem>();
        uint deviceCount = 0;
        uint structSize = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();

        if (GetRawInputDeviceList(null, ref deviceCount, structSize) != 0 || deviceCount == 0)
        {
            devices.Add(new InputDeviceItem { Id = "KB_PRIMARY", Name = "Standard PS/2 / USB Keyboard", DeviceType = InputDeviceType.Keyboard, IsPrimary = true });
            devices.Add(new InputDeviceItem { Id = "MS_PRIMARY", Name = "HID-compliant Optical Mouse", DeviceType = InputDeviceType.Mouse, IsPrimary = true });
            devices.Add(new InputDeviceItem { Id = "TP_PRIMARY", Name = "Windows Precision Touchpad", DeviceType = InputDeviceType.Trackpad, IsPrimary = false });
            return devices;
        }

        var deviceList = new RAWINPUTDEVICELIST[deviceCount];
        GetRawInputDeviceList(deviceList, ref deviceCount, structSize);

        int kbCount = 1;
        int mouseCount = 1;
        int tpCount = 1;

        foreach (var dev in deviceList)
        {
            if (dev.dwType == RIM_TYPEKEYBOARD)
            {
                var (devName, devMfr, devPath) = GetDeviceDetails(dev.hDevice, dev.dwType, kbCount);
                string stableId = GenerateStableDeviceId(devPath, InputDeviceType.Keyboard, kbCount);
                _hDeviceToStableId[dev.hDevice] = stableId;
                _stableIdToHDevice[stableId] = dev.hDevice;

                uint totalKeys = 0;
                try
                {
                    uint infoSize = (uint)Marshal.SizeOf<RID_DEVICE_INFO>();
                    var pInfo = Marshal.AllocHGlobal((int)infoSize);
                    try
                    {
                        Marshal.WriteInt32(pInfo, 0, (int)infoSize);
                        if (GetRawInputDeviceInfoW(dev.hDevice, RIDI_DEVICEINFO, pInfo, ref infoSize) != unchecked((uint)-1))
                        {
                            var info = Marshal.PtrToStructure<RID_DEVICE_INFO>(pInfo);
                            totalKeys = info.keyboard.dwNumberOfKeysTotal;
                        }
                    }
                    finally { Marshal.FreeHGlobal(pInfo); }
                }
                catch { }

                devices.Add(new InputDeviceItem
                {
                    Id = stableId,
                    Name = devName,
                    Manufacturer = devMfr,
                    DeviceType = InputDeviceType.Keyboard,
                    IsPrimary = kbCount == 1,
                    TotalReportedKeys = totalKeys
                });
                kbCount++;
            }
            else if (dev.dwType == RIM_TYPEMOUSE)
            {
                var (devName, devMfr, devPath) = GetDeviceDetails(dev.hDevice, dev.dwType, mouseCount);
                string stableId = GenerateStableDeviceId(devPath, InputDeviceType.Mouse, mouseCount);
                _hDeviceToStableId[dev.hDevice] = stableId;
                _stableIdToHDevice[stableId] = dev.hDevice;

                uint totalButtons = 0;
                bool hasWheel = false;
                try
                {
                    uint infoSize = (uint)Marshal.SizeOf<RID_DEVICE_INFO>();
                    var pInfo = Marshal.AllocHGlobal((int)infoSize);
                    try
                    {
                        Marshal.WriteInt32(pInfo, 0, (int)infoSize);
                        if (GetRawInputDeviceInfoW(dev.hDevice, RIDI_DEVICEINFO, pInfo, ref infoSize) != unchecked((uint)-1))
                        {
                            var info = Marshal.PtrToStructure<RID_DEVICE_INFO>(pInfo);
                            totalButtons = info.mouse.dwNumberOfButtons;
                            hasWheel = info.mouse.fHasHorizontalWheel != 0;
                        }
                    }
                    finally { Marshal.FreeHGlobal(pInfo); }
                }
                catch { }

                devices.Add(new InputDeviceItem
                {
                    Id = stableId,
                    Name = devName,
                    Manufacturer = devMfr,
                    DeviceType = InputDeviceType.Mouse,
                    IsPrimary = mouseCount == 1,
                    TotalReportedButtons = totalButtons,
                    HasHorizontalWheel = hasWheel
                });
                mouseCount++;
            }
            else if (dev.dwType == RIM_TYPEHID)
            {
                var (devName, devMfr, isTrackpad, devPath) = GetHidDetails(dev.hDevice, tpCount);
                if (isTrackpad)
                {
                    string stableId = GenerateStableDeviceId(devPath, InputDeviceType.Trackpad, tpCount);
                    _hDeviceToStableId[dev.hDevice] = stableId;
                    _stableIdToHDevice[stableId] = dev.hDevice;

                    devices.Add(new InputDeviceItem
                    {
                        Id = stableId,
                        Name = devName,
                        Manufacturer = devMfr,
                        DeviceType = InputDeviceType.Trackpad,
                        IsPrimary = tpCount == 1
                    });
                    tpCount++;
                }
            }
        }

        // Ensure at least one trackpad entry exists if a laptop/precision pad exists
        if (devices.All(d => d.DeviceType != InputDeviceType.Trackpad))
        {
            devices.Add(new InputDeviceItem { Id = "TP_PRIMARY", Name = "Precision Touchpad Clickpad", Manufacturer = "Built-in Hardware (ACPI)", DeviceType = InputDeviceType.Trackpad, IsPrimary = true });
        }

        return devices;
    }

    private static (string name, string manufacturer, string path) GetDeviceDetails(IntPtr hDevice, uint type, int index)
    {
        try
        {
            uint size = 0;
            GetRawInputDeviceInfoW(hDevice, RIDI_DEVICENAME, IntPtr.Zero, ref size);
            if (size > 0)
            {
                var buffer = Marshal.AllocHGlobal((int)(size * sizeof(char)));
                try
                {
                    if (GetRawInputDeviceInfoW(hDevice, RIDI_DEVICENAME, buffer, ref size) > 0)
                    {
                        var devicePath = Marshal.PtrToStringUni(buffer) ?? string.Empty;
                        if (!string.IsNullOrWhiteSpace(devicePath))
                        {
                            var (name, mfr) = ParseDevicePath(devicePath, type, index);
                            return (name, mfr, devicePath);
                        }
                    }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }
        catch { }

        string fallbackKind = type == RIM_TYPEKEYBOARD ? "Keyboard" : "Pointing Device";
        return ($"Input {fallbackKind} #{index}", "Standard Windows Driver", string.Empty);
    }

    private static (string name, string manufacturer, bool isTrackpad, string path) GetHidDetails(IntPtr hDevice, int index)
    {
        try
        {
            uint size = 0;
            GetRawInputDeviceInfoW(hDevice, RIDI_DEVICENAME, IntPtr.Zero, ref size);
            if (size > 0)
            {
                var buffer = Marshal.AllocHGlobal((int)(size * sizeof(char)));
                try
                {
                    if (GetRawInputDeviceInfoW(hDevice, RIDI_DEVICENAME, buffer, ref size) > 0)
                    {
                        var path = Marshal.PtrToStringUni(buffer) ?? string.Empty;
                        string upper = path.ToUpperInvariant();
                        bool isTrackpad = upper.Contains("TOUCHPAD") || upper.Contains("ELAN") || upper.Contains("SYNAPTICS") || upper.Contains("DLLK0A71");

                        uint infoSize = (uint)Marshal.SizeOf<RID_DEVICE_INFO>();
                        var pInfo = Marshal.AllocHGlobal((int)infoSize);
                        try
                        {
                            Marshal.WriteInt32(pInfo, 0, (int)infoSize);
                            if (GetRawInputDeviceInfoW(hDevice, RIDI_DEVICEINFO, pInfo, ref infoSize) != unchecked((uint)-1))
                            {
                                var info = Marshal.PtrToStructure<RID_DEVICE_INFO>(pInfo);
                                if (info.hid.usUsagePage == 0x0D) isTrackpad = true; // Digitizer / Precision Touchpad
                            }
                        }
                        finally { Marshal.FreeHGlobal(pInfo); }

                        if (isTrackpad)
                        {
                            string mfr = upper.Contains("DELL") ? "Dell Precision" : (upper.Contains("LENOVO") ? "Lenovo" : "Precision Touchpad");
                            return ($"{mfr} Multi-Touch Trackpad #{index}", mfr, true, path);
                        }
                        return ("HID Device", "Unknown", false, path);
                    }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }
        catch { }

        return ("HID Device", "Unknown", false, string.Empty);
    }

    private static (string name, string manufacturer) ParseDevicePath(string path, uint type, int index)
    {
        string upper = path.ToUpperInvariant();
        string manufacturer = "HID / USB Device";

        if (upper.Contains("VID_046D")) manufacturer = "Logitech";
        else if (upper.Contains("VID_1532")) manufacturer = "Razer";
        else if (upper.Contains("VID_045E")) manufacturer = "Microsoft";
        else if (upper.Contains("VID_1038")) manufacturer = "SteelSeries";
        else if (upper.Contains("VID_1B1C")) manufacturer = "Corsair";
        else if (upper.Contains("VID_04CA") || upper.Contains("VID_093A")) manufacturer = "PixArt";
        else if (upper.Contains("ACPI") || upper.Contains("DLLK")) manufacturer = "Built-in Hardware (ACPI)";

        string kind = type == RIM_TYPEKEYBOARD ? "Keyboard" : "Mouse";
        return ($"{manufacturer} {kind} #{index}", manufacturer);
    }

    #endregion

    #region Adaptive Layout & Click-to-Toggle Mechanics

    public async Task<AdaptiveDeviceLayout> GetAdaptiveLayoutAsync(string deviceId)
    {
        _activeDeviceId = deviceId;
        var devices = GetConnectedInputDevices();
        var dev = devices.FirstOrDefault(d => d.Id.Equals(deviceId, StringComparison.OrdinalIgnoreCase)) ??
                  new InputDeviceItem { Id = deviceId, Name = "Input Device", DeviceType = InputDeviceType.Keyboard };

        var profile = await _storage.GetProfileAsync(dev.Id, dev.Name);

        // Store profile in per-device cache
        _deviceProfiles[dev.Id] = profile;

        // Update in-memory hook suppression hashsets for UI active device preview
        SyncDisabledCache(profile);

        // If not calibrated yet, probe device to set defaults
        if (profile.VerifiedKeyIds.Count == 0)
        {
            var probe = HardwareDeviceProbe.ProbeDevice(dev, dev.TotalReportedKeys, dev.TotalReportedButtons, dev.HasHorizontalWheel);
            profile.PreferredKeyboardProfile = probe.RecommendedKeyboardProfile;
            profile.PreferredNumPadStyle = probe.RecommendedNumPadStyle;
            profile.PreferredMouseProfile = probe.RecommendedMouseProfile;
            profile.HasCopilotKey = probe.HasCopilotKey;
            profile.IsIsoLayout = probe.IsIsoLayout;
        }

        var keys = ModularKeyboardLayoutBuilder.BuildLayout(
            profile.PreferredKeyboardProfile,
            profile.PreferredNumPadStyle,
            profile.HasCopilotKey,
            profile.IsIsoLayout,
            profile.VerifiedKeyIds,
            profile.DisabledKeyIds,
            profile.CustomKeyActions);

        var buttons = ModularMouseLayoutBuilder.BuildMouseButtons(
            profile.PreferredMouseProfile,
            hasHorizontalWheel: false,
            disabledButtons: profile.DisabledMouseButtons);

        var gestures = TrackpadLayoutBuilder.BuildGestures(profile.DisabledGestures);

        return new AdaptiveDeviceLayout
        {
            Device = dev,
            KeyboardProfile = profile.PreferredKeyboardProfile,
            CurrentNumPadStyle = profile.PreferredNumPadStyle,
            MouseProfile = profile.PreferredMouseProfile,
            HasCopilotKey = profile.HasCopilotKey,
            IsIsoLayout = profile.IsIsoLayout,
            Keys = keys,
            MouseButtons = buttons,
            Gestures = gestures
        };
    }

    public async Task<ActionResult> ToggleKeyDisabledAsync(string deviceId, string keyId)
    {
        var profile = await _storage.GetProfileAsync(deviceId, deviceId);
        bool nowDisabled;
        if (profile.DisabledKeyIds.Contains(keyId))
        {
            profile.DisabledKeyIds.Remove(keyId);
            nowDisabled = false;
        }
        else
        {
            profile.DisabledKeyIds.Add(keyId);
            nowDisabled = true;
        }

        _deviceProfiles[deviceId] = profile;
        if (string.Equals(_activeDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
        {
            SyncDisabledCache(profile);
        }

        await _storage.SaveProfileAsync(profile);

        string stateText = nowDisabled ? "Disabled (Blocked)" : "Active (Enabled)";
        return ActionResult.Ok($"Key '{keyId}' is now {stateText} for device {profile.DeviceName}.");
    }

    public async Task<ActionResult> ToggleMouseButtonDisabledAsync(string deviceId, string buttonId)
    {
        var profile = await _storage.GetProfileAsync(deviceId, deviceId);
        bool nowDisabled;
        if (buttonId == "Left" && !profile.DisabledMouseButtons.Contains(buttonId))
        {
            return ActionResult.Fail("The left button cannot be blocked. You would need it to turn it on again.");
        }
        if (profile.DisabledMouseButtons.Contains(buttonId))
        {
            profile.DisabledMouseButtons.Remove(buttonId);
            nowDisabled = false;
        }
        else
        {
            profile.DisabledMouseButtons.Add(buttonId);
            nowDisabled = true;
        }

        _deviceProfiles[deviceId] = profile;
        if (string.Equals(_activeDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
        {
            SyncDisabledCache(profile);
        }

        await _storage.SaveProfileAsync(profile);

        string stateText = nowDisabled ? "Disabled (Blocked)" : "Active (Enabled)";
        return ActionResult.Ok($"Mouse button '{buttonId}' is now {stateText} for device {profile.DeviceName}.");
    }

    public async Task<ActionResult> ToggleTrackpadGestureAsync(string deviceId, string gestureId)
    {
        var profile = await _storage.GetProfileAsync(deviceId, deviceId);
        bool nowDisabled;
        if (profile.DisabledGestures.Contains(gestureId))
        {
            profile.DisabledGestures.Remove(gestureId);
            nowDisabled = false;
        }
        else
        {
            profile.DisabledGestures.Add(gestureId);
            nowDisabled = true;
        }

        _deviceProfiles[deviceId] = profile;
        await _storage.SaveProfileAsync(profile);
        string stateText = nowDisabled ? "Disabled" : "Active";
        return ActionResult.Ok($"Gesture '{gestureId}' is now {stateText}.");
    }

    public Task<ActionResult> ToggleGestureDisabledAsync(string deviceId, string gestureId) =>
        ToggleTrackpadGestureAsync(deviceId, gestureId);

    public async Task<ActionResult> ApplyPresetAsync(string deviceId, string presetName)
    {
        var profile = await _storage.GetProfileAsync(deviceId, deviceId);

        switch (presetName.ToLowerInvariant())
        {
            case "gamemode":
                profile.DisabledKeyIds.Add("VK_LWIN");
                profile.DisabledKeyIds.Add("VK_RWIN");
                profile.DisabledKeyIds.Add("VK_CAPITAL");
                break;

            case "lockcapslock":
                profile.DisabledKeyIds.Add("VK_CAPITAL");
                break;

            case "resetall":
                profile.DisabledKeyIds.Clear();
                profile.DisabledMouseButtons.Clear();
                profile.DisabledGestures.Clear();
                break;

            default:
                return ActionResult.Fail($"Unknown preset '{presetName}'.");
        }

        _deviceProfiles[deviceId] = profile;
        if (string.Equals(_activeDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
        {
            SyncDisabledCache(profile);
        }

        await _storage.SaveProfileAsync(profile);
        return ActionResult.Ok($"Applied preset '{presetName}' successfully to {profile.DeviceName}.");
    }

    public async Task<ActionResult> SetKeyboardProfileAsync(string deviceId, KeyboardLayoutProfile profileType, NumPadStyle numPadStyle)
    {
        var profile = await _storage.GetProfileAsync(deviceId, deviceId);
        profile.PreferredKeyboardProfile = profileType;
        profile.PreferredNumPadStyle = numPadStyle;
        _deviceProfiles[deviceId] = profile;
        await _storage.SaveProfileAsync(profile);
        return ActionResult.Ok($"Updated layout profile to {profileType} (NumPad: {numPadStyle}).");
    }

    public async Task<ActionResult> SetCopilotKeyAsync(string deviceId, bool hasCopilot)
    {
        var profile = await _storage.GetProfileAsync(deviceId, deviceId);
        profile.HasCopilotKey = hasCopilot;
        _deviceProfiles[deviceId] = profile;
        await _storage.SaveProfileAsync(profile);
        return ActionResult.Ok($"Copilot key set to {hasCopilot}.");
    }

    public async Task<ActionResult> SetIsoLayoutAsync(string deviceId, bool isIso)
    {
        var profile = await _storage.GetProfileAsync(deviceId, deviceId);
        profile.IsIsoLayout = isIso;
        _deviceProfiles[deviceId] = profile;
        await _storage.SaveProfileAsync(profile);
        return ActionResult.Ok($"ISO layout set to {isIso}.");
    }

    public async Task<ActionResult> SaveCurrentProfileAsync(string deviceId)
    {
        var profile = await _storage.GetProfileAsync(deviceId, deviceId);
        _deviceProfiles[deviceId] = profile;
        await _storage.SaveProfileAsync(profile);
        return ActionResult.Ok($"Saved configuration for {profile.DeviceName} to persistent disk profile.");
    }

    public KeyDiscoverySession StartKeyDiscovery(string deviceId)
    {
        _activeDeviceId = deviceId;
        _activeDiscoverySession = new KeyDiscoverySession(deviceId, deviceId, _storage);
        _activeDiscoverySession.Start();
        return _activeDiscoverySession;
    }

    public async Task<ActionResult> CompleteKeyDiscoveryAsync(string deviceId, KeyDiscoverySession session, KeyboardLayoutProfile profile, NumPadStyle numPadStyle)
    {
        var saved = await session.CompleteAndSaveAsync(profile, numPadStyle);
        _deviceProfiles[deviceId] = saved;
        _activeDiscoverySession = null;
        return ActionResult.Ok($"Calibration completed. Verified {saved.VerifiedKeyIds.Count} physical keys on device.");
    }

    private void SyncDisabledCache(DeviceCalibratedProfile profile)
    {
        _globallyDisabledVirtualKeys.Clear();
        foreach (var keyId in profile.DisabledKeyIds)
        {
            var def = UniversalKeyCatalog.GetByKeyId(keyId);
            if (def != null)
            {
                _globallyDisabledVirtualKeys.Add(def.VirtualKey);
            }
        }

        _globallyDisabledMouseButtons.Clear();
        foreach (var btnId in profile.DisabledMouseButtons)
        {
            _globallyDisabledMouseButtons.Add(btnId);
        }
    }

    #endregion

    #region Mouse & Rule Settings (Legacy)

    public IReadOnlyList<RemapRuleItem> GetActiveRemapRules()
    {
        lock (_rulesLock) return _rules.ToList();
    }

    public IReadOnlyList<KeyChordItem> GetActiveChords()
    {
        lock (_rulesLock) return _chords.ToList();
    }

    public MouseEnhancementSettings GetMouseSettings()
    {
        int scrollLines = 3;
        int mouseSpeed = 10;
        try
        {
            SystemParametersInfo(SPI_GETWHEELSCROLLLINES, 0, ref scrollLines, 0);
            SystemParametersInfo(SPI_GETMOUSESPEED, 0, ref mouseSpeed, 0);
        }
        catch { }

        return new MouseEnhancementSettings
        {
            VerticalScrollLines = Math.Clamp(scrollLines, 1, 20),
            PointerSensitivity = Math.Clamp(mouseSpeed, 1, 20),
            EnhancedPrecision = true,
            SmoothScrollEnabled = true
        };
    }

    public Task<ActionResult> AddRemapRuleAsync(RemapRuleItem rule)
    {
        if (KeyRemapper.Check(rule) is { } problem) return Task.FromResult(ActionResult.Fail(problem));
        var trigger = KeyCombination.Parse(rule.TriggerKey);
        lock (_rulesLock)
        {
            if (_rules.Any(r => KeyCombination.Parse(r.TriggerKey)?.Key == trigger!.Key))
            {
                return Task.FromResult(ActionResult.Fail($"{rule.TriggerKey} already has a rule. Remove that one first."));
            }
            _rules.Add(rule);
            return Task.FromResult(ActionResult.Ok($"{rule.FormattedRule} works now.{ApplyRules()}", 1));
        }
    }

    public Task<ActionResult> RemoveRemapRuleAsync(string ruleId)
    {
        lock (_rulesLock)
        {
            var removed = _rules.RemoveAll(r => r.Id == ruleId);
            return Task.FromResult(ActionResult.Ok($"Removed remap rule.{ApplyRules()}", removed));
        }
    }

    public Task<ActionResult> AddChordAsync(KeyChordItem chord)
    {
        if (KeyRemapper.Check(chord) is { } problem) return Task.FromResult(ActionResult.Fail(problem));
        lock (_rulesLock)
        {
            _chords.Add(chord);
            return Task.FromResult(ActionResult.Ok($"{chord.FormattedChord} works now.{ApplyRules()}", 1));
        }
    }

    public Task<ActionResult> RemoveChordAsync(string chordId)
    {
        lock (_rulesLock)
        {
            var removed = _chords.RemoveAll(c => c.Id == chordId);
            return Task.FromResult(ActionResult.Ok($"Removed chord rule.{ApplyRules()}", removed));
        }
    }

    public Task<ActionResult> SetRuleEnabledAsync(string id, bool isEnabled)
    {
        lock (_rulesLock)
        {
            string name;
            if (_rules.FirstOrDefault(r => r.Id == id) is { } rule) (rule.IsEnabled, name) = (isEnabled, rule.FormattedRule);
            else if (_chords.FirstOrDefault(c => c.Id == id) is { } chord) (chord.IsEnabled, name) = (isEnabled, chord.FormattedChord);
            else return Task.FromResult(ActionResult.Fail("This rule is no longer there."));
            return Task.FromResult(ActionResult.Ok($"{name} is {(isEnabled ? "on" : "off")}.{ApplyRules()}", 1));
        }
    }

    public Task<ActionResult> ApplyMouseSettingsAsync(MouseEnhancementSettings settings)
    {
        try
        {
            var worked = SystemParametersInfo(SPI_SETWHEELSCROLLLINES, (uint)settings.VerticalScrollLines, IntPtr.Zero, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE)
                & SystemParametersInfo(SPI_SETMOUSESPEED, 0, (IntPtr)settings.PointerSensitivity, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
            return Task.FromResult(worked
                ? ActionResult.Ok("Applied mouse sensitivity and scroll parameters.", 1)
                : ActionResult.Fail("Windows did not accept the mouse settings."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ActionResult.Fail($"Failed to apply mouse settings: {ex.Message}"));
        }
    }

    #endregion

    public void Dispose()
    {
        if (_rawInputHwnd != IntPtr.Zero)
        {
            s_activeHwndServices.TryRemove(_rawInputHwnd, out _);
            PostMessage(_rawInputHwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        if (_hookThread != null && _hookThread.IsAlive)
        {
            _hookThread.Join(600);
        }

        if (_keyboardHook != IntPtr.Zero)
        {
            s_activeHookServices.TryRemove(_keyboardHook, out _);
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        if (_mouseHook != IntPtr.Zero)
        {
            s_activeHookServices.TryRemove(_mouseHook, out _);
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        _hookInitializedEvent.Dispose();
    }
}
