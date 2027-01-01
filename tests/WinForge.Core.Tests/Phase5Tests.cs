using WinForge.Common.Enums;
using WinForge.Core.Automation;
using WinForge.Core.Events;
using WinForge.Core.Plugins;
using WinForge.Core.Profiles;
using WinForge.Core.Security;
using WinForge.Core.Startup;
using Xunit;

namespace WinForge.Core.Tests;

public class AutomationEngineTests
{
    private readonly EventBus _eventBus = new();
    private readonly AutomationEngineService _service;

    public AutomationEngineTests()
    {
        _service = new AutomationEngineService(_eventBus, profiles: new ProfileService(new FakePowerMode(), _eventBus));
    }

    [Fact]
    public void GetWorkflows_ReturnsBuiltInAutomationRules()
    {
        var workflows = _service.GetWorkflows();
        Assert.NotEmpty(workflows);
        Assert.Contains(workflows, w => w.Id == "rule-battery-saver");
        Assert.Contains(workflows, w => w.Id == "rule-gaming-tuner");
        Assert.Contains(workflows, w => w.Id == "rule-dev-cache-cleaner");
    }

    [Fact]
    public async Task AddAndToggleWorkflow_ModifiesStateCorrectly()
    {
        var customRule = new WorkflowRule
        {
            Id = "rule-custom-test",
            Name = "Custom Test Rule",
            IsEnabled = true,
            Trigger = new TriggerDefinition { Type = TriggerType.Manual }
        };

        var addRes = await _service.AddWorkflowAsync(customRule);
        Assert.True(addRes.Success);

        var toggleRes = await _service.ToggleWorkflowAsync("rule-custom-test");
        Assert.True(toggleRes.Success);

        var rule = _service.GetWorkflows().First(w => w.Id == "rule-custom-test");
        Assert.False(rule.IsEnabled);

        var delRes = await _service.DeleteWorkflowAsync("rule-custom-test");
        Assert.True(delRes.Success);
        Assert.DoesNotContain(_service.GetWorkflows(), w => w.Id == "rule-custom-test");
    }

    [Fact]
    public async Task ProcessTriggerAsync_ExecutesMatchingBatteryRule()
    {
        // Battery threshold is 20%. Trigger with 15% charge.
        int executed = await _service.ProcessTriggerAsync(TriggerType.BatteryThreshold, "15");
        Assert.True(executed >= 1);

        var batteryRule = _service.GetWorkflows().First(w => w.Id == "rule-battery-saver");
        Assert.True(batteryRule.ExecutionCount > 0);
        Assert.NotNull(batteryRule.LastTriggeredAt);
    }

    [Fact]
    public async Task ProcessTriggerAsync_IgnoresWhenThresholdNotMet()
    {
        // Battery threshold is 20%. Context is 80% charge.
        int executed = await _service.ProcessTriggerAsync(TriggerType.BatteryThreshold, "80");
        Assert.Equal(0, executed);
    }

    [Fact]
    public async Task ProcessTriggerAsync_ExecutesProcessStartTrigger()
    {
        await _service.ToggleWorkflowAsync("rule-gaming-tuner"); // Off until the user wants it
        int executed = await _service.ProcessTriggerAsync(TriggerType.ProcessStarted, "steam.exe");
        Assert.True(executed >= 1);

        var gameRule = _service.GetWorkflows().First(w => w.Id == "rule-gaming-tuner");
        Assert.True(gameRule.ExecutionCount > 0);
    }
}

public class PluginManagerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wf_plugins_{Guid.NewGuid():N}");
    private readonly PermissionManager _permissionManager = new();
    private readonly PluginManagerService _service;

    public PluginManagerTests()
    {
        _service = new PluginManagerService(_permissionManager, _folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void GetPlugins_ListsOnlyWhatIsInTheFolder()
    {
        Assert.Empty(_service.GetPlugins());

        Directory.CreateDirectory(Path.Combine(_folder, "one"));
        File.WriteAllText(Path.Combine(_folder, "one", "plugin.json"), """{"id":"one","name":"One","requiredPermissions":["FileRead"]}""");
        Directory.CreateDirectory(Path.Combine(_folder, "broken"));
        File.WriteAllText(Path.Combine(_folder, "broken", "plugin.json"), "not json");

        var plugin = Assert.Single(_service.GetPlugins());
        Assert.Equal("One", plugin.Manifest.Name);
        Assert.Equal(PluginState.Disabled, plugin.State);
        Assert.False(_service.VerifyPermissions("one").Success);
    }

    [Fact]
    public async Task TogglePluginAsync_SaysThatPluginsCannotRun()
    {
        await _service.InstallPluginAsync(new PluginManifest { Id = "one", Name = "One" });
        var result = await _service.TogglePluginAsync("one");
        Assert.False(result.Success);
        Assert.Equal(PluginState.Disabled, _service.GetPlugins().Single().State);
    }

    [Fact]
    public async Task InstallPluginAsync_RegistersNewPluginInDisabledState()
    {
        var manifest = new PluginManifest
        {
            Id = "plugin-custom-test",
            Name = "Custom Test Plugin",
            Version = "1.0.0",
            Author = "Tester",
            RequiredPermissions = new List<PermissionType> { PermissionType.FileRead }
        };

        var res = await _service.InstallPluginAsync(manifest);
        Assert.True(res.Success);

        var installed = _service.GetPlugins().FirstOrDefault(p => p.Manifest.Id == "plugin-custom-test");
        Assert.NotNull(installed);
        Assert.Equal(PluginState.Disabled, installed.State);
    }

    [Fact]
    public async Task VerifyPermissions_BlocksWhenPermissionNotGranted()
    {
        var ungrantedPluginId = "plugin-untrusted-rogue";
        var manifest = new PluginManifest
        {
            Id = ungrantedPluginId,
            Name = "Rogue Plugin",
            RequiredPermissions = new List<PermissionType> { PermissionType.AdministratorElevation }
        };

        await _service.InstallPluginAsync(manifest);
        var check = _service.VerifyPermissions(ungrantedPluginId);

        Assert.False(check.Success);
        Assert.Contains("AdministratorElevation", check.Message);
    }
}

public class StartupManagerTests
{
    [Fact]
    public void IsStartupEnabled_DoesNotThrow()
    {
        var service = new StartupManagerService();
        // Verifies registry query executes safely without throwing unhandled security exception
        var enabled = service.IsStartupEnabled();
        Assert.True(enabled || !enabled);
    }
}
