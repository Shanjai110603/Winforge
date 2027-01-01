using System.Runtime.InteropServices;
using WinForge.Common.Models;

namespace WinForge.Core.Input;

public interface IGlobalHotkey : IDisposable
{
    /// <summary>Raised on a background thread.</summary>
    event Action? Pressed;

    /// <summary>Uses this shortcut from now on, in place of the one before. Empty text turns it off.</summary>
    ActionResult Set(string shortcut);
}

/// <summary>A keyboard shortcut that works while another program is in front.</summary>
public sealed class GlobalHotkey : IGlobalHotkey
{
    private const uint WM_QUIT = 0x0012, WM_HOTKEY = 0x0312, WM_USER = 0x0400, NoRepeat = 0x4000;

    private readonly object _lock = new();
    private Thread? _thread;
    private uint _threadId;

    public event Action? Pressed;

    public ActionResult Set(string shortcut)
    {
        KeyCombination? keys = null;
        if (!string.IsNullOrWhiteSpace(shortcut))
        {
            keys = KeyCombination.Parse(shortcut);
            if (keys == null || keys.Held.Count == 0 || KeyCombination.IsModifier(keys.Key))
            {
                return ActionResult.Fail($"'{shortcut}' is not a shortcut. Use one such as Alt+Space or Ctrl+Shift+F.");
            }
        }
        if (!OperatingSystem.IsWindows()) return ActionResult.Fail("Shortcuts need Windows.");

        lock (_lock)
        {
            Stop();
            if (keys == null) return ActionResult.Ok("The shortcut is off.");

            var ready = new ManualResetEventSlim();
            var worked = false;
            _thread = new Thread(() => Run(keys, ok => { worked = ok; ready.Set(); })) { IsBackground = true, Name = "Global shortcut" };
            _thread.Start();
            ready.Wait();
            return worked
                ? ActionResult.Ok($"{shortcut} opens the search from any program.")
                : ActionResult.Fail($"{shortcut} is already used by another program.");
        }
    }

    public void Dispose()
    {
        lock (_lock) Stop();
    }

    private void Stop()
    {
        if (_thread == null) return;
        PostThreadMessageW(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
        _thread = null;
    }

    private void Run(KeyCombination keys, Action<bool> report)
    {
        _threadId = GetCurrentThreadId();
        PeekMessageW(out _, IntPtr.Zero, WM_USER, WM_USER, 0); // Gives this thread a message queue, so Stop can reach it

        var held = NoRepeat;
        foreach (var key in keys.Held)
        {
            held |= key switch
            {
                KeyCombination.Alt or 0xA4 or 0xA5 => 1u,
                KeyCombination.Ctrl or 0xA2 or 0xA3 => 2u,
                KeyCombination.Shift or 0xA0 or 0xA1 => 4u,
                _ => 8u
            };
        }
        var registered = RegisterHotKey(IntPtr.Zero, 1, held, keys.Key);
        report(registered);
        if (!registered) return;

        while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.message == WM_HOTKEY) Pressed?.Invoke();
        }
        UnregisterHotKey(IntPtr.Zero, 1);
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

    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out MSG message, IntPtr window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint message, IntPtr wParam, IntPtr lParam);
}
