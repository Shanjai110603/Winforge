using System.Runtime.InteropServices;
using WinForge.Core.Input.Catalog;

namespace WinForge.Core.Input;

public record HardwareProbeResult
{
    public string DeviceId { get; init; } = string.Empty;
    public string DeviceName { get; init; } = string.Empty;
    public InputDeviceType DeviceType { get; init; }
    public KeyboardLayoutProfile RecommendedKeyboardProfile { get; init; } = KeyboardLayoutProfile.FullLaptop96;
    public NumPadStyle RecommendedNumPadStyle { get; init; } = NumPadStyle.LaptopCondensed;
    public MouseLayoutProfile RecommendedMouseProfile { get; init; } = MouseLayoutProfile.Ergonomic5Button;
    public bool HasCopilotKey { get; init; }
    public bool IsIsoLayout { get; init; }
    public bool HasHorizontalWheel { get; init; }
    public uint TotalReportedKeys { get; init; }
    public uint ReportedButtons { get; init; }
}

public static class HardwareDeviceProbe
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;

    public static HardwareProbeResult ProbeDevice(
        InputDeviceItem device,
        uint dwNumberOfKeysTotal = 0,
        uint dwNumberOfButtons = 0,
        bool hasHorizontalWheel = false)
    {
        if (dwNumberOfKeysTotal == 0 && device.TotalReportedKeys > 0)
        {
            dwNumberOfKeysTotal = device.TotalReportedKeys;
        }

        if (dwNumberOfButtons == 0 && device.TotalReportedButtons > 0)
        {
            dwNumberOfButtons = device.TotalReportedButtons;
        }

        hasHorizontalWheel = hasHorizontalWheel || device.HasHorizontalWheel;

        bool isIso = DetectIsoLayout();
        bool hasCopilot = DetectCopilotKeyLikelihood(device);

        if (device.DeviceType == InputDeviceType.Mouse)
        {
            var mouseProfile = dwNumberOfButtons switch
            {
                <= 3 => MouseLayoutProfile.Standard3Button,
                >= 6 => MouseLayoutProfile.Gaming8Button,
                _ => MouseLayoutProfile.Ergonomic5Button
            };

            return new HardwareProbeResult
            {
                DeviceId = device.Id,
                DeviceName = device.Name,
                DeviceType = InputDeviceType.Mouse,
                RecommendedMouseProfile = mouseProfile,
                HasHorizontalWheel = hasHorizontalWheel,
                ReportedButtons = dwNumberOfButtons
            };
        }

        // Keyboard detection
        bool isAcpiInternal = device.Id.Contains("ACPI", StringComparison.OrdinalIgnoreCase) ||
                              device.Name.Contains("PS/2", StringComparison.OrdinalIgnoreCase) ||
                              device.Name.Contains("Internal", StringComparison.OrdinalIgnoreCase) ||
                              device.Name.Contains("Laptop", StringComparison.OrdinalIgnoreCase);

        KeyboardLayoutProfile kbProfile;
        NumPadStyle numPadStyle;

        if (isAcpiInternal)
        {
            // Internal laptop keyboard
            int screenWidth = GetSystemMetrics(SM_CXSCREEN);
            int screenHeight = GetSystemMetrics(SM_CYSCREEN);

            // Laptop with integrated NumPad (e.g. 101/102-key Dell G15 or >= 1080p display)
            if (dwNumberOfKeysTotal >= 100 || screenWidth >= 1920)
            {
                kbProfile = KeyboardLayoutProfile.FullLaptop96;
                numPadStyle = NumPadStyle.LaptopCondensed;
            }
            else
            {
                kbProfile = KeyboardLayoutProfile.CompactLaptop75;
                numPadStyle = NumPadStyle.None;
            }
        }
        else
        {
            // External desktop / USB keyboard
            if (dwNumberOfKeysTotal is > 0 and <= 68)
            {
                kbProfile = KeyboardLayoutProfile.Minimal60;
                numPadStyle = NumPadStyle.None;
            }
            else if (dwNumberOfKeysTotal is > 0 and <= 87)
            {
                kbProfile = KeyboardLayoutProfile.Tenkeyless87;
                numPadStyle = NumPadStyle.None;
            }
            else
            {
                kbProfile = KeyboardLayoutProfile.FullDesktop100;
                numPadStyle = NumPadStyle.DesktopSeparated;
            }
        }

        return new HardwareProbeResult
        {
            DeviceId = device.Id,
            DeviceName = device.Name,
            DeviceType = InputDeviceType.Keyboard,
            RecommendedKeyboardProfile = kbProfile,
            RecommendedNumPadStyle = numPadStyle,
            HasCopilotKey = hasCopilot,
            IsIsoLayout = isIso,
            TotalReportedKeys = dwNumberOfKeysTotal
        };
    }

    private static bool DetectIsoLayout()
    {
        try
        {
            var hkl = GetKeyboardLayout(0);
            ushort langId = (ushort)((long)hkl & 0xFFFF);
            // UK (0x0809), Germany (0x0407), France (0x040C), Spain (0x040A), Italy (0x0410), Nordic countries
            return langId is 0x0809 or 0x0407 or 0x040C or 0x040A or 0x0410 or 0x0414 or 0x041D;
        }
        catch
        {
            return false;
        }
    }

    private static bool DetectCopilotKeyLikelihood(InputDeviceItem device)
    {
        // 2024+ Dell, Lenovo, HP, ASUS, Surface laptops feature the Copilot key
        return Environment.OSVersion.Version.Build >= 26100; // Windows 11 24H2+
    }
}
