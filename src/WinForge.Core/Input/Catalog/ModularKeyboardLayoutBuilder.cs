namespace WinForge.Core.Input.Catalog;

public static class ModularKeyboardLayoutBuilder
{
    public static List<VisualKeyModel> BuildLayout(
        KeyboardLayoutProfile profile,
        NumPadStyle numPadStyle,
        bool hasCopilot,
        bool isIso,
        HashSet<string>? verifiedKeyIds = null,
        HashSet<string>? disabledKeyIds = null,
        Dictionary<string, string>? customActions = null)
    {
        var keys = new List<VisualKeyModel>();

        // 1. Function Row & Alphanumeric Block (Alpha Cluster, 15U)
        BuildFunctionRow(keys, profile);
        BuildAlphaBlock(keys, isIso, hasCopilot, profile);

        // 2. Navigation Block (Nav Cluster, 3U)
        BuildNavBlock(keys, profile);

        // 3. Number Pad Block (NumPad Cluster, 4U)
        if (numPadStyle != NumPadStyle.None && profile != KeyboardLayoutProfile.Minimal60 && profile != KeyboardLayoutProfile.Tenkeyless87 && profile != KeyboardLayoutProfile.CompactLaptop75)
        {
            BuildNumPadBlock(keys, numPadStyle);
        }

        // 4. Apply verification, disabled states, and custom action bindings
        foreach (var key in keys)
        {
            if (key.IsSpacer) continue;

            if (verifiedKeyIds != null && verifiedKeyIds.Count > 0)
            {
                key.IsPhysicallyVerified = verifiedKeyIds.Contains(key.KeyId);
            }

            if (disabledKeyIds != null && disabledKeyIds.Contains(key.KeyId))
            {
                key.State = HardwareControlState.Disabled;
            }
            else if (customActions != null && customActions.TryGetValue(key.KeyId, out var action))
            {
                key.State = HardwareControlState.Customized;
                key.CustomAction = action;
            }
            else
            {
                key.State = HardwareControlState.Active;
            }
        }

        return keys;
    }

    private static void BuildFunctionRow(List<VisualKeyModel> list, KeyboardLayoutProfile profile)
    {
        if (profile == KeyboardLayoutProfile.Minimal60) return;

        AddKey(list, "VK_ESCAPE", 0, 0, 1.0, "Alpha");
        AddSpacer(list, 0, 1, 0.5, "Alpha");

        AddKey(list, "VK_F1", 0, 2, 1.0, "Alpha");
        AddKey(list, "VK_F2", 0, 3, 1.0, "Alpha");
        AddKey(list, "VK_F3", 0, 4, 1.0, "Alpha");
        AddKey(list, "VK_F4", 0, 5, 1.0, "Alpha");
        AddSpacer(list, 0, 6, 0.5, "Alpha");

        AddKey(list, "VK_F5", 0, 7, 1.0, "Alpha");
        AddKey(list, "VK_F6", 0, 8, 1.0, "Alpha");
        AddKey(list, "VK_F7", 0, 9, 1.0, "Alpha");
        AddKey(list, "VK_F8", 0, 10, 1.0, "Alpha");
        AddSpacer(list, 0, 11, 0.5, "Alpha");

        AddKey(list, "VK_F9", 0, 12, 1.0, "Alpha");
        AddKey(list, "VK_F10", 0, 13, 1.0, "Alpha");
        AddKey(list, "VK_F11", 0, 14, 1.0, "Alpha");
        AddKey(list, "VK_F12", 0, 15, 1.0, "Alpha");
        AddSpacer(list, 0, 16, 0.5, "Alpha");

        if (profile == KeyboardLayoutProfile.FullLaptop96)
        {
            AddKey(list, "VK_SNAPSHOT", 0, 17, 1.0, "Alpha");
            AddKey(list, "VK_DELETE", 0, 18, 1.0, "Alpha");
        }
    }

    private static void BuildAlphaBlock(List<VisualKeyModel> list, bool isIso, bool hasCopilot, KeyboardLayoutProfile profile)
    {
        // Row 1: Number Row (15.0U)
        AddKey(list, "VK_OEM_3", 1, 0, 1.0, "Alpha");
        for (int i = 1; i <= 9; i++) AddKey(list, $"VK_{i}", 1, i, 1.0, "Alpha");
        AddKey(list, "VK_0", 1, 10, 1.0, "Alpha");
        AddKey(list, "VK_OEM_MINUS", 1, 11, 1.0, "Alpha");
        AddKey(list, "VK_OEM_PLUS", 1, 12, 1.0, "Alpha");
        AddKey(list, "VK_BACK", 1, 13, 2.0, "Alpha");

        // Row 2: Tab & QWERTY (15.0U)
        AddKey(list, "VK_TAB", 2, 0, 1.5, "Alpha");
        string[] qwerty = { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P" };
        for (int i = 0; i < qwerty.Length; i++) AddKey(list, $"VK_{qwerty[i]}", 2, i + 1, 1.0, "Alpha");
        AddKey(list, "VK_OEM_4", 2, 11, 1.0, "Alpha");
        AddKey(list, "VK_OEM_6", 2, 12, 1.0, "Alpha");
        AddKey(list, "VK_OEM_5", 2, 13, 1.5, "Alpha");

        // Row 3: Home Row (15.0U)
        AddKey(list, "VK_CAPITAL", 3, 0, 1.75, "Alpha");
        string[] home = { "A", "S", "D", "F", "G", "H", "J", "K", "L" };
        for (int i = 0; i < home.Length; i++) AddKey(list, $"VK_{home[i]}", 3, i + 1, 1.0, "Alpha");
        AddKey(list, "VK_OEM_1", 3, 10, 1.0, "Alpha");
        AddKey(list, "VK_OEM_7", 3, 11, 1.0, "Alpha");
        AddKey(list, "VK_RETURN", 3, 12, 2.25, "Alpha");

        // Row 4: Shift Row
        if (profile == KeyboardLayoutProfile.FullLaptop96)
        {
            if (isIso)
            {
                AddKey(list, "VK_LSHIFT", 4, 0, 1.25, "Alpha");
                AddKey(list, "VK_OEM_102", 4, 1, 1.0, "Alpha");
            }
            else
            {
                AddKey(list, "VK_LSHIFT", 4, 0, 2.25, "Alpha");
            }

            string[] shiftRow = { "Z", "X", "C", "V", "B", "N", "M" };
            int colOffset = isIso ? 2 : 1;
            for (int i = 0; i < shiftRow.Length; i++) AddKey(list, $"VK_{shiftRow[i]}", 4, i + colOffset, 1.0, "Alpha");
            AddKey(list, "VK_OEM_COMMA", 4, 8 + (isIso ? 1 : 0), 1.0, "Alpha");
            AddKey(list, "VK_OEM_PERIOD", 4, 9 + (isIso ? 1 : 0), 1.0, "Alpha");
            AddKey(list, "VK_OEM_2", 4, 10 + (isIso ? 1 : 0), 1.0, "Alpha");
            AddKey(list, "VK_RSHIFT", 4, 11 + (isIso ? 1 : 0), 1.75, "Alpha");
            AddKey(list, "VK_UP", 4, 12 + (isIso ? 1 : 0), 1.0, "Alpha");
        }
        else
        {
            if (isIso)
            {
                AddKey(list, "VK_LSHIFT", 4, 0, 1.25, "Alpha");
                AddKey(list, "VK_OEM_102", 4, 1, 1.0, "Alpha");
            }
            else
            {
                AddKey(list, "VK_LSHIFT", 4, 0, 2.25, "Alpha");
            }

            string[] shiftRow = { "Z", "X", "C", "V", "B", "N", "M" };
            int colOffset = isIso ? 2 : 1;
            for (int i = 0; i < shiftRow.Length; i++) AddKey(list, $"VK_{shiftRow[i]}", 4, i + colOffset, 1.0, "Alpha");
            AddKey(list, "VK_OEM_COMMA", 4, 8 + (isIso ? 1 : 0), 1.0, "Alpha");
            AddKey(list, "VK_OEM_PERIOD", 4, 9 + (isIso ? 1 : 0), 1.0, "Alpha");
            AddKey(list, "VK_OEM_2", 4, 10 + (isIso ? 1 : 0), 1.0, "Alpha");
            AddKey(list, "VK_RSHIFT", 4, 11 + (isIso ? 1 : 0), 2.75, "Alpha");
        }

        // Row 5: Modifiers & Space
        if (profile == KeyboardLayoutProfile.FullLaptop96)
        {
            AddKey(list, "VK_LCONTROL", 5, 0, 1.25, "Alpha");
            AddKey(list, "VK_FN", 5, 1, 1.0, "Alpha");
            AddKey(list, "VK_LWIN", 5, 2, 1.25, "Alpha");
            AddKey(list, "VK_LMENU", 5, 3, 1.25, "Alpha");
            AddKey(list, "VK_SPACE", 5, 4, 5.25, "Alpha");
            AddKey(list, "VK_RMENU", 5, 5, 1.0, "Alpha");
            if (hasCopilot)
                AddKey(list, "VK_COPILOT", 5, 6, 1.0, "Alpha");
            else
                AddKey(list, "VK_APPS", 5, 6, 1.0, "Alpha");
            AddKey(list, "VK_LEFT", 5, 7, 1.0, "Alpha");
            AddKey(list, "VK_DOWN", 5, 8, 1.0, "Alpha");
            AddKey(list, "VK_RIGHT", 5, 9, 1.0, "Alpha");
        }
        else
        {
            AddKey(list, "VK_LCONTROL", 5, 0, 1.25, "Alpha");
            AddKey(list, "VK_LWIN", 5, 1, 1.25, "Alpha");
            AddKey(list, "VK_LMENU", 5, 2, 1.25, "Alpha");
            AddKey(list, "VK_SPACE", 5, 3, 6.25, "Alpha");
            AddKey(list, "VK_RMENU", 5, 4, 1.25, "Alpha");

            if (hasCopilot)
            {
                AddKey(list, "VK_COPILOT", 5, 5, 1.25, "Alpha");
            }
            else
            {
                AddKey(list, "VK_APPS", 5, 5, 1.25, "Alpha");
            }

            AddKey(list, "VK_FN", 5, 6, 1.25, "Alpha");
            AddKey(list, "VK_RCONTROL", 5, 7, 1.25, "Alpha");
        }
    }

    private static void BuildNavBlock(List<VisualKeyModel> list, KeyboardLayoutProfile profile)
    {
        if (profile == KeyboardLayoutProfile.Minimal60 || profile == KeyboardLayoutProfile.FullLaptop96) return;

        if (profile == KeyboardLayoutProfile.CompactLaptop75)
        {
            // Compact vertical right navigation column (1.0U)
            AddKey(list, "VK_DELETE", 0, 0, 1.0, "Nav");
            AddKey(list, "VK_HOME", 1, 0, 1.0, "Nav");
            AddKey(list, "VK_PRIOR", 2, 0, 1.0, "Nav");
            AddKey(list, "VK_NEXT", 3, 0, 1.0, "Nav");
            AddKey(list, "VK_END", 4, 0, 1.0, "Nav");

            // Inverted-T Arrows row
            AddKey(list, "VK_UP", 4, 1, 1.0, "Nav");
            AddKey(list, "VK_LEFT", 5, 0, 1.0, "Nav");
            AddKey(list, "VK_DOWN", 5, 1, 1.0, "Nav");
            AddKey(list, "VK_RIGHT", 5, 2, 1.0, "Nav");
        }
        else
        {
            // Standard Navigation Island (Exactly 3.0U per row)
            AddKey(list, "VK_SNAPSHOT", 0, 0, 1.0, "Nav");
            AddKey(list, "VK_SCROLL", 0, 1, 1.0, "Nav");
            AddKey(list, "VK_PAUSE", 0, 2, 1.0, "Nav");

            AddKey(list, "VK_INSERT", 1, 0, 1.0, "Nav");
            AddKey(list, "VK_HOME", 1, 1, 1.0, "Nav");
            AddKey(list, "VK_PRIOR", 1, 2, 1.0, "Nav");

            AddKey(list, "VK_DELETE", 2, 0, 1.0, "Nav");
            AddKey(list, "VK_END", 2, 1, 1.0, "Nav");
            AddKey(list, "VK_NEXT", 2, 2, 1.0, "Nav");

            // Row 3: Empty Navigation Gap (3.0U)
            AddSpacer(list, 3, 0, 3.0, "Nav");

            // Row 4: Centered Up Arrow (1.0U spacer, 1.0U Up, 1.0U spacer)
            AddSpacer(list, 4, 0, 1.0, "Nav");
            AddKey(list, "VK_UP", 4, 1, 1.0, "Nav");
            AddSpacer(list, 4, 2, 1.0, "Nav");

            // Row 5: Left, Down, Right (Down is centered directly below Up)
            AddKey(list, "VK_LEFT", 5, 0, 1.0, "Nav");
            AddKey(list, "VK_DOWN", 5, 1, 1.0, "Nav");
            AddKey(list, "VK_RIGHT", 5, 2, 1.0, "Nav");
        }
    }

    private static void BuildNumPadBlock(List<VisualKeyModel> list, NumPadStyle style)
    {
        // Standard Number Pad Block (Exactly 4.0U per row)
        // Row 0: Quick Tools & Volume Controls (4.0U)
        AddKey(list, "VK_CALCULATOR", 0, 0, 1.0, "NumPad");
        AddKey(list, "VK_VOLUME_MUTE", 0, 1, 1.0, "NumPad");
        AddKey(list, "VK_VOLUME_DOWN", 0, 2, 1.0, "NumPad");
        AddKey(list, "VK_VOLUME_UP", 0, 3, 1.0, "NumPad");

        // Row 1: NumLock, /, *, - (4.0U)
        AddKey(list, "VK_NUMLOCK", 1, 0, 1.0, "NumPad");
        AddKey(list, "VK_DIVIDE", 1, 1, 1.0, "NumPad");
        AddKey(list, "VK_MULTIPLY", 1, 2, 1.0, "NumPad");
        AddKey(list, "VK_SUBTRACT", 1, 3, 1.0, "NumPad");

        // Row 2: 7, 8, 9, + (4.0U)
        AddKey(list, "VK_NUMPAD7", 2, 0, 1.0, "NumPad");
        AddKey(list, "VK_NUMPAD8", 2, 1, 1.0, "NumPad");
        AddKey(list, "VK_NUMPAD9", 2, 2, 1.0, "NumPad");
        AddKey(list, "VK_ADD", 2, 3, 1.0, "NumPad");

        // Row 3: 4, 5, 6, Spacer (4.0U)
        AddKey(list, "VK_NUMPAD4", 3, 0, 1.0, "NumPad");
        AddKey(list, "VK_NUMPAD5", 3, 1, 1.0, "NumPad");
        AddKey(list, "VK_NUMPAD6", 3, 2, 1.0, "NumPad");
        AddSpacer(list, 3, 3, 1.0, "NumPad");

        // Row 4: 1, 2, 3, Enter (4.0U)
        AddKey(list, "VK_NUMPAD1", 4, 0, 1.0, "NumPad");
        AddKey(list, "VK_NUMPAD2", 4, 1, 1.0, "NumPad");
        AddKey(list, "VK_NUMPAD3", 4, 2, 1.0, "NumPad");
        AddKey(list, "VK_NUMPAD_ENTER", 4, 3, 1.0, "NumPad");

        // Row 5: 0 (2.0U), . (1.0U), Spacer (1.0U) (4.0U)
        AddKey(list, "VK_NUMPAD0", 5, 0, 2.0, "NumPad");
        AddKey(list, "VK_DECIMAL", 5, 2, 1.0, "NumPad");
        AddSpacer(list, 5, 3, 1.0, "NumPad");
    }

    private static void AddKey(List<VisualKeyModel> list, string keyId, int row, int col, double widthUnits, string block)
    {
        var def = UniversalKeyCatalog.GetByKeyId(keyId);
        if (def == null) return;

        list.Add(new VisualKeyModel
        {
            KeyId = def.KeyId,
            VirtualKey = def.VirtualKey,
            ScanCode = def.PrimaryScanCode,
            IsExtendedKey = def.IsExtendedKey,
            DisplayLabel = def.DisplayLabel,
            SecondaryLabel = def.SecondaryLabel,
            Row = row,
            Column = col,
            WidthUnits = widthUnits,
            PhysicalBlock = block,
            IsSpacer = false,
            State = HardwareControlState.Active,
            IsPhysicallyVerified = true
        });
    }

    private static void AddSpacer(List<VisualKeyModel> list, int row, int col, double widthUnits, string block)
    {
        list.Add(new VisualKeyModel
        {
            KeyId = $"SPACER_{block}_{row}_{col}",
            Row = row,
            Column = col,
            WidthUnits = widthUnits,
            PhysicalBlock = block,
            IsSpacer = true,
            State = HardwareControlState.Active
        });
    }
}
