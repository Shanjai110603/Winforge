using System.Text.Json;
using WinForge.Common.IPC;
using WinForge.Core.Input;
using WinForge.Core.Windows;
using Xunit;

namespace WinForge.Core.Tests;

public class BrokerIpcTests
{
    [Fact]
    public void BrokerRequest_SerializesAndDeserializesCorrectly()
    {
        var req = new BrokerRequest
        {
            Method = BrokerMethods.SetServiceStartup,
            ParametersJson = JsonSerializer.Serialize(new ServiceStartupParams("DiagTrack", "disabled"))
        };

        var json = JsonSerializer.Serialize(req);
        var deserialized = JsonSerializer.Deserialize<BrokerRequest>(json);

        Assert.NotNull(deserialized);
        Assert.Equal(req.Id, deserialized.Id);
        Assert.Equal(BrokerMethods.SetServiceStartup, deserialized.Method);
        Assert.Equal(req.ParametersJson, deserialized.ParametersJson);
    }

    [Fact]
    public void BrokerResponse_SuccessAndFailureFactoriesWork()
    {
        var ok = BrokerResponse.Ok("req-1", "Pong");
        Assert.True(ok.Success);
        Assert.Equal("Pong", ok.ResultJson);
        Assert.Null(ok.ErrorMessage);

        var fail = BrokerResponse.Fail("req-2", "Access Denied");
        Assert.False(fail.Success);
        Assert.Equal("Access Denied", fail.ErrorMessage);
    }
}

public class WindowManagerTests
{
    [Fact]
    public void GetDefaultLayouts_ReturnsStandardZonePresets()
    {
        var service = new WindowManagerService();
        var layouts = service.GetDefaultLayouts();

        Assert.NotEmpty(layouts);
        Assert.Contains(layouts, l => l.Name.Contains("Two Columns"));
        Assert.Contains(layouts, l => l.Name.Contains("Focus Master"));
        Assert.Contains(layouts, l => l.Name.Contains("2 × 2 Quad Grid"));
    }

    [Fact]
    public void ZoneRect_ToAbsolute_CalculatesCorrectPixelCoordinates()
    {
        var zone = new ZoneRect
        {
            Id = 1,
            RelativeX = 0.5,
            RelativeY = 0.0,
            RelativeWidth = 0.5,
            RelativeHeight = 1.0
        };

        var workArea = new RectBounds(0, 0, 1920, 1040);
        var abs = zone.ToAbsolute(workArea, padding: 8);

        // RelativeX = 0.5 -> 960 + 8 = 968
        Assert.Equal(968, abs.X);
        Assert.Equal(8, abs.Y);
        // Width = 960 - 16 = 944
        Assert.Equal(944, abs.Width);
        // Height = 1040 - 16 = 1024
        Assert.Equal(1024, abs.Height);
    }

    [Fact]
    public void GetMonitors_ReturnsAtLeastOneMonitor()
    {
        var service = new WindowManagerService();
        var monitors = service.GetMonitors();

        Assert.NotEmpty(monitors);
        Assert.True(monitors[0].Bounds.Width > 0);
        Assert.True(monitors[0].Bounds.Height > 0);
    }
}

public class InputStudioTests
{
    [Fact]
    public void InputHookService_ContainsDefaultRulesAndChords()
    {
        using var service = new InputHookService();
        var rules = service.GetActiveRemapRules();
        var chords = service.GetActiveChords();

        Assert.NotEmpty(rules);
        Assert.Contains(rules, r => r.TriggerKey == "Caps Lock");

        Assert.NotEmpty(chords);
        Assert.Contains(chords, c => c.Key1 == "J" && c.Key2 == "K");
    }

    [Fact]
    public async Task AddAndRemoveRemapRule_ModifiesActiveList()
    {
        using var service = new InputHookService();
        var newRule = new RemapRuleItem
        {
            TriggerKey = "F12",
            TargetAction = "Mute Audio"
        };

        var addResult = await service.AddRemapRuleAsync(newRule);
        Assert.True(addResult.Success);
        Assert.Contains(service.GetActiveRemapRules(), r => r.TriggerKey == "F12");

        var removeResult = await service.RemoveRemapRuleAsync(newRule.Id);
        Assert.True(removeResult.Success);
        Assert.DoesNotContain(service.GetActiveRemapRules(), r => r.TriggerKey == "F12");
    }

    [Fact]
    public void GetConnectedInputDevices_ReturnsDevices()
    {
        using var service = new InputHookService();
        var devices = service.GetConnectedInputDevices();

        Assert.NotEmpty(devices);
    }
}
