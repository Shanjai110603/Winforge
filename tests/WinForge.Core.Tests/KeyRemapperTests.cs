using System.Runtime.InteropServices;
using WinForge.Core.Input;
using Xunit;

namespace WinForge.Core.Tests;

public class KeyRemapperTests
{
    private const uint J = 'J', K = 'K', X = 'X', CapsLock = 0x14, Escape = 0x1B, Ctrl = 0x11, Alt = 0x12;

    private readonly List<(uint Key, bool IsDown)> _sent = new();
    private bool _isShortcutKeyHeld;

    private KeyRemapper Create(RemapRuleItem? remap = null, KeyChordItem? chord = null)
    {
        var remapper = new KeyRemapper((key, isDown) => _sent.Add((key, isDown)), () => _isShortcutKeyHeld);
        remapper.SetRules(remap == null ? Array.Empty<RemapRuleItem>() : new[] { remap }, chord == null ? Array.Empty<KeyChordItem>() : new[] { chord });
        return remapper;
    }

    private static KeyChordItem JK => new() { Key1 = "J", Key2 = "K", MaxDelayMs = 45, ActionDescription = "Send Escape Key (Vim Style)" };

    [Theory]
    [InlineData("Alt+Space", new uint[] { 0x12 }, 0x20)]
    [InlineData("ctrl + shift + f5", new uint[] { 0x11, 0x10 }, 0x74)]
    [InlineData("Send Escape Key (Vim Style)", new uint[0], 0x1B)]
    [InlineData("Volume Up", new uint[0], 0xAF)]
    [InlineData("7", new uint[0], 0x37)]
    public void Names_AreRead(string text, uint[] held, uint key)
    {
        var keys = KeyCombination.Parse(text);
        Assert.NotNull(keys);
        Assert.Equal(held, keys.Held);
        Assert.Equal(key, keys.Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Open the garage")]
    [InlineData("A+B")]
    [InlineData("F99")]
    [InlineData("Ctrl+")]
    public void UnknownNames_AreRefused(string text) => Assert.Null(KeyCombination.Parse(text));

    [Fact]
    public void Remap_ReplacesTheKeyWhileHeldAndAfter()
    {
        var remapper = Create(new RemapRuleItem { TriggerKey = "F12", TargetAction = "Ctrl+C" });
        Assert.True(remapper.Handle(0x7B, true, 0));
        Assert.True(remapper.Handle(0x7B, false, 50));
        Assert.Equal(new[] { (Ctrl, true), ((uint)'C', true), ('C', false), (Ctrl, false) }, _sent);
        Assert.False(remapper.Handle(X, true, 60));
    }

    [Fact]
    public void Remap_TurnedOffWhileHeld_StillLetsGo()
    {
        var remapper = Create(new RemapRuleItem { TriggerKey = "Caps Lock", TargetAction = "Ctrl" });
        remapper.Handle(CapsLock, true, 0);
        remapper.SetRules(Array.Empty<RemapRuleItem>(), Array.Empty<KeyChordItem>());
        Assert.True(remapper.Handle(CapsLock, false, 500));
        Assert.Equal(new[] { (Ctrl, true), (Ctrl, false) }, _sent);
    }

    [Fact]
    public void Remap_OfCtrlMeansBothSides()
    {
        var remapper = Create(new RemapRuleItem { TriggerKey = "Ctrl", TargetAction = "Escape" });
        Assert.True(remapper.Handle(0xA2, true, 0));
        Assert.True(remapper.Handle(0xA2, false, 1));
        Assert.True(remapper.Handle(0xA3, true, 2));
    }

    [Fact]
    public void TapAndHold_AreToldApart()
    {
        var rule = new RemapRuleItem { TriggerKey = "Caps Lock", TargetAction = "Escape (Tap) / Ctrl (Hold)", IsHoldModifier = true };
        var remapper = Create(rule);

        remapper.Handle(CapsLock, true, 0);
        remapper.Handle(CapsLock, false, 100);
        Assert.Equal(new[] { (Ctrl, true), (Ctrl, false), (Escape, true), (Escape, false) }, _sent);

        _sent.Clear();
        remapper.Handle(CapsLock, true, 1000);
        Assert.False(remapper.Handle(X, true, 1050)); // Windows sees X itself, with Ctrl held
        remapper.Handle(CapsLock, false, 1100);
        Assert.Equal(new[] { (Ctrl, true), (Ctrl, false) }, _sent);
    }

    [Fact]
    public void HoldingAlt_WaitsForTheNextKeySoATapOpensNoMenu()
    {
        var remapper = Create(new RemapRuleItem { TriggerKey = "Caps Lock", TargetAction = "Alt", IsHoldModifier = true });
        remapper.Handle(CapsLock, true, 0);
        Assert.Empty(_sent);
        remapper.Handle(X, true, 20);
        Assert.Equal(new[] { (Alt, true) }, _sent);
    }

    [Fact]
    public void Chord_SendsItsKeyAndNotTheLetters()
    {
        var remapper = Create(chord: JK);
        Assert.True(remapper.Handle(K, true, 0));
        Assert.True(remapper.Handle(J, true, 30));
        Assert.True(remapper.Handle(K, false, 60));
        Assert.True(remapper.Handle(J, false, 61));
        Assert.Equal(new[] { (Escape, true), (Escape, false) }, _sent);
        Assert.Null(remapper.WaitingUntil);
    }

    [Fact]
    public void Chord_NeverLosesOrSwapsNormalTyping()
    {
        var remapper = Create(chord: JK);

        // A quick tap
        Assert.True(remapper.Handle(J, true, 0));
        Assert.True(remapper.Handle(J, false, 20));
        Assert.Equal(new[] { (J, true), (J, false) }, _sent);

        // Another letter straight after: both are sent, in order
        _sent.Clear();
        remapper.Handle(J, true, 100);
        Assert.True(remapper.Handle(X, true, 120));
        Assert.Equal(new[] { (J, true), (X, true) }, _sent);
        Assert.False(remapper.Handle(J, false, 130));
        Assert.False(remapper.Handle(X, false, 140));

        // Held: typed once the time for a chord is over
        _sent.Clear();
        remapper.Handle(J, true, 200);
        remapper.CheckWaiting(210);
        Assert.Empty(_sent);
        remapper.CheckWaiting(245);
        Assert.Equal(new[] { (J, true) }, _sent);

        // Ctrl+J goes straight through
        _isShortcutKeyHeld = true;
        Assert.False(remapper.Handle(K, true, 300));
    }

    [Fact]
    public void RulesThatCannotWork_SayWhy()
    {
        Assert.Contains("Blorp", KeyRemapper.Check(new RemapRuleItem { TriggerKey = "Blorp", TargetAction = "Escape" }));
        Assert.Contains("Launch rocket", KeyRemapper.Check(new RemapRuleItem { TriggerKey = "F1", TargetAction = "Launch rocket" }));
        Assert.NotNull(KeyRemapper.Check(new KeyChordItem { Key1 = "J", Key2 = "J", ActionDescription = "Escape" }));
        Assert.NotNull(KeyRemapper.Check(new KeyChordItem { Key1 = "Ctrl", Key2 = "J", ActionDescription = "Escape" }));
        Assert.Null(KeyRemapper.Check(JK));
    }

    [Fact]
    public async Task Rules_AreKeptAndTheExamplesAreOff()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Path.Combine(Path.GetTempPath(), $"wf_keys_{Guid.NewGuid():N}");
        var path = Path.Combine(folder, "rules.json");
        try
        {
            using (var first = new InputHookService(rulesPath: path))
            {
                Assert.All(first.GetActiveRemapRules(), r => Assert.False(r.IsEnabled));
                Assert.All(first.GetActiveChords(), c => Assert.False(c.IsEnabled));
                Assert.True((await first.AddRemapRuleAsync(new RemapRuleItem { TriggerKey = "F22", TargetAction = "F21" })).Success);
                Assert.False((await first.AddRemapRuleAsync(new RemapRuleItem { TriggerKey = "F22", TargetAction = "F20" })).Success);
                Assert.True((await first.SetRuleEnabledAsync(first.GetActiveChords()[0].Id, true)).Success);
            }
            using var second = new InputHookService(rulesPath: path);
            Assert.Contains(second.GetActiveRemapRules(), r => r.TriggerKey == "F22" && r.IsEnabled);
            Assert.True(second.GetActiveChords().Single().IsEnabled);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task RealKeyPress_IsRemapped()
    {
        if (!OperatingSystem.IsWindows()) return;
        const byte f23 = 0x86, f24 = 0x87;
        using var service = new InputHookService();
        Assert.True((await service.AddRemapRuleAsync(new RemapRuleItem { TriggerKey = "F23", TargetAction = "F24" })).Success);

        keybd_event(f23, 0, 0, UIntPtr.Zero);
        try
        {
            Assert.True(await Eventually(() => IsDown(f24)), "F24 should be held while F23 is");
            Assert.False(IsDown(f23));
        }
        finally
        {
            keybd_event(f23, 0, 2, UIntPtr.Zero);
        }
        Assert.True(await Eventually(() => !IsDown(f24)), "F24 should be let go with F23");
    }

    [Fact]
    public async Task GlobalShortcut_IsHeardAndCannotBeTakenTwice()
    {
        using var hotkey = new GlobalHotkey();
        Assert.False(hotkey.Set("Space").Success);
        Assert.False(hotkey.Set("Alt+Nonsense").Success);
        if (!OperatingSystem.IsWindows()) return;

        var presses = 0;
        hotkey.Pressed += () => Interlocked.Increment(ref presses);
        Assert.True(hotkey.Set("Ctrl+Shift+F20").Success);
        using (var other = new GlobalHotkey()) Assert.False(other.Set("Ctrl+Shift+F20").Success);

        foreach (var key in new byte[] { 0x11, 0x10, 0x83 }) keybd_event(key, 0, 0, UIntPtr.Zero);
        foreach (var key in new byte[] { 0x83, 0x10, 0x11 }) keybd_event(key, 0, 2, UIntPtr.Zero);
        Assert.True(await Eventually(() => Volatile.Read(ref presses) == 1));

        Assert.True(hotkey.Set(string.Empty).Success);
        using var later = new GlobalHotkey();
        Assert.True(later.Set("Ctrl+Shift+F20").Success);
    }

    private static async Task<bool> Eventually(Func<bool> condition)
    {
        for (var i = 0; i < 100; i++)
        {
            if (condition()) return true;
            await Task.Delay(30);
        }
        return false;
    }

    private static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extraInfo);
}
