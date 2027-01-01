using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using WinForge.Common.Models;

namespace WinForge.Core.Windows;

public interface IWindowManagerService
{
    IReadOnlyList<DisplayMonitorInfo> GetMonitors();
    IReadOnlyList<ZoneLayout> GetDefaultLayouts();
    IReadOnlyList<CapturedWindowItem> GetOpenWindows();
    Task<ActionResult> SetAlwaysOnTopAsync(IntPtr hwnd, bool enable);
    Task<ActionResult> SnapWindowToZoneAsync(IntPtr hwnd, ZoneRect zone, DisplayMonitorInfo monitor, int padding = 8);
    Task<WorkspaceSnapshot> CaptureCurrentWorkspaceAsync(string name);
    Task<ActionResult> RestoreWorkspaceAsync(WorkspaceSnapshot snapshot);
}

public class WindowManagerService : IWindowManagerService
{
    #region Win32 P/Invoke

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr window);

    private const int DWMWA_CLOAKED = 14;
    private const int SW_MAXIMIZE = 3;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const int SW_RESTORE = 9;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOPMOST = 0x00000008;

    #endregion

    public IReadOnlyList<DisplayMonitorInfo> GetMonitors()
    {
        var monitors = new List<DisplayMonitorInfo>();

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr data) =>
        {
            var mi = new MONITORINFOEX();
            mi.cbSize = Marshal.SizeOf<MONITORINFOEX>();

            if (GetMonitorInfo(hMon, ref mi))
            {
                monitors.Add(new DisplayMonitorInfo
                {
                    DeviceName = mi.szDevice ?? "DISPLAY",
                    DisplayId = hMon.ToString(),
                    Bounds = new RectBounds(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right - mi.rcMonitor.Left, mi.rcMonitor.Bottom - mi.rcMonitor.Top),
                    WorkingArea = new RectBounds(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right - mi.rcWork.Left, mi.rcWork.Bottom - mi.rcWork.Top),
                    IsPrimary = (mi.dwFlags & 1) != 0 // MONITORINFOF_PRIMARY
                });
            }
            return true;
        }, IntPtr.Zero);

        if (monitors.Count == 0)
        {
            // Fallback default
            monitors.Add(new DisplayMonitorInfo
            {
                DeviceName = "Default Display",
                Bounds = new RectBounds(0, 0, 1920, 1080),
                WorkingArea = new RectBounds(0, 0, 1920, 1040),
                IsPrimary = true
            });
        }

        return monitors;
    }

    public IReadOnlyList<ZoneLayout> GetDefaultLayouts()
    {
        return new List<ZoneLayout>
        {
            new()
            {
                Name = "Two Columns (50 / 50)",
                Description = "Balanced dual workspace side-by-side.",
                Zones = new()
                {
                    new ZoneRect { Id = 1, RelativeX = 0.0, RelativeY = 0.0, RelativeWidth = 0.5, RelativeHeight = 1.0 },
                    new ZoneRect { Id = 2, RelativeX = 0.5, RelativeY = 0.0, RelativeWidth = 0.5, RelativeHeight = 1.0 }
                }
            },
            new()
            {
                Name = "Focus Master (25 / 50 / 25)",
                Description = "Wide central primary focus pane flanked by two secondary reference tools.",
                Zones = new()
                {
                    new ZoneRect { Id = 1, RelativeX = 0.0, RelativeY = 0.0, RelativeWidth = 0.25, RelativeHeight = 1.0 },
                    new ZoneRect { Id = 2, RelativeX = 0.25, RelativeY = 0.0, RelativeWidth = 0.50, RelativeHeight = 1.0 },
                    new ZoneRect { Id = 3, RelativeX = 0.75, RelativeY = 0.0, RelativeWidth = 0.25, RelativeHeight = 1.0 }
                }
            },
            new()
            {
                Name = "Three Columns (33 / 34 / 33)",
                Description = "Evenly distributed triple workspace for widescreen and ultrawide displays.",
                Zones = new()
                {
                    new ZoneRect { Id = 1, RelativeX = 0.0, RelativeY = 0.0, RelativeWidth = 0.333, RelativeHeight = 1.0 },
                    new ZoneRect { Id = 2, RelativeX = 0.333, RelativeY = 0.0, RelativeWidth = 0.334, RelativeHeight = 1.0 },
                    new ZoneRect { Id = 3, RelativeX = 0.667, RelativeY = 0.0, RelativeWidth = 0.333, RelativeHeight = 1.0 }
                }
            },
            new()
            {
                Name = "2 × 2 Quad Grid",
                Description = "Four equal quadrant windows for multitasking and monitoring.",
                Zones = new()
                {
                    new ZoneRect { Id = 1, RelativeX = 0.0, RelativeY = 0.0, RelativeWidth = 0.5, RelativeHeight = 0.5 },
                    new ZoneRect { Id = 2, RelativeX = 0.5, RelativeY = 0.0, RelativeWidth = 0.5, RelativeHeight = 0.5 },
                    new ZoneRect { Id = 3, RelativeX = 0.0, RelativeY = 0.5, RelativeWidth = 0.5, RelativeHeight = 0.5 },
                    new ZoneRect { Id = 4, RelativeX = 0.5, RelativeY = 0.5, RelativeWidth = 0.5, RelativeHeight = 0.5 }
                }
            },
            new()
            {
                Name = "Priority Main (60 / 40 Split)",
                Description = "Primary work area on left with dual stacked auxiliary windows on right.",
                Zones = new()
                {
                    new ZoneRect { Id = 1, RelativeX = 0.0, RelativeY = 0.0, RelativeWidth = 0.6, RelativeHeight = 1.0 },
                    new ZoneRect { Id = 2, RelativeX = 0.6, RelativeY = 0.0, RelativeWidth = 0.4, RelativeHeight = 0.5 },
                    new ZoneRect { Id = 3, RelativeX = 0.6, RelativeY = 0.5, RelativeWidth = 0.4, RelativeHeight = 0.5 }
                }
            }
        };
    }

    public IReadOnlyList<CapturedWindowItem> GetOpenWindows()
    {
        var list = new List<CapturedWindowItem>();

        EnumWindows((hWnd, lParam) =>
        {
            if (!IsWindowVisible(hWnd)) return true;

            int len = GetWindowTextLength(hWnd);
            if (len == 0) return true;

            var sb = new StringBuilder(len + 1);
            GetWindowText(hWnd, sb, sb.Capacity);
            var title = sb.ToString();

            // Skip common shell / background system windows
            if (title == "Program Manager" || title == "Windows Input Experience") return true;

            // Store apps keep hidden windows that Windows itself calls visible.
            if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return true;

            GetWindowThreadProcessId(hWnd, out uint pid);
            string procName = string.Empty;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                procName = p.ProcessName;
            }
            catch { }

            GetWindowRect(hWnd, out RECT rect);
            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;

            if (width < 100 || height < 100) return true; // Filter tiny utility windows

            int exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
            bool isTopMost = (exStyle & WS_EX_TOPMOST) != 0;

            list.Add(new CapturedWindowItem
            {
                Handle = hWnd,
                ProcessName = procName,
                Title = title,
                Bounds = new RectBounds(rect.Left, rect.Top, width, height),
                IsMaximized = IsZoomed(hWnd),
                IsAlwaysOnTop = isTopMost
            });

            return true;
        }, IntPtr.Zero);

        return list;
    }

    public async Task<ActionResult> SetAlwaysOnTopAsync(IntPtr hwnd, bool enable)
    {
        return await Task.Run(() =>
        {
            try
            {
                var insertAfter = enable ? HWND_TOPMOST : HWND_NOTOPMOST;
                bool success = SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);

                return success
                    ? ActionResult.Ok(enable ? "Window pinned Always On Top." : "Window unpinned from Always On Top.", affectedCount: 1)
                    : ActionResult.Fail("Failed to update window Always On Top state.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail(ex.Message);
            }
        });
    }

    public async Task<ActionResult> SnapWindowToZoneAsync(IntPtr hwnd, ZoneRect zone, DisplayMonitorInfo monitor, int padding = 8)
    {
        return await Task.Run(() =>
        {
            try
            {
                // Restore window if maximized
                ShowWindow(hwnd, SW_RESTORE);

                var target = zone.ToAbsolute(monitor.WorkingArea, padding);
                bool success = SetWindowPos(hwnd, IntPtr.Zero, target.X, target.Y, target.Width, target.Height, SWP_SHOWWINDOW);

                return success
                    ? ActionResult.Ok($"Snapped window to Zone {zone.Id} on {monitor.DeviceName}.", affectedCount: 1)
                    : ActionResult.Fail("Failed to position window.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail(ex.Message);
            }
        });
    }

    public async Task<WorkspaceSnapshot> CaptureCurrentWorkspaceAsync(string name)
    {
        return await Task.Run(() =>
        {
            var windows = GetOpenWindows();
            return new WorkspaceSnapshot
            {
                Name = string.IsNullOrWhiteSpace(name) ? $"Workspace {DateTime.Now:MMM dd, HH:mm}" : name,
                Windows = windows.ToList()
            };
        });
    }

    public async Task<ActionResult> RestoreWorkspaceAsync(WorkspaceSnapshot snapshot)
    {
        return await Task.Run(() =>
        {
            int restored = 0;
            var currentWindows = GetOpenWindows().ToList();
            var claimedHandles = new HashSet<IntPtr>();

            foreach (var saved in snapshot.Windows)
            {
                // 1. Try exact Handle match
                var match = currentWindows.FirstOrDefault(w => !claimedHandles.Contains(w.Handle) && w.Handle == saved.Handle);

                // 2. Try match by ProcessName and exact Title
                if (match == null && !string.IsNullOrWhiteSpace(saved.ProcessName))
                {
                    match = currentWindows.FirstOrDefault(w => !claimedHandles.Contains(w.Handle)
                        && string.Equals(w.ProcessName, saved.ProcessName, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(w.Title, saved.Title, StringComparison.OrdinalIgnoreCase));
                }

                // 3. Try match by ProcessName and Title substring
                if (match == null && !string.IsNullOrWhiteSpace(saved.ProcessName))
                {
                    match = currentWindows.FirstOrDefault(w => !claimedHandles.Contains(w.Handle)
                        && string.Equals(w.ProcessName, saved.ProcessName, StringComparison.OrdinalIgnoreCase)
                        && (w.Title.Contains(saved.Title, StringComparison.OrdinalIgnoreCase)
                            || saved.Title.Contains(w.Title, StringComparison.OrdinalIgnoreCase)));
                }

                // 4. Fallback: match by ProcessName alone
                if (match == null && !string.IsNullOrWhiteSpace(saved.ProcessName))
                {
                    match = currentWindows.FirstOrDefault(w => !claimedHandles.Contains(w.Handle)
                        && string.Equals(w.ProcessName, saved.ProcessName, StringComparison.OrdinalIgnoreCase));
                }

                if (match != null)
                {
                    claimedHandles.Add(match.Handle);
                    ShowWindow(match.Handle, SW_RESTORE);
                    if (!SetWindowPos(match.Handle, IntPtr.Zero, saved.Bounds.X, saved.Bounds.Y, saved.Bounds.Width, saved.Bounds.Height, SWP_SHOWWINDOW)) continue; // Programs of an administrator refuse
                    if (saved.IsMaximized) ShowWindow(match.Handle, SW_MAXIMIZE); // On the screen it was just moved to
                    restored++;
                }
            }

            return restored == 0 && snapshot.Windows.Count > 0
                ? ActionResult.Fail("None of these programs is open. Start them first, then restore the layout.")
                : ActionResult.Ok($"Put {restored} of {snapshot.Windows.Count} windows back. Programs that are not open stay closed.", affectedCount: restored);
        });
    }
}
