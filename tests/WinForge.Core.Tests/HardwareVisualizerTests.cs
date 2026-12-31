using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using WinForge.Core.Input;
using WinForge.Core.Input.Catalog;
using Xunit;

namespace WinForge.Core.Tests;

public class HardwareVisualizerTests : IDisposable
{
    private readonly string _testProfileDir;

    public HardwareVisualizerTests()
    {
        _testProfileDir = Path.Combine(Path.GetTempPath(), $"WinForge_CatalogTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testProfileDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testProfileDir))
            {
                Directory.Delete(_testProfileDir, true);
            }
        }
        catch { }
    }

    [Fact]
    public void UniversalKeyCatalog_ContainsOver150UniqueKeys()
    {
        var keys = UniversalKeyCatalog.AllKeys;
        Assert.NotNull(keys);
        Assert.True(keys.Count >= 150, $"Expected >= 150 keys in universal catalog, found {keys.Count}");

        // Assert no duplicate KeyIds
        var duplicateIds = keys.GroupBy(k => k.KeyId).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(duplicateIds);
    }

    [Fact]
    public void UniversalKeyCatalog_ContainsWindowsSpecificAndModernKeys()
    {
        Assert.NotNull(UniversalKeyCatalog.FindById("Copilot"));
        Assert.NotNull(UniversalKeyCatalog.FindById("VK_COPILOT"));
        Assert.NotNull(UniversalKeyCatalog.FindById("SnippingTool"));
        Assert.NotNull(UniversalKeyCatalog.FindById("EmojiPicker"));
        Assert.NotNull(UniversalKeyCatalog.FindById("Calculator"));
        Assert.NotNull(UniversalKeyCatalog.FindById("LWin"));
        Assert.NotNull(UniversalKeyCatalog.FindById("RWin"));
        Assert.NotNull(UniversalKeyCatalog.FindById("Apps"));
        Assert.NotNull(UniversalKeyCatalog.FindById("F13"));
        Assert.NotNull(UniversalKeyCatalog.FindById("F24"));
    }

    [Fact]
    public void UniversalKeyCatalog_LookupsWorkAccurately()
    {
        // VK_ESCAPE = 0x1B
        var esc = UniversalKeyCatalog.FindByVk(0x1B);
        Assert.NotNull(esc);
        Assert.Equal("VK_ESCAPE", esc.KeyId);

        // VK_SPACE = 0x20
        var space = UniversalKeyCatalog.FindByVk(0x20);
        Assert.NotNull(space);
        Assert.Equal("VK_SPACE", space.KeyId);

        // VK_RETURN = 0x0D
        var enter = UniversalKeyCatalog.FindByVk(0x0D);
        Assert.NotNull(enter);
        Assert.Equal("VK_RETURN", enter.KeyId);
    }

    [Fact]
    public void ModularKeyboardLayoutBuilder_FullLaptop96_HasNumPadAndCondensedLayout()
    {
        var keys = ModularKeyboardLayoutBuilder.BuildLayout(
            KeyboardLayoutProfile.FullLaptop96,
            NumPadStyle.LaptopCondensed,
            hasCopilot: true,
            isIso: false);

        Assert.NotNull(keys);
        Assert.NotEmpty(keys);

        // Should contain numpad keys and copilot
        Assert.Contains(keys, k => k.KeyId == "VK_NUMPAD5");
        Assert.Contains(keys, k => k.KeyId == "VK_NUMPAD_ENTER");
        Assert.Contains(keys, k => k.KeyId == "VK_NUMPAD0");
        Assert.Contains(keys, k => k.KeyId == "VK_BACK");
        Assert.Contains(keys, k => k.KeyId == "VK_COPILOT");

        // Dell G15 / 96% Laptop: Arrows integrated into alpha block, NO separate desktop Nav cluster
        Assert.Contains(keys, k => k.KeyId == "VK_UP" && k.PhysicalBlock == "Alpha");
        Assert.Contains(keys, k => k.KeyId == "VK_LEFT" && k.PhysicalBlock == "Alpha");
        Assert.Contains(keys, k => k.KeyId == "VK_DOWN" && k.PhysicalBlock == "Alpha");
        Assert.Contains(keys, k => k.KeyId == "VK_RIGHT" && k.PhysicalBlock == "Alpha");
        Assert.DoesNotContain(keys, k => k.PhysicalBlock == "Nav");
    }

    [Fact]
    public void ModularKeyboardLayoutBuilder_CompactLaptop75_HasNoNumPad()
    {
        var keys = ModularKeyboardLayoutBuilder.BuildLayout(
            KeyboardLayoutProfile.CompactLaptop75,
            NumPadStyle.None,
            hasCopilot: false,
            isIso: false);

        Assert.NotNull(keys);
        Assert.NotEmpty(keys);

        Assert.DoesNotContain(keys, k => k.KeyId == "VK_NUMPAD5");
        Assert.DoesNotContain(keys, k => k.KeyId == "VK_NUMPAD_ENTER");
        Assert.Contains(keys, k => k.KeyId == "VK_F12");
        Assert.Contains(keys, k => k.KeyId == "VK_SPACE");
    }

    [Fact]
    public void ModularKeyboardLayoutBuilder_Minimal60_HasNoFRow()
    {
        var keys = ModularKeyboardLayoutBuilder.BuildLayout(
            KeyboardLayoutProfile.Minimal60,
            NumPadStyle.None,
            hasCopilot: false,
            isIso: false);

        Assert.NotNull(keys);
        Assert.DoesNotContain(keys, k => k.KeyId == "VK_F1");
        Assert.DoesNotContain(keys, k => k.KeyId == "VK_F12");
        Assert.Contains(keys, k => k.KeyId == "VK_OEM_3");
    }

    [Fact]
    public void ModularMouseLayoutBuilder_GeneratesExpectedProfiles()
    {
        var standard = ModularMouseLayoutBuilder.BuildMouseButtons(MouseLayoutProfile.Standard3Button);
        Assert.True(standard.Count >= 3);

        var productivity = ModularMouseLayoutBuilder.BuildMouseButtons(MouseLayoutProfile.Ergonomic5Button);
        Assert.True(productivity.Count >= 5);
        Assert.Contains(productivity, b => b.ButtonId == "Thumb1");
        Assert.Contains(productivity, b => b.ButtonId == "Thumb2");

        var gaming = ModularMouseLayoutBuilder.BuildMouseButtons(MouseLayoutProfile.Gaming8Button);
        Assert.True(gaming.Count >= 8);
        Assert.Contains(gaming, b => b.ButtonId == "Thumb3");
        Assert.Contains(gaming, b => b.ButtonId == "Dpi");
    }

    [Fact]
    public void TrackpadLayoutBuilder_BuildsStandardGestures()
    {
        var gestures = TrackpadLayoutBuilder.BuildGestures();
        Assert.NotNull(gestures);
        Assert.True(gestures.Count >= 7);

        Assert.Contains(gestures, g => g.GestureId == "Scroll2F");
        Assert.Contains(gestures, g => g.GestureId == "Swipe3F");
        Assert.Contains(gestures, g => g.GestureId == "Swipe4F");
    }

    [Fact]
    public void HardwareDeviceProbe_InfersLayoutsAccurately()
    {
        // Laptop internal keyboard with numpad (>= 104 keys)
        var laptopWithNumpad = new InputDeviceItem
        {
            Id = @"\\?\ACPI#PNP0303#4&2f111#0#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}",
            Name = "Standard PS/2 Keyboard",
            DeviceType = InputDeviceType.Keyboard
        };
        var kbResult = HardwareDeviceProbe.ProbeDevice(laptopWithNumpad, dwNumberOfKeysTotal: 104);
        Assert.Equal(KeyboardLayoutProfile.FullLaptop96, kbResult.RecommendedKeyboardProfile);
        Assert.Equal(NumPadStyle.LaptopCondensed, kbResult.RecommendedNumPadStyle);

        // Desktop keyboard with 87 keys (Tenkeyless)
        var desktopTkl = new InputDeviceItem
        {
            Id = @"\\?\HID#VID_046D&PID_C31C#6&29871#0",
            Name = "USB Gaming Keyboard",
            DeviceType = InputDeviceType.Keyboard
        };
        var tklResult = HardwareDeviceProbe.ProbeDevice(desktopTkl, dwNumberOfKeysTotal: 87);
        Assert.Equal(KeyboardLayoutProfile.Tenkeyless87, tklResult.RecommendedKeyboardProfile);

        // Mouse with 5 buttons
        var fiveBtnMouse = new InputDeviceItem
        {
            Id = @"\\?\HID#VID_046D&PID_C52B",
            Name = "Ergonomic Optical Mouse",
            DeviceType = InputDeviceType.Mouse
        };
        var mouseResult = HardwareDeviceProbe.ProbeDevice(fiveBtnMouse, dwNumberOfButtons: 5);
        Assert.Equal(MouseLayoutProfile.Ergonomic5Button, mouseResult.RecommendedMouseProfile);
    }

    [Fact]
    public async Task KeyCatalogStorage_SavesAndLoadsProfilesCorrectly()
    {
        var storage = new KeyCatalogStorage(_testProfileDir);
        var initial = await storage.GetProfileAsync("test-device-1", "Test Device");
        Assert.NotNull(initial);

        initial.DisabledKeyIds.Add("VK_CAPITAL");
        initial.DisabledKeyIds.Add("VK_LWIN");
        await storage.SaveProfileAsync(initial);

        // Create a new storage instance pointing to same directory to verify disk persistence
        var storage2 = new KeyCatalogStorage(_testProfileDir);
        var reloaded = await storage2.GetProfileAsync("test-device-1", "Test Device");
        Assert.Contains("VK_CAPITAL", reloaded.DisabledKeyIds);
        Assert.Contains("VK_LWIN", reloaded.DisabledKeyIds);

        // Remove Caps Lock and verify
        reloaded.DisabledKeyIds.Remove("VK_CAPITAL");
        await storage2.SaveProfileAsync(reloaded);

        var reloaded2 = await storage2.GetProfileAsync("test-device-1", "Test Device");
        Assert.DoesNotContain("VK_CAPITAL", reloaded2.DisabledKeyIds);
        Assert.Contains("VK_LWIN", reloaded2.DisabledKeyIds);
    }

    [Fact]
    public async Task InputHookService_TogglesDisabledKeysAndAdaptiveLayout()
    {
        var storage = new KeyCatalogStorage(_testProfileDir);
        var hookService = new InputHookService(storage);
        const string devId = "DEV_TEST_KB";

        // Toggle disable Caps Lock
        var res1 = await hookService.ToggleKeyDisabledAsync(devId, "VK_CAPITAL");
        Assert.True(res1.Success);
        Assert.Contains("Disabled", res1.Message);

        var layout1 = await hookService.GetAdaptiveLayoutAsync(devId);
        var capsKey = layout1.Keys.FirstOrDefault(k => k.KeyId == "VK_CAPITAL");
        Assert.NotNull(capsKey);
        Assert.True(capsKey.IsDisabled);
        Assert.Equal("🔒", capsKey.StatusBadge);

        // Toggle back to active
        var res2 = await hookService.ToggleKeyDisabledAsync(devId, "VK_CAPITAL");
        Assert.True(res2.Success);
        Assert.Contains("Active", res2.Message);

        var layout2 = await hookService.GetAdaptiveLayoutAsync(devId);
        var capsKey2 = layout2.Keys.FirstOrDefault(k => k.KeyId == "VK_CAPITAL");
        Assert.NotNull(capsKey2);
        Assert.False(capsKey2.IsDisabled);
        Assert.Equal(string.Empty, capsKey2.StatusBadge);

        // Toggle mouse button
        var mRes1 = await hookService.ToggleMouseButtonDisabledAsync(devId, "Right");
        Assert.True(mRes1.Success);
        var layoutMouse = await hookService.GetAdaptiveLayoutAsync(devId);
        var rightBtn = layoutMouse.MouseButtons.FirstOrDefault(b => b.ButtonId == "Right");
        Assert.NotNull(rightBtn);
        Assert.True(rightBtn.IsDisabled);

        // Toggle gesture
        var gRes1 = await hookService.ToggleGestureDisabledAsync(devId, "Swipe3F");
        Assert.True(gRes1.Success);
        var layoutTrackpad = await hookService.GetAdaptiveLayoutAsync(devId);
        var swipe3 = layoutTrackpad.Gestures.FirstOrDefault(g => g.GestureId == "Swipe3F");
        Assert.NotNull(swipe3);
        Assert.True(swipe3.IsDisabled);
    }

    [Fact]
    public async Task InputHookService_GetConnectedInputDevices_ReturnsLiveHardwareWithoutThrowing()
    {
        var storage = new KeyCatalogStorage(_testProfileDir);
        var hookService = new InputHookService(storage);

        var devices = hookService.GetConnectedInputDevices();
        Assert.NotNull(devices);
        Assert.NotEmpty(devices);

        foreach (var dev in devices)
        {
            Assert.False(string.IsNullOrWhiteSpace(dev.Id));
            Assert.False(string.IsNullOrWhiteSpace(dev.Name));

            var layout = await hookService.GetAdaptiveLayoutAsync(dev.Id);
            Assert.NotNull(layout);
            Assert.NotNull(layout.Keys);
            Assert.NotNull(layout.MouseButtons);
            Assert.NotNull(layout.Gestures);
        }
    }

    [Fact]
    public void InputHookService_GeneratesStableDeviceIdsDeterministically()
    {
        const string acpiPath = @"\\?\ACPI#DLLK0A71#4&97296a2&0#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}";
        const string usbPath = @"\\?\HID#VID_04CA&PID_00BD&MI_00#7&2b84c24&0&0000#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}";

        var id1 = InputHookService.GenerateStableDeviceId(acpiPath, InputDeviceType.Keyboard, 1);
        var id2 = InputHookService.GenerateStableDeviceId(acpiPath, InputDeviceType.Keyboard, 1);

        Assert.Equal(id1, id2);
        Assert.StartsWith("KB_ACPI_", id1);

        var usbId = InputHookService.GenerateStableDeviceId(usbPath, InputDeviceType.Keyboard, 2);
        Assert.StartsWith("KB_VID_04CA_PID_00BD_", usbId);
        Assert.NotEqual(id1, usbId);
    }

    [Fact]
    public async Task InputHookService_PerDeviceKeyIsolation_DoesNotBlockOtherKeyboards()
    {
        var storage = new KeyCatalogStorage(_testProfileDir);
        var hookService = new InputHookService(storage);

        const string devLaptop = "KB_ACPI_DLLK0A71_TEST";
        const string devUsb = "KB_VID_04CA_PID_00BD_TEST";

        // Block Caps Lock on laptop keyboard
        var res = await hookService.ToggleKeyDisabledAsync(devLaptop, "VK_CAPITAL");
        Assert.True(res.Success);

        // Load layouts for both devices
        var layoutLaptop = await hookService.GetAdaptiveLayoutAsync(devLaptop);
        var layoutUsb = await hookService.GetAdaptiveLayoutAsync(devUsb);

        // Laptop should have Caps Lock disabled
        var laptopCaps = layoutLaptop.Keys.FirstOrDefault(k => k.KeyId == "VK_CAPITAL");
        Assert.NotNull(laptopCaps);
        Assert.True(laptopCaps.IsDisabled);

        // External USB keyboard MUST NOT have Caps Lock disabled
        var usbCaps = layoutUsb.Keys.FirstOrDefault(k => k.KeyId == "VK_CAPITAL");
        Assert.NotNull(usbCaps);
        Assert.False(usbCaps.IsDisabled);
    }

    [Fact]
    public async Task InputHookService_MultiKeyboardAlternating_DoesNotLeakLockedKeyOnFirstPress()
    {
        var storage = new KeyCatalogStorage(_testProfileDir);
        var hookService = new InputHookService(storage);

        const string dev1 = "KB_ACPI_DLLK0A71_1";
        const string dev2 = "KB_VID_04CA_PID_00BD_2";

        // Lock 'A' key on Keyboard 1 only
        await hookService.ToggleKeyDisabledAsync(dev1, "VK_A");

        var profile1 = await hookService.GetAdaptiveLayoutAsync(dev1);
        var profile2 = await hookService.GetAdaptiveLayoutAsync(dev2);

        // Assert Keyboard 1 has VK_A locked
        var key1A = profile1.Keys.FirstOrDefault(k => k.KeyId == "VK_A");
        Assert.NotNull(key1A);
        Assert.True(key1A.IsDisabled);

        // Assert Keyboard 2 has VK_A active/enabled
        var key2A = profile2.Keys.FirstOrDefault(k => k.KeyId == "VK_A");
        Assert.NotNull(key2A);
        Assert.False(key2A.IsDisabled);

        // When switching active device to Keyboard 2 and back to Keyboard 1,
        // Keyboard 1 retains its lock on the very first read
        var recheckDev1 = await hookService.GetAdaptiveLayoutAsync(dev1);
        var recheckKey1A = recheckDev1.Keys.FirstOrDefault(k => k.KeyId == "VK_A");
        Assert.NotNull(recheckKey1A);
        Assert.True(recheckKey1A.IsDisabled);
    }

    [Fact]
    public async Task KeyCatalogStorage_MigratesLegacyTransientProfiles()
    {
        var storageDir = Path.Combine(_testProfileDir, "MigrationSub");
        Directory.CreateDirectory(storageDir);

        // Write a legacy transient profile: KB_65599.json
        var legacyJson = """
        {
          "DeviceId": "KB_65599",
          "DeviceName": "Built-in Hardware (ACPI) Keyboard #3",
          "DisabledKeyIds": ["VK_NUMPAD7", "VK_CAPITAL"]
        }
        """;
        await File.WriteAllTextAsync(Path.Combine(storageDir, "KB_65599.json"), legacyJson);

        var storage = new KeyCatalogStorage(storageDir);
        const string stableId = "KB_ACPI_DLLK0A71_MIGRATED";

        // Query by stable ID and matching device name
        var profile = await storage.GetProfileAsync(stableId, "Built-in Hardware (ACPI) Keyboard #3");

        Assert.Equal(stableId, profile.DeviceId);
        Assert.Contains("VK_NUMPAD7", profile.DisabledKeyIds);
        Assert.Contains("VK_CAPITAL", profile.DisabledKeyIds);

        // Verify migrated file exists on disk
        Assert.True(File.Exists(Path.Combine(storageDir, $"{stableId}.json")));
        // Old transient file should be deleted
        Assert.False(File.Exists(Path.Combine(storageDir, "KB_65599.json")));
    }

    [Fact]
    public async Task KeyDiscoverySession_DeducesOptimalLayout_ForLaptopHardwareWithNumPad()
    {
        var storage = new KeyCatalogStorage(_testProfileDir);
        const string deviceId = "KB_ACPI_DLLK0A71_TEST";
        const string deviceName = "Dell G15 Internal Keyboard";

        var session = new KeyDiscoverySession(deviceId, deviceName, storage);
        session.Start();

        // Simulate probing laptop physical keys including NumPad
        session.ProcessKeyInput(0x41, 0x1E, false); // 'A'
        session.ProcessKeyInput(0x60, 0x52, false); // NumPad 0
        session.ProcessKeyInput(0x67, 0x47, false); // NumPad 7
        session.ProcessKeyInput(0x26, 0x48, true);  // Up Arrow

        var profile = await session.CompleteAndSaveAsync(KeyboardLayoutProfile.FullDesktop100, NumPadStyle.DesktopSeparated);

        // Should automatically adapt to FullLaptop96 and LaptopCondensed
        Assert.Equal(KeyboardLayoutProfile.FullLaptop96, profile.PreferredKeyboardProfile);
        Assert.Equal(NumPadStyle.LaptopCondensed, profile.PreferredNumPadStyle);
        Assert.Contains("VK_A", profile.VerifiedKeyIds);
        Assert.Contains("VK_NUMPAD0", profile.VerifiedKeyIds);
        Assert.Contains("VK_NUMPAD7", profile.VerifiedKeyIds);
    }

    [Fact]
    public async Task KeyDiscoverySession_DeducesOptimalLayout_ForDesktopHardwareWithNavCluster()
    {
        var storage = new KeyCatalogStorage(_testProfileDir);
        const string deviceId = "KB_VID_046D_PID_C31C_TEST";
        const string deviceName = "External Desktop Keyboard";

        var session = new KeyDiscoverySession(deviceId, deviceName, storage);
        session.Start();

        // Simulate probing desktop keys with desktop nav cluster and numpad
        session.ProcessKeyInput(0x41, 0x1E, false); // 'A'
        session.ProcessKeyInput(0x91, 0x46, false); // Scroll Lock (VK_SCROLL)
        session.ProcessKeyInput(0x60, 0x52, false); // NumPad 0

        var profile = await session.CompleteAndSaveAsync(KeyboardLayoutProfile.FullLaptop96, NumPadStyle.LaptopCondensed);

        // Should automatically adapt to FullDesktop100 and DesktopSeparated
        Assert.Equal(KeyboardLayoutProfile.FullDesktop100, profile.PreferredKeyboardProfile);
        Assert.Equal(NumPadStyle.DesktopSeparated, profile.PreferredNumPadStyle);
    }

    [Fact]
    public async Task KeyDiscoverySession_DeducesOptimalLayout_ForIsoAndCopilot()
    {
        var storage = new KeyCatalogStorage(_testProfileDir);
        const string deviceId = "KB_ACPI_ISO_TEST";
        const string deviceName = "European Laptop Keyboard";

        var session = new KeyDiscoverySession(deviceId, deviceName, storage);
        session.Start();

        // Simulate ISO key VK_OEM_102 and VK_COPILOT
        session.ProcessKeyInput(0xE2, 0x56, false); // VK_OEM_102
        session.ProcessKeyInput(0x86, 0x6E, true);  // VK_COPILOT

        var profile = await session.CompleteAndSaveAsync(KeyboardLayoutProfile.FullLaptop96, NumPadStyle.LaptopCondensed);

        Assert.True(profile.IsIsoLayout);
        Assert.True(profile.HasCopilotKey);
    }

    [Fact]
    public void HardwareDeviceProbe_DetectsDellG15_101Keys_AsFullLaptop96()
    {
        var dellG15 = new InputDeviceItem
        {
            Id = @"\\?\ACPI#DLLK0A71#4&97296a2&0#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}",
            Name = "Standard PS/2 Keyboard",
            DeviceType = InputDeviceType.Keyboard,
            TotalReportedKeys = 101
        };

        var result = HardwareDeviceProbe.ProbeDevice(dellG15);
        Assert.Equal(KeyboardLayoutProfile.FullLaptop96, result.RecommendedKeyboardProfile);
        Assert.Equal(NumPadStyle.LaptopCondensed, result.RecommendedNumPadStyle);
    }
}


