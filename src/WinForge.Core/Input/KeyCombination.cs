using System.Text.RegularExpressions;
using WinForge.Core.Input.Catalog;

namespace WinForge.Core.Input;

/// <summary>Keys pressed together, such as Ctrl+Shift+S. The last one is the key, the others are held.</summary>
public sealed record KeyCombination(IReadOnlyList<uint> Held, uint Key)
{
    public const uint Shift = 0x10, Ctrl = 0x11, Alt = 0x12, Win = 0x5B;

    private static readonly Dictionary<string, uint> s_names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = Ctrl, ["Control"] = Ctrl, ["Shift"] = Shift, ["Alt"] = Alt, ["Win"] = Win, ["Windows"] = Win,
        ["Left Ctrl"] = 0xA2, ["Right Ctrl"] = 0xA3, ["Left Shift"] = 0xA0, ["Right Shift"] = 0xA1, ["Left Alt"] = 0xA4, ["Right Alt"] = 0xA5,
        ["Left Win"] = 0x5B, ["Right Win"] = 0x5C, ["Menu"] = 0x5D,
        ["Esc"] = 0x1B, ["Escape"] = 0x1B, ["Enter"] = 0x0D, ["Return"] = 0x0D, ["Space"] = 0x20, ["Tab"] = 0x09, ["Backspace"] = 0x08,
        ["Caps Lock"] = 0x14, ["Caps"] = 0x14, ["Num Lock"] = 0x90, ["Scroll Lock"] = 0x91, ["Print Screen"] = 0x2C, ["Pause"] = 0x13,
        ["Insert"] = 0x2D, ["Ins"] = 0x2D, ["Delete"] = 0x2E, ["Del"] = 0x2E, ["Home"] = 0x24, ["End"] = 0x23,
        ["Page Up"] = 0x21, ["PgUp"] = 0x21, ["Page Down"] = 0x22, ["PgDn"] = 0x22,
        ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
        ["Mute"] = 0xAD, ["Mute Audio"] = 0xAD, ["Volume Mute"] = 0xAD, ["Volume Down"] = 0xAE, ["Volume Up"] = 0xAF,
        ["Next Track"] = 0xB0, ["Previous Track"] = 0xB1, ["Stop"] = 0xB2, ["Play"] = 0xB3, ["Play/Pause"] = 0xB3
    };

    public static bool IsModifier(uint key) => key is Shift or Ctrl or Alt or Win or 0x5C or (>= 0xA0 and <= 0xA5);

    /// <summary>Reads text such as "Alt+Space" or "Send Escape Key (Vim style)". Null if it names no keys.</summary>
    public static KeyCombination? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = Regex.Replace(text, @"\([^)]*\)", string.Empty).Trim();
        text = Regex.Replace(text, @"^(send|press)\s+|\s+key$", string.Empty, RegexOptions.IgnoreCase).Trim();

        var keys = new List<uint>();
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (FindKey(part) is not { } key) return null;
            keys.Add(key);
        }
        return keys.SkipLast(1).All(IsModifier) ? new KeyCombination(keys.SkipLast(1).ToList(), keys[^1]) : null;
    }

    private static uint? FindKey(string name)
    {
        if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0])) return char.ToUpperInvariant(name[0]);
        if (s_names.TryGetValue(name, out var key)) return key;
        if (name.Length is 2 or 3 && name[0] is 'F' or 'f' && int.TryParse(name[1..], out var number) && number is >= 1 and <= 24) return (uint)(0x6F + number);
        if (name.Length == 0) return null;
        return Enum.GetValues<KeyCategory>().SelectMany(UniversalKeyCatalog.GetByCategory)
            .FirstOrDefault(k => k.VirtualKey != 0 && k.DisplayLabel.Equals(name, StringComparison.OrdinalIgnoreCase))?.VirtualKey;
    }
}
