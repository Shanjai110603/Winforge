using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using WinForge.Common.Enums;

namespace WinForge.App.Services;

public enum TrayNotificationType
{
    Info,
    Warning,
    Error
}

public interface ISystemTrayService : IDisposable
{
    void Initialize(
        IntPtr mainWindowHwnd,
        Action onRestoreRequested,
        Action<ProfileType> onProfileSwitchRequested,
        Action onQuickCleanRequested,
        Action onExitRequested);

    void ShowNotification(string title, string message, TrayNotificationType type = TrayNotificationType.Info);
    void SetTooltip(string tooltip);
    void UpdateVisibility(bool visible);
    bool IsInitialized { get; }
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class SystemTrayService : ISystemTrayService
{
    #region Win32 P/Invoke Definitions

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractIconW(IntPtr hInst, string pszExeFileName, int nIconIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string lpNewItem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint TrackPopupMenuEx(IntPtr hmenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIM_SETVERSION = 0x00000004;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;

    private const uint NIIF_INFO = 0x00000001;
    private const uint NIIF_WARNING = 0x00000002;
    private const uint NIIF_ERROR = 0x00000003;

    private const int WM_USER = 0x0400;
    private const int WM_TRAYICON = WM_USER + 1024;
    private const int WM_NULL = 0x0000;

    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint MF_POPUP = 0x00000010;

    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;

    private static readonly IntPtr HWND_MESSAGE = new(-3);

    #endregion

    private IntPtr _msgHwnd = IntPtr.Zero;
    private IntPtr _trayIconHandle = IntPtr.Zero;
    private WndProcDelegate? _wndProcDelegate;
    private bool _isDisposed;
    private string _currentTooltip = "WinForge PowerTools (Active)";

    private Action? _onRestoreRequested;
    private Action<ProfileType>? _onProfileSwitchRequested;
    private Action? _onQuickCleanRequested;
    private Action? _onExitRequested;

    public bool IsInitialized { get; private set; }

    public void Initialize(
        IntPtr mainWindowHwnd,
        Action onRestoreRequested,
        Action<ProfileType> onProfileSwitchRequested,
        Action onQuickCleanRequested,
        Action onExitRequested)
    {
        if (IsInitialized) return;

        _onRestoreRequested = onRestoreRequested;
        _onProfileSwitchRequested = onProfileSwitchRequested;
        _onQuickCleanRequested = onQuickCleanRequested;
        _onExitRequested = onExitRequested;

        try
        {
            var hInstance = GetModuleHandleW(null);
            var className = $"WinForge_TrayMsgWnd_{Guid.NewGuid():N}";

            _wndProcDelegate = TrayWndProc;

            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = _wndProcDelegate,
                hInstance = hInstance,
                lpszClassName = className
            };

            RegisterClassExW(ref wc);

            _msgHwnd = CreateWindowExW(0, className, "WinForgeTrayMessageWindow", 0, 0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, hInstance, IntPtr.Zero);

            // Load application icon
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath))
            {
                exePath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            }

            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                _trayIconHandle = ExtractIconW(hInstance, exePath, 0);
            }

            // Fallback icon if extraction failed
            if (_trayIconHandle == IntPtr.Zero || _trayIconHandle == new IntPtr(1))
            {
                _trayIconHandle = ExtractIconW(hInstance, "shell32.dll", 15); // standard gear/utility icon
            }

            var nid = new NOTIFYICONDATAW
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _msgHwnd,
                uID = 1,
                uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
                uCallbackMessage = WM_TRAYICON,
                hIcon = _trayIconHandle,
                szTip = _currentTooltip
            };

            Shell_NotifyIconW(NIM_ADD, ref nid);

            // Set version to enable modern behavior
            nid.uTimeoutOrVersion = 4; // NOTIFYICON_VERSION_4
            Shell_NotifyIconW(NIM_SETVERSION, ref nid);

            IsInitialized = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SystemTrayService] Failed to initialize tray icon: {ex.Message}");
        }
    }

    private IntPtr TrayWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_TRAYICON)
        {
            int eventId = (int)lParam;
            switch (eventId)
            {
                case WM_LBUTTONUP:
                case WM_LBUTTONDBLCLK:
                    _onRestoreRequested?.Invoke();
                    return IntPtr.Zero;

                case WM_RBUTTONUP:
                    ShowContextMenu();
                    return IntPtr.Zero;
            }
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void ShowContextMenu()
    {
        if (_msgHwnd == IntPtr.Zero) return;

        GetCursorPos(out var pt);

        var hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero) return;

        try
        {
            // Profiles submenu
            var hProfilesMenu = CreatePopupMenu();
            AppendMenuW(hProfilesMenu, MF_STRING, new IntPtr(1101), "⚡ Balanced (Standard)");
            AppendMenuW(hProfilesMenu, MF_STRING, new IntPtr(1102), "🚀 High Performance");
            AppendMenuW(hProfilesMenu, MF_STRING, new IntPtr(1103), "🔋 Battery Saver");
            AppendMenuW(hProfilesMenu, MF_STRING, new IntPtr(1104), "🎮 Gaming Focus");
            AppendMenuW(hProfilesMenu, MF_STRING, new IntPtr(1105), "💻 Developer Studio");

            // Main Menu items
            AppendMenuW(hMenu, MF_STRING, new IntPtr(1001), "Open WinForge PowerTools");
            AppendMenuW(hMenu, MF_SEPARATOR, IntPtr.Zero, string.Empty);
            AppendMenuW(hMenu, MF_POPUP, hProfilesMenu, "Power & Work Profiles");
            AppendMenuW(hMenu, MF_STRING, new IntPtr(1004), "🧹 Quick Clean Temporary Files");
            AppendMenuW(hMenu, MF_SEPARATOR, IntPtr.Zero, string.Empty);
            AppendMenuW(hMenu, MF_STRING, new IntPtr(1006), "❌ Exit WinForge");

            // Must set foreground window before TrackPopupMenu so it closes when clicking outside
            SetForegroundWindow(_msgHwnd);

            uint selectedCmd = TrackPopupMenuEx(hMenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, pt.X, pt.Y, _msgHwnd, IntPtr.Zero);
            PostMessageW(_msgHwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero);

            switch (selectedCmd)
            {
                case 1001:
                    _onRestoreRequested?.Invoke();
                    break;
                case 1101:
                    _onProfileSwitchRequested?.Invoke(ProfileType.Balanced);
                    break;
                case 1102:
                    _onProfileSwitchRequested?.Invoke(ProfileType.Performance);
                    break;
                case 1103:
                    _onProfileSwitchRequested?.Invoke(ProfileType.Battery);
                    break;
                case 1104:
                    _onProfileSwitchRequested?.Invoke(ProfileType.Gaming);
                    break;
                case 1105:
                    _onProfileSwitchRequested?.Invoke(ProfileType.Developer);
                    break;
                case 1004:
                    _onQuickCleanRequested?.Invoke();
                    break;
                case 1006:
                    _onExitRequested?.Invoke();
                    break;
            }
        }
        finally
        {
            DestroyMenu(hMenu);
        }
    }

    public void ShowNotification(string title, string message, TrayNotificationType type = TrayNotificationType.Info)
    {
        if (!IsInitialized || _msgHwnd == IntPtr.Zero) return;

        try
        {
            uint infoFlags = type switch
            {
                TrayNotificationType.Warning => NIIF_WARNING,
                TrayNotificationType.Error => NIIF_ERROR,
                _ => NIIF_INFO
            };

            var nid = new NOTIFYICONDATAW
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _msgHwnd,
                uID = 1,
                uFlags = NIF_INFO,
                szInfoTitle = title.Length > 63 ? title[..60] + "..." : title,
                szInfo = message.Length > 255 ? message[..252] + "..." : message,
                dwInfoFlags = infoFlags
            };

            Shell_NotifyIconW(NIM_MODIFY, ref nid);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SystemTrayService] Failed to show balloon notification: {ex.Message}");
        }
    }

    public void SetTooltip(string tooltip)
    {
        if (!IsInitialized || _msgHwnd == IntPtr.Zero) return;

        _currentTooltip = tooltip.Length > 127 ? tooltip[..124] + "..." : tooltip;

        try
        {
            var nid = new NOTIFYICONDATAW
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _msgHwnd,
                uID = 1,
                uFlags = NIF_TIP,
                szTip = _currentTooltip
            };

            Shell_NotifyIconW(NIM_MODIFY, ref nid);
        }
        catch { }
    }

    public void UpdateVisibility(bool visible)
    {
        // Keep tray icon active while app is running
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        if (_msgHwnd != IntPtr.Zero)
        {
            var nid = new NOTIFYICONDATAW
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _msgHwnd,
                uID = 1
            };

            Shell_NotifyIconW(NIM_DELETE, ref nid);
            DestroyWindow(_msgHwnd);
            _msgHwnd = IntPtr.Zero;
        }

        if (_trayIconHandle != IntPtr.Zero)
        {
            DestroyIcon(_trayIconHandle);
            _trayIconHandle = IntPtr.Zero;
        }
    }
}
