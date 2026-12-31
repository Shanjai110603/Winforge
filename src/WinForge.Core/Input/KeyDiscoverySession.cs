using WinForge.Core.Input.Catalog;

namespace WinForge.Core.Input;

public class KeyDiscoverySession
{
    private readonly string _deviceId;
    private readonly string _deviceName;
    private readonly IKeyCatalogStorage _storage;
    private readonly HashSet<string> _discoveredKeys = new(StringComparer.OrdinalIgnoreCase);

    public event Action<CatalogKeyDefinition>? KeyDiscovered;
    public event Action? NumPadDiscovered;

    public bool IsActive { get; private set; }
    public bool HasNumPadDiscovered { get; private set; }
    public bool HasDesktopNavDiscovered { get; private set; }
    public bool HasIsoDiscovered { get; private set; }
    public bool HasCopilotDiscovered { get; private set; }
    public bool HasFunctionRowDiscovered { get; private set; }
    public IReadOnlyCollection<string> DiscoveredKeys => _discoveredKeys;

    public KeyDiscoverySession(string deviceId, string deviceName, IKeyCatalogStorage storage)
    {
        _deviceId = deviceId;
        _deviceName = deviceName;
        _storage = storage;
    }

    public void Start()
    {
        IsActive = true;
        _discoveredKeys.Clear();
        HasNumPadDiscovered = false;
        HasDesktopNavDiscovered = false;
        HasIsoDiscovered = false;
        HasCopilotDiscovered = false;
        HasFunctionRowDiscovered = false;
    }

    public void ProcessKeyInput(uint virtualKey, ushort scanCode, bool isExtended)
    {
        if (!IsActive) return;

        var catalogKey = UniversalKeyCatalog.GetByVirtualKey(virtualKey);
        if (catalogKey == null) return;

        // Extended Enter check (Numpad Enter vs Main Enter)
        if (virtualKey == 0x0D && isExtended)
        {
            catalogKey = UniversalKeyCatalog.GetByKeyId("VK_NUMPAD_ENTER") ?? catalogKey;
        }

        // Modern Windows Copilot Key emits F23 (0x86) with scan code 0x6E
        if (virtualKey == 0x86 || scanCode == 0x6E || string.Equals(catalogKey.KeyId, "VK_COPILOT", StringComparison.OrdinalIgnoreCase))
        {
            catalogKey = UniversalKeyCatalog.GetByKeyId("VK_COPILOT") ?? catalogKey;
            HasCopilotDiscovered = true;
        }

        bool isNew = _discoveredKeys.Add(catalogKey.KeyId);

        if (catalogKey.Category == KeyCategory.NumberPad && !HasNumPadDiscovered)
        {
            HasNumPadDiscovered = true;
            NumPadDiscovered?.Invoke();
        }

        if (catalogKey.KeyId is "VK_SCROLL" or "VK_PAUSE" or "VK_INSERT")
        {
            HasDesktopNavDiscovered = true;
        }

        if (catalogKey.KeyId == "VK_OEM_102")
        {
            HasIsoDiscovered = true;
        }

        if (catalogKey.KeyId == "VK_COPILOT")
        {
            HasCopilotDiscovered = true;
        }

        if (catalogKey.Category == KeyCategory.Function)
        {
            HasFunctionRowDiscovered = true;
        }

        if (isNew)
        {
            KeyDiscovered?.Invoke(catalogKey);
        }
    }

    public (KeyboardLayoutProfile profile, NumPadStyle numPadStyle) DeduceOptimalLayout(KeyboardLayoutProfile fallbackProfile, NumPadStyle fallbackNumPad)
    {
        bool isInternalLaptop = _deviceId.Contains("ACPI", StringComparison.OrdinalIgnoreCase) ||
                               _deviceName.Contains("Internal", StringComparison.OrdinalIgnoreCase) ||
                               _deviceName.Contains("PS/2", StringComparison.OrdinalIgnoreCase) ||
                               _deviceName.Contains("Laptop", StringComparison.OrdinalIgnoreCase);

        if (HasNumPadDiscovered)
        {
            if (isInternalLaptop || !HasDesktopNavDiscovered)
            {
                return (KeyboardLayoutProfile.FullLaptop96, NumPadStyle.LaptopCondensed);
            }
            return (KeyboardLayoutProfile.FullDesktop100, NumPadStyle.DesktopSeparated);
        }
        else if (HasDesktopNavDiscovered)
        {
            return (KeyboardLayoutProfile.Tenkeyless87, NumPadStyle.None);
        }
        else if (HasFunctionRowDiscovered)
        {
            return (KeyboardLayoutProfile.CompactLaptop75, NumPadStyle.None);
        }
        else if (_discoveredKeys.Count > 0)
        {
            return (KeyboardLayoutProfile.Minimal60, NumPadStyle.None);
        }

        return (fallbackProfile, fallbackNumPad);
    }

    public async Task<DeviceCalibratedProfile> CompleteAndSaveAsync(KeyboardLayoutProfile profile, NumPadStyle numPadStyle)
    {
        IsActive = false;

        var savedProfile = await _storage.GetProfileAsync(_deviceId, _deviceName);
        foreach (var keyId in _discoveredKeys)
        {
            savedProfile.VerifiedKeyIds.Add(keyId);
        }

        // Dynamically deduce and auto-adapt optimal keyboard profile from physically verified keys
        var (optimalProfile, optimalNumPad) = DeduceOptimalLayout(profile, numPadStyle);

        savedProfile.PreferredKeyboardProfile = optimalProfile;
        savedProfile.PreferredNumPadStyle = optimalNumPad;
        if (HasIsoDiscovered) savedProfile.IsIsoLayout = true;
        if (HasCopilotDiscovered) savedProfile.HasCopilotKey = true;
        savedProfile.LastCalibratedUtc = DateTime.UtcNow;

        await _storage.SaveProfileAsync(savedProfile);
        return savedProfile;
    }

    public void Cancel()
    {
        IsActive = false;
    }
}
