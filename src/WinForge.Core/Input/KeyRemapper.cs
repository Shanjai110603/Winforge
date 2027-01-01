using System.Text.RegularExpressions;

namespace WinForge.Core.Input;

/// <summary>
/// Decides what each key press becomes. It is called on the keyboard hook's thread only, except
/// for <see cref="SetRules"/>, and knows nothing about Windows, so it can be tested.
/// </summary>
public sealed class KeyRemapper
{
    private const int LongestTapMs = 250;

    private sealed record Remap(uint Trigger, KeyCombination Target, KeyCombination? Tap, bool IsHold);
    private sealed record Chord(uint First, uint Second, int WindowMs, KeyCombination Target);
    private sealed record Rules(IReadOnlyList<Remap> Remaps, IReadOnlyList<Chord> Chords);

    private sealed class Pressed
    {
        public required Remap Rule;
        public long Since;
        public bool IsSent;
        public bool WasUsed;
    }

    private readonly Action<uint, bool> _send;
    private readonly Func<bool> _isShortcutKeyHeld;
    private volatile Rules _rules = new(Array.Empty<Remap>(), Array.Empty<Chord>());

    private readonly Dictionary<uint, Pressed> _pressed = new();
    private readonly HashSet<uint> _swallowRelease = new();
    private (uint Key, long Until)? _waiting;

    /// <param name="send">Presses (true) or releases (false) a key.</param>
    /// <param name="isShortcutKeyHeld">Whether Ctrl, Alt or Win is down. Ctrl+J is no start of a chord.</param>
    public KeyRemapper(Action<uint, bool> send, Func<bool> isShortcutKeyHeld)
    {
        _send = send;
        _isShortcutKeyHeld = isShortcutKeyHeld;
    }

    /// <summary>When a key that may start a chord has to be typed after all, or null.</summary>
    public long? WaitingUntil => _waiting?.Until;

    /// <summary>Why a rule cannot work, or null if it can.</summary>
    public static string? Check(RemapRuleItem rule)
    {
        if (KeyCombination.Parse(rule.TriggerKey) is not { Held.Count: 0 }) return $"'{rule.TriggerKey}' is not a key WinForge knows. Use a name such as Caps Lock, F12 or A.";
        return Read(rule) == null ? $"'{rule.TargetAction}' is not a key WinForge knows. Use a name such as Escape, Ctrl+C or Volume Up." : null;
    }

    public static string? Check(KeyChordItem chord)
    {
        foreach (var name in new[] { chord.Key1, chord.Key2 })
        {
            if (KeyCombination.Parse(name) is not { Held.Count: 0 } key || KeyCombination.IsModifier(key.Key)) return $"'{name}' cannot be part of a chord. Use a letter, a digit or another single key.";
        }
        if (KeyCombination.Parse(chord.Key1)!.Key == KeyCombination.Parse(chord.Key2)!.Key) return "A chord needs two different keys.";
        return KeyCombination.Parse(chord.ActionDescription) == null ? $"'{chord.ActionDescription}' is not a key WinForge knows. Use a name such as Escape, Ctrl+C or Volume Up." : null;
    }

    public void SetRules(IEnumerable<RemapRuleItem> remaps, IEnumerable<KeyChordItem> chords)
    {
        _rules = new Rules(
            remaps.Where(r => r.IsEnabled && Check(r) == null).Select(r => Read(r)!).ToList(),
            chords.Where(c => c.IsEnabled && Check(c) == null).Select(c => new Chord(
                KeyCombination.Parse(c.Key1)!.Key, KeyCombination.Parse(c.Key2)!.Key, Math.Clamp(c.MaxDelayMs, 10, 200), KeyCombination.Parse(c.ActionDescription)!)).ToList());
    }

    private static Remap? Read(RemapRuleItem rule)
    {
        if (KeyCombination.Parse(rule.TriggerKey) is not { Held.Count: 0 } trigger) return null;
        if (!rule.IsHoldModifier) return KeyCombination.Parse(rule.TargetAction) is { } target ? new Remap(trigger.Key, target, null, false) : null;

        // "Escape (Tap) / Ctrl (Hold)", or only the key to hold. A tap is then the key itself.
        var both = Regex.Match(rule.TargetAction, @"^(.+)\(tap\)\s*/\s*(.+)\(hold\)\s*$", RegexOptions.IgnoreCase);
        var tap = both.Success ? KeyCombination.Parse(both.Groups[1].Value) : trigger;
        var hold = KeyCombination.Parse(both.Success ? both.Groups[2].Value : rule.TargetAction);
        return tap != null && hold != null ? new Remap(trigger.Key, hold, tap, true) : null;
    }

    /// <summary>Returns true if Windows must not see this key press.</summary>
    public bool Handle(uint key, bool isDown, long now) => isDown ? HandleDown(key, now) : HandleUp(key, now);

    private bool HandleDown(uint key, long now)
    {
        var rules = _rules;
        if (_waiting is { } waiting)
        {
            if (waiting.Key == key) return true; // Held down, and not decided yet
            _waiting = null;
            var chord = now <= waiting.Until ? rules.Chords.FirstOrDefault(c => IsPair(c, waiting.Key, key)) : null;
            if (chord != null)
            {
                _swallowRelease.Add(waiting.Key);
                _swallowRelease.Add(key);
                Press(chord.Target);
                Release(chord.Target);
                return true;
            }

            // Sent by WinForge too, or it would overtake the key that waited.
            _send(waiting.Key, true);
            if (!PressRule(rules, key, now)) _send(key, true);
            return true;
        }

        if (_swallowRelease.Contains(key)) return true; // Still held after a chord
        if (PressRule(rules, key, now)) return true;

        var starting = rules.Chords.Where(c => c.First == key || c.Second == key).ToList();
        if (starting.Count == 0 || _isShortcutKeyHeld() || _pressed.Count > 0) return false;
        _waiting = (key, now + starting.Max(c => c.WindowMs));
        return true;
    }

    private bool PressRule(Rules rules, uint key, long now)
    {
        if (_pressed.TryGetValue(key, out var held))
        {
            if (!held.Rule.IsHold) _send(held.Rule.Target.Key, true); // Repeats while the key is held
            return true;
        }

        foreach (var other in _pressed.Values.Where(p => p.Rule.IsHold))
        {
            other.WasUsed = true;
            if (other.IsSent) continue;
            Press(other.Rule.Target);
            other.IsSent = true;
        }

        var rule = rules.Remaps.FirstOrDefault(r => IsSame(r.Trigger, key));
        if (rule == null) return false;

        // Ctrl and Shift are held at once, so they also work with the mouse. Alt and Win would open
        // a menu on a tap, so they wait for the next key.
        var sendNow = !rule.IsHold || rule.Target.Key is KeyCombination.Ctrl or KeyCombination.Shift or (>= 0xA0 and <= 0xA3);
        if (sendNow) Press(rule.Target);
        _pressed[key] = new Pressed { Rule = rule, Since = now, IsSent = sendNow };
        return true;
    }

    private bool HandleUp(uint key, long now)
    {
        if (_waiting?.Key == key)
        {
            _waiting = null;
            _send(key, true);
            _send(key, false);
            return true;
        }
        if (_swallowRelease.Remove(key)) return true;
        if (!_pressed.Remove(key, out var held)) return false;

        if (held.IsSent) Release(held.Rule.Target);
        if (held.Rule.Tap is { } tap && !held.WasUsed && now - held.Since <= LongestTapMs)
        {
            Press(tap);
            Release(tap);
        }
        return true;
    }

    /// <summary>Types a key that waited for a chord in vain.</summary>
    public void CheckWaiting(long now)
    {
        if (_waiting is not { } waiting || now < waiting.Until) return;
        _waiting = null;
        _send(waiting.Key, true);
    }

    /// <summary>Lets go of everything, so no key stays down when WinForge closes.</summary>
    public void ReleaseAll()
    {
        foreach (var held in _pressed.Values.Where(p => p.IsSent)) Release(held.Rule.Target);
        _pressed.Clear();
        _swallowRelease.Clear();
        _waiting = null;
    }

    private void Press(KeyCombination keys)
    {
        foreach (var key in keys.Held) _send(key, true);
        _send(keys.Key, true);
    }

    private void Release(KeyCombination keys)
    {
        _send(keys.Key, false);
        foreach (var key in keys.Held.Reverse()) _send(key, false);
    }

    private static bool IsPair(Chord chord, uint a, uint b) => (chord.First == a && chord.Second == b) || (chord.First == b && chord.Second == a);

    // The hook reports the left or the right key. A rule may mean both.
    private static bool IsSame(uint rule, uint pressed) => rule == pressed || rule switch
    {
        KeyCombination.Shift => pressed is 0xA0 or 0xA1,
        KeyCombination.Ctrl => pressed is 0xA2 or 0xA3,
        KeyCombination.Alt => pressed is 0xA4 or 0xA5,
        _ => false
    };
}
