using System.Runtime.InteropServices;

namespace WinForge.Core.Clipboard;

public interface IClipboardMonitor : IDisposable
{
    bool IsRunning { get; }

    /// <summary>Begins adding copied text to the history. Returns false if Windows refuses.</summary>
    bool Start();
    void Stop();
}

/// <summary>
/// Adds text copied in any program to the clipboard history. Password managers mark what they
/// copy as not to be recorded, and that is respected.
/// </summary>
public sealed class ClipboardMonitor : IClipboardMonitor
{
    private const int LongestText = 1_000_000;

    private const uint WM_DESTROY = 0x0002;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_CLIPBOARDUPDATE = 0x031D;
    private const uint CF_UNICODETEXT = 13;
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private readonly IClipboardStudioService _history;
    private readonly object _lock = new();
    private WndProc? _wndProc; // Kept so it is not garbage collected while Windows uses it
    private IntPtr _window;
    private Thread? _thread;

    private uint _excludeFormat;
    private uint _ignoreFormat;
    private uint _mayRecordFormat;

    public ClipboardMonitor(IClipboardStudioService history)
    {
        _history = history;
    }

    public bool IsRunning
    {
        get { lock (_lock) return _window != IntPtr.Zero; }
    }

    public bool Start()
    {
        if (!OperatingSystem.IsWindows()) return false;
        lock (_lock)
        {
            if (_window != IntPtr.Zero) return true;

            var ready = new ManualResetEventSlim();
            var window = IntPtr.Zero;
            _thread = new Thread(() => Run(w => { window = w; ready.Set(); })) { IsBackground = true, Name = "Clipboard history" };
            _thread.Start();
            ready.Wait();
            _window = window;
            return window != IntPtr.Zero;
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            if (_window == IntPtr.Zero) return;
            PostMessageW(_window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            _thread?.Join(TimeSpan.FromSeconds(2));
            _window = IntPtr.Zero;
            _thread = null;
        }
    }

    public void Dispose() => Stop();

    // Windows delivers clipboard news to a window, so this thread owns an invisible one.
    private void Run(Action<IntPtr> report)
    {
        _excludeFormat = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
        _ignoreFormat = RegisterClipboardFormatW("Clipboard Viewer Ignore");
        _mayRecordFormat = RegisterClipboardFormatW("CanIncludeInClipboardHistory");

        _wndProc = HandleMessage;
        var instance = GetModuleHandleW(null);
        var className = $"WinForgeClipboard{Guid.NewGuid():N}";
        var windowClass = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = instance,
            lpszClassName = className
        };

        var window = RegisterClassExW(ref windowClass) == 0
            ? IntPtr.Zero
            : CreateWindowExW(0, className, string.Empty, 0, 0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, instance, IntPtr.Zero);
        if (window != IntPtr.Zero && !AddClipboardFormatListener(window))
        {
            DestroyWindow(window);
            window = IntPtr.Zero;
        }
        report(window);
        if (window == IntPtr.Zero) return;

        while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0) DispatchMessageW(ref message);
        UnregisterClassW(className, instance);
    }

    private IntPtr HandleMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WM_CLIPBOARDUPDATE:
                // An exception must not leave a callback that Windows made.
                try
                {
                    if (ReadText(window) is { } text) _ = _history.AddItemAsync(text);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[ClipboardMonitor] {ex}");
                }
                return IntPtr.Zero;
            case WM_CLOSE:
                RemoveClipboardFormatListener(window);
                DestroyWindow(window);
                return IntPtr.Zero;
            case WM_DESTROY:
                PostQuitMessage(0);
                return IntPtr.Zero;
            default:
                return DefWindowProcW(window, message, wParam, lParam);
        }
    }

    private string? ReadText(IntPtr window)
    {
        if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return null;

        // The program that copied may still have the clipboard open.
        var opened = false;
        for (var attempt = 0; attempt < 10 && !(opened = OpenClipboard(window)); attempt++) Thread.Sleep(20);
        if (!opened) return null;

        try
        {
            // Checked while the clipboard is open, so the marks belong to the text that is read.
            if (IsClipboardFormatAvailable(_excludeFormat) || IsClipboardFormatAvailable(_ignoreFormat)) return null;
            if (IsClipboardFormatAvailable(_mayRecordFormat) && !ReadFlag(_mayRecordFormat)) return null;

            var handle = GetClipboardData(CF_UNICODETEXT);
            if (handle == IntPtr.Zero) return null;
            var characters = (long)GlobalSize(handle) / sizeof(char);
            if (characters is 0 or > LongestText) return null;

            var pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero) return null;
            try
            {
                var text = Marshal.PtrToStringUni(pointer, (int)characters);
                var end = text.IndexOf('\0');
                return end >= 0 ? text[..end] : text;
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static bool ReadFlag(uint format)
    {
        var handle = GetClipboardData(format);
        if (handle == IntPtr.Zero || (long)GlobalSize(handle) < sizeof(int)) return false;
        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero) return false;
        try { return Marshal.ReadInt32(pointer) != 0; }
        finally { GlobalUnlock(handle); }
    }

    private delegate IntPtr WndProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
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

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int x;
        public int y;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr memory);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEXW windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool UnregisterClassW(string className, IntPtr instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string name, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref MSG message);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int exitCode);
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
}
