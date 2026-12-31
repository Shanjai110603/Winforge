# WinForge Hardware Input Detection Script
# Inspects physical Keyboards, Mice, and Precision Touchpads connected to Windows 11

$ErrorActionPreference = "Stop"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " WinForge Hardware Input Diagnostic & Detection Probe" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public class RawInputProbe {
    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTDEVICELIST {
        public IntPtr hDevice;
        public uint dwType;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct RID_DEVICE_INFO {
        [FieldOffset(0)] public uint cbSize;
        [FieldOffset(4)] public uint dwType;
        [FieldOffset(8)] public RID_DEVICE_INFO_MOUSE mouse;
        [FieldOffset(8)] public RID_DEVICE_INFO_KEYBOARD keyboard;
        [FieldOffset(8)] public RID_DEVICE_INFO_HID hid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RID_DEVICE_INFO_MOUSE {
        public uint dwId;
        public uint dwNumberOfButtons;
        public uint dwSampleRate;
        public int fHasHorizontalWheel;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RID_DEVICE_INFO_KEYBOARD {
        public uint dwType;
        public uint dwSubType;
        public uint dwKeyboardMode;
        public uint dwNumberOfFunctionKeys;
        public uint dwNumberOfIndicators;
        public uint dwNumberOfKeysTotal;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RID_DEVICE_INFO_HID {
        public uint dwVendorId;
        public uint dwProductId;
        public uint dwVersionNumber;
        public ushort usUsagePage;
        public ushort usUsage;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetRawInputDeviceList([In, Out] RAWINPUTDEVICELIST[] pRawInputDeviceList, ref uint puiNumDevices, uint cbSize);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern uint GetRawInputDeviceInfoW(IntPtr hDevice, uint uiCommand, IntPtr pData, ref uint pcbSize);

    [DllImport("user32.dll")]
    public static extern IntPtr GetKeyboardLayout(uint idThread);

    public const uint RIDI_DEVICEINFO = 0x2000000b;
    public const uint RIDI_DEVICENAME = 0x20000007;

    public class DeviceReport {
        public string DeviceId { get; set; }
        public string DeviceType { get; set; }
        public string RawPath { get; set; }
        public uint TotalKeys { get; set; }
        public uint FunctionKeys { get; set; }
        public uint NumberOfButtons { get; set; }
        public bool HasHorizontalWheel { get; set; }
        public string RecommendedProfile { get; set; }
        public bool HasNumPad { get; set; }
    }

    public static List<DeviceReport> Probe() {
        var results = new List<DeviceReport>();
        uint numDevs = 0;
        uint structSize = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
        GetRawInputDeviceList(null, ref numDevs, structSize);
        if (numDevs == 0) return results;

        var devs = new RAWINPUTDEVICELIST[numDevs];
        GetRawInputDeviceList(devs, ref numDevs, structSize);

        foreach (var dev in devs) {
            uint nameSize = 0;
            GetRawInputDeviceInfoW(dev.hDevice, RIDI_DEVICENAME, IntPtr.Zero, ref nameSize);
            string name = "Unknown";
            if (nameSize > 0) {
                IntPtr pName = Marshal.AllocHGlobal((int)nameSize * 2);
                GetRawInputDeviceInfoW(dev.hDevice, RIDI_DEVICENAME, pName, ref nameSize);
                name = Marshal.PtrToStringUni(pName) ?? "Unknown";
                Marshal.FreeHGlobal(pName);
            }

            uint infoSize = (uint)Marshal.SizeOf(typeof(RID_DEVICE_INFO));
            IntPtr pInfo = Marshal.AllocHGlobal((int)infoSize);
            Marshal.WriteInt32(pInfo, 0, (int)infoSize);
            uint ret = GetRawInputDeviceInfoW(dev.hDevice, RIDI_DEVICEINFO, pInfo, ref infoSize);
            if (ret != unchecked((uint)-1)) {
                var info = (RID_DEVICE_INFO)Marshal.PtrToStructure(pInfo, typeof(RID_DEVICE_INFO));
                if (dev.dwType == 0) { // Mouse
                    var rep = new DeviceReport {
                        DeviceId = "MS_" + dev.hDevice,
                        DeviceType = "Mouse",
                        RawPath = name,
                        NumberOfButtons = info.mouse.dwNumberOfButtons,
                        HasHorizontalWheel = info.mouse.fHasHorizontalWheel != 0,
                        RecommendedProfile = info.mouse.dwNumberOfButtons >= 6 ? "Gaming8Button" : (info.mouse.dwNumberOfButtons == 5 ? "Ergonomic5Button" : "Standard3Button")
                    };
                    results.Add(rep);
                } else if (dev.dwType == 1) { // Keyboard
                    bool isInternal = name.IndexOf("ACPI", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hasNumpad = info.keyboard.dwNumberOfKeysTotal >= 104;
                    string profile = isInternal 
                        ? (hasNumpad ? "FullLaptop96 (Flush NumPad)" : "CompactLaptop75") 
                        : (info.keyboard.dwNumberOfKeysTotal <= 87 && info.keyboard.dwNumberOfKeysTotal > 0 ? "Tenkeyless87" : "FullDesktop100");

                    var rep = new DeviceReport {
                        DeviceId = "KB_" + dev.hDevice,
                        DeviceType = "Keyboard",
                        RawPath = name,
                        TotalKeys = info.keyboard.dwNumberOfKeysTotal,
                        FunctionKeys = info.keyboard.dwNumberOfFunctionKeys,
                        HasNumPad = hasNumpad,
                        RecommendedProfile = profile
                    };
                    results.Add(rep);
                } else if (dev.dwType == 2) { // Digitizer / Precision Touchpad
                    if (info.hid.usUsagePage == 0x0D || name.IndexOf("touchpad", StringComparison.OrdinalIgnoreCase) >= 0) {
                        var rep = new DeviceReport {
                            DeviceId = "TP_" + dev.hDevice,
                            DeviceType = "Trackpad",
                            RawPath = name,
                            RecommendedProfile = "PrecisionClickpad"
                        };
                        results.Add(rep);
                    }
                }
            }
            Marshal.FreeHGlobal(pInfo);
        }
        return results;
    }
}
'@

$devices = [RawInputProbe]::Probe()

Write-Host "Detected $($devices.Count) Input Devices:" -ForegroundColor Green
$devices | Format-Table DeviceType, DeviceId, RecommendedProfile, HasNumPad, NumberOfButtons -AutoSize

$outputPath = "$PSScriptRoot\..\dist\hardware_detection_report.json"
$devices | ConvertTo-Json -Depth 4 | Set-Content $outputPath -Encoding utf8
Write-Host "Detailed report exported to: $outputPath" -ForegroundColor Cyan
