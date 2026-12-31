namespace WinForge.Core.Input.Catalog;

public static class UniversalKeyCatalog
{
    private static readonly List<CatalogKeyDefinition> _allKeys = new();
    private static readonly Dictionary<string, CatalogKeyDefinition> _byId = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<uint, CatalogKeyDefinition> _byVk = new();

    static UniversalKeyCatalog()
    {
        RegisterAllKeys();
    }

    public static IReadOnlyList<CatalogKeyDefinition> AllKeys => _allKeys;

    public static CatalogKeyDefinition? GetByKeyId(string keyId)
    {
        if (_byId.TryGetValue(keyId, out var def)) return def;

        if (keyId.StartsWith("VK_", StringComparison.OrdinalIgnoreCase))
        {
            var stripped = keyId.Substring(3);
            if (_byId.TryGetValue(stripped, out def)) return def;
        }
        else
        {
            var withVk = "VK_" + keyId;
            if (_byId.TryGetValue(withVk, out def)) return def;
        }

        var aliasMatch = keyId.ToLowerInvariant() switch
        {
            "caps_lock" or "capslock" => "VK_CAPITAL",
            "space" => "VK_SPACE",
            "escape" or "esc" => "VK_ESCAPE",
            "enter" or "return" => "VK_RETURN",
            "backspace" or "back" => "VK_BACK",
            "lwin" or "win" or "leftwin" => "VK_LWIN",
            "rwin" or "rightwin" => "VK_RWIN",
            "apps" or "menu" => "VK_APPS",
            "copilot" => "VK_COPILOT",
            "office" => "VK_OFFICE",
            "snippingtool" or "snipping_tool" => "VK_SNIPPING_TOOL",
            "emojipicker" or "emoji" => "VK_EMOJI_PICKER",
            "calculator" or "calc" => "VK_CALCULATOR",
            _ => null
        };

        if (aliasMatch != null && _byId.TryGetValue(aliasMatch, out def)) return def;

        return null;
    }

    public static CatalogKeyDefinition? FindById(string keyId) => GetByKeyId(keyId);

    public static CatalogKeyDefinition? GetByVirtualKey(uint vk)
    {
        return _byVk.TryGetValue(vk, out var def) ? def : null;
    }

    public static CatalogKeyDefinition? FindByVk(uint vk) => GetByVirtualKey(vk);

    public static IEnumerable<CatalogKeyDefinition> GetByCategory(KeyCategory category)
    {
        return _allKeys.Where(k => k.Category == category);
    }

    public static IEnumerable<CatalogKeyDefinition> GetByBlock(string physicalBlock)
    {
        return _allKeys.Where(k => k.PhysicalBlock.Equals(physicalBlock, StringComparison.OrdinalIgnoreCase));
    }

    private static void Add(CatalogKeyDefinition key)
    {
        _allKeys.Add(key);
        _byId[key.KeyId] = key;
        _byVk.TryAdd(key.VirtualKey, key);
    }

    private static void RegisterAllKeys()
    {
        #region 1. Function Keys (F1 - F24 + Escape)

        Add(new CatalogKeyDefinition { KeyId = "VK_ESCAPE", VirtualKey = 0x1B, PrimaryScanCode = 0x01, DisplayLabel = "Esc", Category = KeyCategory.Function, PhysicalBlock = "Function", DefaultRow = 0, DefaultColumn = 0, DefaultWidthUnits = 1.0 });
        
        // F1 - F12
        for (int i = 1; i <= 12; i++)
        {
            Add(new CatalogKeyDefinition
            {
                KeyId = $"VK_F{i}",
                VirtualKey = (uint)(0x70 + (i - 1)),
                PrimaryScanCode = (ushort)(0x3B + (i - 1)),
                DisplayLabel = $"F{i}",
                Category = KeyCategory.Function,
                PhysicalBlock = "Function",
                DefaultRow = 0,
                DefaultColumn = i,
                DefaultWidthUnits = 1.0
            });
        }

        // F13 - F24 (Extended Function / Modern Macro / Copilot keys)
        for (int i = 13; i <= 24; i++)
        {
            Add(new CatalogKeyDefinition
            {
                KeyId = $"VK_F{i}",
                VirtualKey = (uint)(0x7C + (i - 13)),
                PrimaryScanCode = (ushort)(0x64 + (i - 13)),
                DisplayLabel = $"F{i}",
                Category = KeyCategory.Function,
                PhysicalBlock = "ExtendedFunction",
                DefaultRow = 0,
                DefaultColumn = i,
                DefaultWidthUnits = 1.0
            });
        }

        #endregion

        #region 2. Alphanumeric Core: Number Row

        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_3", VirtualKey = 0xC0, PrimaryScanCode = 0x29, DisplayLabel = "`", SecondaryLabel = "~", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 0 });
        Add(new CatalogKeyDefinition { KeyId = "VK_1", VirtualKey = 0x31, PrimaryScanCode = 0x02, DisplayLabel = "1", SecondaryLabel = "!", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 1 });
        Add(new CatalogKeyDefinition { KeyId = "VK_2", VirtualKey = 0x32, PrimaryScanCode = 0x03, DisplayLabel = "2", SecondaryLabel = "@", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 2 });
        Add(new CatalogKeyDefinition { KeyId = "VK_3", VirtualKey = 0x33, PrimaryScanCode = 0x04, DisplayLabel = "3", SecondaryLabel = "#", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 3 });
        Add(new CatalogKeyDefinition { KeyId = "VK_4", VirtualKey = 0x34, PrimaryScanCode = 0x05, DisplayLabel = "4", SecondaryLabel = "$", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 4 });
        Add(new CatalogKeyDefinition { KeyId = "VK_5", VirtualKey = 0x35, PrimaryScanCode = 0x06, DisplayLabel = "5", SecondaryLabel = "%", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 5 });
        Add(new CatalogKeyDefinition { KeyId = "VK_6", VirtualKey = 0x36, PrimaryScanCode = 0x07, DisplayLabel = "6", SecondaryLabel = "^", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 6 });
        Add(new CatalogKeyDefinition { KeyId = "VK_7", VirtualKey = 0x37, PrimaryScanCode = 0x08, DisplayLabel = "7", SecondaryLabel = "&", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 7 });
        Add(new CatalogKeyDefinition { KeyId = "VK_8", VirtualKey = 0x38, PrimaryScanCode = 0x09, DisplayLabel = "8", SecondaryLabel = "*", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 8 });
        Add(new CatalogKeyDefinition { KeyId = "VK_9", VirtualKey = 0x39, PrimaryScanCode = 0x0A, DisplayLabel = "9", SecondaryLabel = "(", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 9 });
        Add(new CatalogKeyDefinition { KeyId = "VK_0", VirtualKey = 0x30, PrimaryScanCode = 0x0B, DisplayLabel = "0", SecondaryLabel = ")", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 10 });
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_MINUS", VirtualKey = 0xBD, PrimaryScanCode = 0x0C, DisplayLabel = "-", SecondaryLabel = "_", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 11 });
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_PLUS", VirtualKey = 0xBB, PrimaryScanCode = 0x0D, DisplayLabel = "=", SecondaryLabel = "+", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 12 });
        Add(new CatalogKeyDefinition { KeyId = "VK_BACK", VirtualKey = 0x08, PrimaryScanCode = 0x0E, DisplayLabel = "Backspace", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 1, DefaultColumn = 13, DefaultWidthUnits = 2.0 });

        #endregion

        #region 3. Alphanumeric Core: Tab & QWERTY Row

        Add(new CatalogKeyDefinition { KeyId = "VK_TAB", VirtualKey = 0x09, PrimaryScanCode = 0x0F, DisplayLabel = "Tab", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 2, DefaultColumn = 0, DefaultWidthUnits = 1.5 });
        
        string[] qwerty = { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P" };
        ushort[] qwertyScans = { 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19 };
        for (int i = 0; i < qwerty.Length; i++)
        {
            Add(new CatalogKeyDefinition
            {
                KeyId = $"VK_{qwerty[i]}",
                VirtualKey = (uint)qwerty[i][0],
                PrimaryScanCode = qwertyScans[i],
                DisplayLabel = qwerty[i],
                Category = KeyCategory.Alphanumeric,
                PhysicalBlock = "Alpha",
                DefaultRow = 2,
                DefaultColumn = i + 1
            });
        }
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_4", VirtualKey = 0xDB, PrimaryScanCode = 0x1A, DisplayLabel = "[", SecondaryLabel = "{", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 2, DefaultColumn = 11 });
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_6", VirtualKey = 0xDD, PrimaryScanCode = 0x1B, DisplayLabel = "]", SecondaryLabel = "}", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 2, DefaultColumn = 12 });
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_5", VirtualKey = 0xDC, PrimaryScanCode = 0x2B, DisplayLabel = "\\", SecondaryLabel = "|", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 2, DefaultColumn = 13, DefaultWidthUnits = 1.5 });

        #endregion

        #region 4. Alphanumeric Core: Home Row (Caps Lock & ASDF)

        Add(new CatalogKeyDefinition { KeyId = "VK_CAPITAL", VirtualKey = 0x14, PrimaryScanCode = 0x3A, DisplayLabel = "Caps Lock", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 3, DefaultColumn = 0, DefaultWidthUnits = 1.75 });

        string[] home = { "A", "S", "D", "F", "G", "H", "J", "K", "L" };
        ushort[] homeScans = { 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26 };
        for (int i = 0; i < home.Length; i++)
        {
            Add(new CatalogKeyDefinition
            {
                KeyId = $"VK_{home[i]}",
                VirtualKey = (uint)home[i][0],
                PrimaryScanCode = homeScans[i],
                DisplayLabel = home[i],
                Category = KeyCategory.Alphanumeric,
                PhysicalBlock = "Alpha",
                DefaultRow = 3,
                DefaultColumn = i + 1
            });
        }
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_1", VirtualKey = 0xBA, PrimaryScanCode = 0x27, DisplayLabel = ";", SecondaryLabel = ":", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 3, DefaultColumn = 10 });
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_7", VirtualKey = 0xDE, PrimaryScanCode = 0x28, DisplayLabel = "'", SecondaryLabel = "\"", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 3, DefaultColumn = 11 });
        Add(new CatalogKeyDefinition { KeyId = "VK_RETURN", VirtualKey = 0x0D, PrimaryScanCode = 0x1C, DisplayLabel = "Enter", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 3, DefaultColumn = 12, DefaultWidthUnits = 2.25 });

        #endregion

        #region 5. Alphanumeric Core: Shift Row (ZXCV)

        Add(new CatalogKeyDefinition { KeyId = "VK_LSHIFT", VirtualKey = 0xA0, PrimaryScanCode = 0x2A, DisplayLabel = "Shift", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 4, DefaultColumn = 0, DefaultWidthUnits = 2.25 });
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_102", VirtualKey = 0xE2, PrimaryScanCode = 0x56, DisplayLabel = "\\", SecondaryLabel = "|", Category = KeyCategory.RegionalOem, PhysicalBlock = "Alpha", DefaultRow = 4, DefaultColumn = 1, DefaultWidthUnits = 1.0 }); // ISO extra key

        string[] shiftRow = { "Z", "X", "C", "V", "B", "N", "M" };
        ushort[] shiftScans = { 0x2C, 0x2D, 0x2E, 0x2F, 0x30, 0x31, 0x32 };
        for (int i = 0; i < shiftRow.Length; i++)
        {
            Add(new CatalogKeyDefinition
            {
                KeyId = $"VK_{shiftRow[i]}",
                VirtualKey = (uint)shiftRow[i][0],
                PrimaryScanCode = shiftScans[i],
                DisplayLabel = shiftRow[i],
                Category = KeyCategory.Alphanumeric,
                PhysicalBlock = "Alpha",
                DefaultRow = 4,
                DefaultColumn = i + 2
            });
        }
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_COMMA", VirtualKey = 0xBC, PrimaryScanCode = 0x33, DisplayLabel = ",", SecondaryLabel = "<", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 4, DefaultColumn = 9 });
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_PERIOD", VirtualKey = 0xBE, PrimaryScanCode = 0x34, DisplayLabel = ".", SecondaryLabel = ">", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 4, DefaultColumn = 10 });
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_2", VirtualKey = 0xBF, PrimaryScanCode = 0x35, DisplayLabel = "/", SecondaryLabel = "?", Category = KeyCategory.Alphanumeric, PhysicalBlock = "Alpha", DefaultRow = 4, DefaultColumn = 11 });
        Add(new CatalogKeyDefinition { KeyId = "VK_RSHIFT", VirtualKey = 0xA1, PrimaryScanCode = 0x36, DisplayLabel = "Shift", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 4, DefaultColumn = 12, DefaultWidthUnits = 2.75 });

        #endregion

        #region 6. Bottom Modifier Row (Ctrl, Win, Copilot, Alt, Space)

        Add(new CatalogKeyDefinition { KeyId = "VK_LCONTROL", VirtualKey = 0xA2, PrimaryScanCode = 0x1D, DisplayLabel = "Ctrl", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 5, DefaultColumn = 0, DefaultWidthUnits = 1.25 });
        Add(new CatalogKeyDefinition { KeyId = "VK_LWIN", VirtualKey = 0x5B, PrimaryScanCode = 0x5B, IsExtendedKey = true, DisplayLabel = "Win", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 5, DefaultColumn = 1, DefaultWidthUnits = 1.25 });
        Add(new CatalogKeyDefinition { KeyId = "VK_LMENU", VirtualKey = 0xA4, PrimaryScanCode = 0x38, DisplayLabel = "Alt", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 5, DefaultColumn = 2, DefaultWidthUnits = 1.25 });
        Add(new CatalogKeyDefinition { KeyId = "VK_SPACE", VirtualKey = 0x20, PrimaryScanCode = 0x39, DisplayLabel = "Space", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 5, DefaultColumn = 3, DefaultWidthUnits = 6.25 });
        Add(new CatalogKeyDefinition { KeyId = "VK_RMENU", VirtualKey = 0xA5, PrimaryScanCode = 0x38, IsExtendedKey = true, DisplayLabel = "AltGr", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 5, DefaultColumn = 4, DefaultWidthUnits = 1.25 });
        Add(new CatalogKeyDefinition { KeyId = "VK_RWIN", VirtualKey = 0x5C, PrimaryScanCode = 0x5C, IsExtendedKey = true, DisplayLabel = "Win", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 5, DefaultColumn = 5, DefaultWidthUnits = 1.25 });
        Add(new CatalogKeyDefinition { KeyId = "VK_APPS", VirtualKey = 0x5D, PrimaryScanCode = 0x5D, IsExtendedKey = true, DisplayLabel = "Menu", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 5, DefaultColumn = 6, DefaultWidthUnits = 1.25 });
        Add(new CatalogKeyDefinition { KeyId = "VK_COPILOT", VirtualKey = 0x86, PrimaryScanCode = 0x6E, IsExtendedKey = true, DisplayLabel = "Copilot", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 5, DefaultColumn = 7, DefaultWidthUnits = 1.25 });
        Add(new CatalogKeyDefinition { KeyId = "VK_FN", VirtualKey = 0xFF, PrimaryScanCode = 0x00, DisplayLabel = "Fn", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 5, DefaultColumn = 8, DefaultWidthUnits = 1.0 });
        Add(new CatalogKeyDefinition { KeyId = "VK_RCONTROL", VirtualKey = 0xA3, PrimaryScanCode = 0x1D, IsExtendedKey = true, DisplayLabel = "Ctrl", Category = KeyCategory.Modifiers, PhysicalBlock = "Alpha", DefaultRow = 5, DefaultColumn = 9, DefaultWidthUnits = 1.25 });

        #endregion

        #region 7. Navigation & System Cluster

        Add(new CatalogKeyDefinition { KeyId = "VK_SNAPSHOT", VirtualKey = 0x2C, PrimaryScanCode = 0x37, IsExtendedKey = true, DisplayLabel = "PrtScn", Category = KeyCategory.SystemControl, PhysicalBlock = "Nav", DefaultRow = 0, DefaultColumn = 13 });
        Add(new CatalogKeyDefinition { KeyId = "VK_SCROLL", VirtualKey = 0x91, PrimaryScanCode = 0x46, DisplayLabel = "ScrLk", Category = KeyCategory.SystemControl, PhysicalBlock = "Nav", DefaultRow = 0, DefaultColumn = 14 });
        Add(new CatalogKeyDefinition { KeyId = "VK_PAUSE", VirtualKey = 0x13, PrimaryScanCode = 0x45, DisplayLabel = "Pause", Category = KeyCategory.SystemControl, PhysicalBlock = "Nav", DefaultRow = 0, DefaultColumn = 15 });

        Add(new CatalogKeyDefinition { KeyId = "VK_INSERT", VirtualKey = 0x2D, PrimaryScanCode = 0x52, IsExtendedKey = true, DisplayLabel = "Ins", Category = KeyCategory.Navigation, PhysicalBlock = "Nav", DefaultRow = 1, DefaultColumn = 14 });
        Add(new CatalogKeyDefinition { KeyId = "VK_HOME", VirtualKey = 0x24, PrimaryScanCode = 0x47, IsExtendedKey = true, DisplayLabel = "Home", Category = KeyCategory.Navigation, PhysicalBlock = "Nav", DefaultRow = 1, DefaultColumn = 15 });
        Add(new CatalogKeyDefinition { KeyId = "VK_PRIOR", VirtualKey = 0x21, PrimaryScanCode = 0x49, IsExtendedKey = true, DisplayLabel = "PgUp", Category = KeyCategory.Navigation, PhysicalBlock = "Nav", DefaultRow = 1, DefaultColumn = 16 });

        Add(new CatalogKeyDefinition { KeyId = "VK_DELETE", VirtualKey = 0x2E, PrimaryScanCode = 0x53, IsExtendedKey = true, DisplayLabel = "Del", Category = KeyCategory.Navigation, PhysicalBlock = "Nav", DefaultRow = 2, DefaultColumn = 14 });
        Add(new CatalogKeyDefinition { KeyId = "VK_END", VirtualKey = 0x23, PrimaryScanCode = 0x4F, IsExtendedKey = true, DisplayLabel = "End", Category = KeyCategory.Navigation, PhysicalBlock = "Nav", DefaultRow = 2, DefaultColumn = 15 });
        Add(new CatalogKeyDefinition { KeyId = "VK_NEXT", VirtualKey = 0x22, PrimaryScanCode = 0x51, IsExtendedKey = true, DisplayLabel = "PgDn", Category = KeyCategory.Navigation, PhysicalBlock = "Nav", DefaultRow = 2, DefaultColumn = 16 });

        Add(new CatalogKeyDefinition { KeyId = "VK_UP", VirtualKey = 0x26, PrimaryScanCode = 0x48, IsExtendedKey = true, DisplayLabel = "▲", Category = KeyCategory.Navigation, PhysicalBlock = "Nav", DefaultRow = 4, DefaultColumn = 15 });
        Add(new CatalogKeyDefinition { KeyId = "VK_LEFT", VirtualKey = 0x25, PrimaryScanCode = 0x4B, IsExtendedKey = true, DisplayLabel = "◄", Category = KeyCategory.Navigation, PhysicalBlock = "Nav", DefaultRow = 5, DefaultColumn = 14 });
        Add(new CatalogKeyDefinition { KeyId = "VK_DOWN", VirtualKey = 0x28, PrimaryScanCode = 0x50, IsExtendedKey = true, DisplayLabel = "▼", Category = KeyCategory.Navigation, PhysicalBlock = "Nav", DefaultRow = 5, DefaultColumn = 15 });
        Add(new CatalogKeyDefinition { KeyId = "VK_RIGHT", VirtualKey = 0x27, PrimaryScanCode = 0x4D, IsExtendedKey = true, DisplayLabel = "►", Category = KeyCategory.Navigation, PhysicalBlock = "Nav", DefaultRow = 5, DefaultColumn = 16 });

        #endregion

        #region 8. Number Pad (NumPad 17-Key Block)

        Add(new CatalogKeyDefinition { KeyId = "VK_NUMLOCK", VirtualKey = 0x90, PrimaryScanCode = 0x45, DisplayLabel = "Num", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 1, DefaultColumn = 17 });
        Add(new CatalogKeyDefinition { KeyId = "VK_DIVIDE", VirtualKey = 0x6F, PrimaryScanCode = 0x35, IsExtendedKey = true, DisplayLabel = "/", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 1, DefaultColumn = 18 });
        Add(new CatalogKeyDefinition { KeyId = "VK_MULTIPLY", VirtualKey = 0x6A, PrimaryScanCode = 0x37, DisplayLabel = "*", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 1, DefaultColumn = 19 });
        Add(new CatalogKeyDefinition { KeyId = "VK_SUBTRACT", VirtualKey = 0x6D, PrimaryScanCode = 0x4A, DisplayLabel = "-", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 1, DefaultColumn = 20 });

        Add(new CatalogKeyDefinition { KeyId = "VK_NUMPAD7", VirtualKey = 0x67, PrimaryScanCode = 0x47, DisplayLabel = "7", SecondaryLabel = "Home", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 2, DefaultColumn = 17 });
        Add(new CatalogKeyDefinition { KeyId = "VK_NUMPAD8", VirtualKey = 0x68, PrimaryScanCode = 0x48, DisplayLabel = "8", SecondaryLabel = "▲", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 2, DefaultColumn = 18 });
        Add(new CatalogKeyDefinition { KeyId = "VK_NUMPAD9", VirtualKey = 0x69, PrimaryScanCode = 0x49, DisplayLabel = "9", SecondaryLabel = "PgUp", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 2, DefaultColumn = 19 });
        Add(new CatalogKeyDefinition { KeyId = "VK_ADD", VirtualKey = 0x6B, PrimaryScanCode = 0x4E, DisplayLabel = "+", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 2, DefaultColumn = 20, DefaultWidthUnits = 1.0 });

        Add(new CatalogKeyDefinition { KeyId = "VK_NUMPAD4", VirtualKey = 0x64, PrimaryScanCode = 0x4B, DisplayLabel = "4", SecondaryLabel = "◄", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 3, DefaultColumn = 17 });
        Add(new CatalogKeyDefinition { KeyId = "VK_NUMPAD5", VirtualKey = 0x65, PrimaryScanCode = 0x4C, DisplayLabel = "5", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 3, DefaultColumn = 18 });
        Add(new CatalogKeyDefinition { KeyId = "VK_NUMPAD6", VirtualKey = 0x66, PrimaryScanCode = 0x4D, DisplayLabel = "6", SecondaryLabel = "►", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 3, DefaultColumn = 19 });

        Add(new CatalogKeyDefinition { KeyId = "VK_NUMPAD1", VirtualKey = 0x61, PrimaryScanCode = 0x4F, DisplayLabel = "1", SecondaryLabel = "End", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 4, DefaultColumn = 17 });
        Add(new CatalogKeyDefinition { KeyId = "VK_NUMPAD2", VirtualKey = 0x62, PrimaryScanCode = 0x50, DisplayLabel = "2", SecondaryLabel = "▼", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 4, DefaultColumn = 18 });
        Add(new CatalogKeyDefinition { KeyId = "VK_NUMPAD3", VirtualKey = 0x63, PrimaryScanCode = 0x51, DisplayLabel = "3", SecondaryLabel = "PgDn", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 4, DefaultColumn = 19 });
        Add(new CatalogKeyDefinition { KeyId = "VK_NUMPAD_ENTER", VirtualKey = 0x0D, PrimaryScanCode = 0x1C, IsExtendedKey = true, DisplayLabel = "Enter", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 4, DefaultColumn = 20, DefaultWidthUnits = 1.0 });

        Add(new CatalogKeyDefinition { KeyId = "VK_NUMPAD0", VirtualKey = 0x60, PrimaryScanCode = 0x52, DisplayLabel = "0", SecondaryLabel = "Ins", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 5, DefaultColumn = 17, DefaultWidthUnits = 2.0 });
        Add(new CatalogKeyDefinition { KeyId = "VK_DECIMAL", VirtualKey = 0x6E, PrimaryScanCode = 0x53, DisplayLabel = ".", SecondaryLabel = "Del", Category = KeyCategory.NumberPad, PhysicalBlock = "NumPad", DefaultRow = 5, DefaultColumn = 19 });

        #endregion

        #region 9. Media & Audio Consumer Keys

        Add(new CatalogKeyDefinition { KeyId = "VK_VOLUME_MUTE", VirtualKey = 0xAD, PrimaryScanCode = 0x20, IsExtendedKey = true, DisplayLabel = "Mute", Category = KeyCategory.MediaConsumer, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_VOLUME_DOWN", VirtualKey = 0xAE, PrimaryScanCode = 0x2E, IsExtendedKey = true, DisplayLabel = "Vol -", Category = KeyCategory.MediaConsumer, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_VOLUME_UP", VirtualKey = 0xAF, PrimaryScanCode = 0x30, IsExtendedKey = true, DisplayLabel = "Vol +", Category = KeyCategory.MediaConsumer, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_MEDIA_PLAY_PAUSE", VirtualKey = 0xB3, PrimaryScanCode = 0x22, IsExtendedKey = true, DisplayLabel = "Play/Pause", Category = KeyCategory.MediaConsumer, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_MEDIA_STOP", VirtualKey = 0xB2, PrimaryScanCode = 0x24, IsExtendedKey = true, DisplayLabel = "Stop", Category = KeyCategory.MediaConsumer, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_MEDIA_NEXT_TRACK", VirtualKey = 0xB0, PrimaryScanCode = 0x19, IsExtendedKey = true, DisplayLabel = "Next", Category = KeyCategory.MediaConsumer, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_MEDIA_PREV_TRACK", VirtualKey = 0xB1, PrimaryScanCode = 0x10, IsExtendedKey = true, DisplayLabel = "Prev", Category = KeyCategory.MediaConsumer, PhysicalBlock = "Media" });

        #endregion

        #region 10. Modern Windows AI, Productivity & Launch Keys

        Add(new CatalogKeyDefinition { KeyId = "VK_OFFICE", VirtualKey = 0x77, PrimaryScanCode = 0x67, IsExtendedKey = true, DisplayLabel = "Office", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_SNIPPING_TOOL", VirtualKey = 0x7B, PrimaryScanCode = 0x6B, IsExtendedKey = true, DisplayLabel = "Snipping Tool", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Nav" });
        Add(new CatalogKeyDefinition { KeyId = "VK_EMOJI_PICKER", VirtualKey = 0x7A, PrimaryScanCode = 0x6A, IsExtendedKey = true, DisplayLabel = "Emoji", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Alpha" });
        Add(new CatalogKeyDefinition { KeyId = "VK_CALCULATOR", VirtualKey = 0xB7, PrimaryScanCode = 0x21, IsExtendedKey = true, DisplayLabel = "Calculator", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_ACTION_CENTER", VirtualKey = 0x79, PrimaryScanCode = 0x69, IsExtendedKey = true, DisplayLabel = "Action Center", Category = KeyCategory.SystemControl, PhysicalBlock = "System" });
        Add(new CatalogKeyDefinition { KeyId = "VK_SETTINGS", VirtualKey = 0x78, PrimaryScanCode = 0x68, IsExtendedKey = true, DisplayLabel = "Settings", Category = KeyCategory.SystemControl, PhysicalBlock = "System" });
        Add(new CatalogKeyDefinition { KeyId = "VK_TASK_VIEW", VirtualKey = 0x76, PrimaryScanCode = 0x66, IsExtendedKey = true, DisplayLabel = "Task View", Category = KeyCategory.SystemControl, PhysicalBlock = "System" });

        Add(new CatalogKeyDefinition { KeyId = "VK_LAUNCH_MAIL", VirtualKey = 0xB4, PrimaryScanCode = 0x6C, IsExtendedKey = true, DisplayLabel = "Mail", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_LAUNCH_MEDIA_SELECT", VirtualKey = 0xB5, PrimaryScanCode = 0x6D, IsExtendedKey = true, DisplayLabel = "Media", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_BROWSER_HOME", VirtualKey = 0xAC, PrimaryScanCode = 0x32, IsExtendedKey = true, DisplayLabel = "Home", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_BROWSER_SEARCH", VirtualKey = 0xAA, PrimaryScanCode = 0x65, IsExtendedKey = true, DisplayLabel = "Search", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_BROWSER_BACK", VirtualKey = 0xA6, PrimaryScanCode = 0x6A, IsExtendedKey = true, DisplayLabel = "Back", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_BROWSER_FORWARD", VirtualKey = 0xA7, PrimaryScanCode = 0x69, IsExtendedKey = true, DisplayLabel = "Forward", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_BROWSER_REFRESH", VirtualKey = 0xA8, PrimaryScanCode = 0x67, IsExtendedKey = true, DisplayLabel = "Refresh", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_BROWSER_STOP", VirtualKey = 0xA9, PrimaryScanCode = 0x68, IsExtendedKey = true, DisplayLabel = "Stop", Category = KeyCategory.ApplicationLaunch, PhysicalBlock = "Media" });
        Add(new CatalogKeyDefinition { KeyId = "VK_SLEEP", VirtualKey = 0x5F, PrimaryScanCode = 0x5F, IsExtendedKey = true, DisplayLabel = "Sleep", Category = KeyCategory.SystemControl, PhysicalBlock = "System" });

        #endregion

        #region 11. Regional, International & System Power Keys

        Add(new CatalogKeyDefinition { KeyId = "VK_KANA", VirtualKey = 0x15, PrimaryScanCode = 0x70, DisplayLabel = "Kana", Category = KeyCategory.RegionalOem, PhysicalBlock = "Alpha" });
        Add(new CatalogKeyDefinition { KeyId = "VK_KANJI", VirtualKey = 0x19, PrimaryScanCode = 0x79, DisplayLabel = "Kanji", Category = KeyCategory.RegionalOem, PhysicalBlock = "Alpha" });
        Add(new CatalogKeyDefinition { KeyId = "VK_CONVERT", VirtualKey = 0x1C, PrimaryScanCode = 0x7B, DisplayLabel = "Convert", Category = KeyCategory.RegionalOem, PhysicalBlock = "Alpha" });
        Add(new CatalogKeyDefinition { KeyId = "VK_NONCONVERT", VirtualKey = 0x1D, PrimaryScanCode = 0x7D, DisplayLabel = "NonConvert", Category = KeyCategory.RegionalOem, PhysicalBlock = "Alpha" });
        Add(new CatalogKeyDefinition { KeyId = "VK_OEM_8", VirtualKey = 0xDF, PrimaryScanCode = 0x73, DisplayLabel = "OEM 8", Category = KeyCategory.RegionalOem, PhysicalBlock = "Alpha" });

        Add(new CatalogKeyDefinition { KeyId = "VK_POWER", VirtualKey = 0x5E, PrimaryScanCode = 0x5E, IsExtendedKey = true, DisplayLabel = "Power", Category = KeyCategory.SystemControl, PhysicalBlock = "System" });
        Add(new CatalogKeyDefinition { KeyId = "VK_PRINT", VirtualKey = 0x2A, PrimaryScanCode = 0x2A, DisplayLabel = "Print", Category = KeyCategory.SystemControl, PhysicalBlock = "System" });
        Add(new CatalogKeyDefinition { KeyId = "VK_EXECUTE", VirtualKey = 0x2B, PrimaryScanCode = 0x2B, DisplayLabel = "Execute", Category = KeyCategory.SystemControl, PhysicalBlock = "System" });
        Add(new CatalogKeyDefinition { KeyId = "VK_HELP", VirtualKey = 0x2F, PrimaryScanCode = 0x63, DisplayLabel = "Help", Category = KeyCategory.SystemControl, PhysicalBlock = "System" });
        Add(new CatalogKeyDefinition { KeyId = "VK_CLEAR", VirtualKey = 0x0C, PrimaryScanCode = 0x4C, DisplayLabel = "Clear", Category = KeyCategory.SystemControl, PhysicalBlock = "NumPad" });
        Add(new CatalogKeyDefinition { KeyId = "VK_ZOOM", VirtualKey = 0xFB, PrimaryScanCode = 0x62, DisplayLabel = "Zoom", Category = KeyCategory.SystemControl, PhysicalBlock = "System" });

        #endregion

        #region 12. Gaming Macro Keys (M1 - M10)

        for (int i = 1; i <= 10; i++)
        {
            Add(new CatalogKeyDefinition
            {
                KeyId = $"VK_MACRO_M{i}",
                VirtualKey = (uint)(0xE9 + (i - 1)),
                PrimaryScanCode = (ushort)(0x70 + (i - 1)),
                DisplayLabel = $"M{i}",
                Category = KeyCategory.GamingMacro,
                PhysicalBlock = "Macro",
                DefaultRow = Math.Min(5, i),
                DefaultColumn = 0,
                DefaultWidthUnits = 1.0
            });
        }

        #endregion
    }
}
