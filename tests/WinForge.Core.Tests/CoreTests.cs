using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Common.Utilities;
using WinForge.Core.Actions;
using WinForge.Core.Events;
using WinForge.Core.Operations;
using WinForge.Core.Security;
using WinForge.Database;
using WinForge.Database.Repositories;
using WinForge.Settings;
using Xunit;

namespace WinForge.Core.Tests;

public class EventBusTests
{
    [Fact]
    public void EventBus_PublishesAndReceivesEvent()
    {
        var bus = new EventBus();
        MetricsUpdatedEvent? received = null;

        using var sub = bus.Subscribe<MetricsUpdatedEvent>(evt =>
        {
            received = evt;
        });

        var sampleMetrics = new SystemMetrics { CpuPercent = 42.0, RamUsedGb = 9.6, RamTotalGb = 16.0 };
        bus.Publish(new MetricsUpdatedEvent(sampleMetrics));

        Assert.NotNull(received);
        Assert.Equal(42.0, received.Metrics.CpuPercent);
    }

    [Fact]
    public void EventBus_UnsubscribeStopsDelivery()
    {
        var bus = new EventBus();
        int count = 0;

        var sub = bus.Subscribe<MetricsUpdatedEvent>(_ => count++);
        bus.Publish(new MetricsUpdatedEvent(new SystemMetrics()));
        Assert.Equal(1, count);

        sub.Dispose();
        bus.Publish(new MetricsUpdatedEvent(new SystemMetrics()));
        Assert.Equal(1, count);
    }
}

public class ActionEngineTests
{
    private class MockTestAction : IAction
    {
        public string Id => "test:action";
        public string Name => "Test Action";
        public string Description => "A mock action for verification";
        public ActionRisk Risk => ActionRisk.Review;
        public bool IsUndoable => true;

        public Task<ActionPreview> PreviewAsync(ActionContext context) =>
            Task.FromResult(new ActionPreview
            {
                Title = "Preview Test Action",
                Explanation = "Will modify test item safely",
                Risk = Risk,
                IsReversible = true
            });

        public Task<ActionResult> ExecuteAsync(ActionContext context) =>
            Task.FromResult(ActionResult.Ok("Executed successfully", 1, true, "{\"state\":\"before\"}"));

        public Task<ActionResult> UndoAsync(string undoPayloadJson) =>
            Task.FromResult(ActionResult.Ok("Undone successfully"));
    }

    [Fact]
    public async Task ActionEngine_PreviewAndExecution_GeneratesAuditTrail()
    {
        var bus = new EventBus();
        AuditEntry? auditLogged = null;
        bus.Subscribe<AuditLoggedEvent>(evt => auditLogged = evt.Entry);

        var engine = new ActionEngine(bus);
        engine.Register(new MockTestAction());

        var ctx = new ActionContext
        {
            ModuleId = "TestModule",
            ActionId = "test:action",
            Parameters = new Dictionary<string, object> { ["target"] = "C:\\test.txt" }
        };

        // 1. Preview
        var preview = await engine.PreviewAsync("test:action", ctx);
        Assert.Equal(ActionRisk.Review, preview.Risk);
        Assert.True(preview.IsReversible);

        // 2. Execute
        var result = await engine.ExecuteAsync("test:action", ctx);
        Assert.True(result.Success);
        Assert.True(result.IsUndoable);

        // 3. Verify Audit Event was published
        Assert.NotNull(auditLogged);
        Assert.Equal("TestModule", auditLogged.ModuleId);
        Assert.Equal("test:action", auditLogged.ActionId);
        Assert.Equal("C:\\test.txt", auditLogged.Target);
    }
}

public class DatabaseAndSettingsTests
{
    [Fact]
    public void DatabaseInitializer_CreatesSchemaAndStoresSettings()
    {
        var db = new DatabaseInitializer();
        db.Initialize();

        var settingsRepo = new SettingsRepository(db);
        settingsRepo.Set("TestKey", "TestVal123");
        var retrieved = settingsRepo.Get("TestKey");

        Assert.Equal("TestVal123", retrieved);
    }

    [Fact]
    public void SettingsManager_DefaultsToLocalFirstAndSafePolicies()
    {
        var db = new DatabaseInitializer();
        db.Initialize();
        var repo = new SettingsRepository(db);
        var manager = new SettingsManager(repo);

        // Spec §118: Strictly default telemetry OFF
        Assert.False(manager.General.TelemetryEnabled);

        // Spec §4: Safety policies active by default
        Assert.True(manager.Safety.ConfirmDangerousActions);
        Assert.True(manager.Safety.CreateUndoSnapshotByDefault);

        // Spec §98: Mica design enabled
        Assert.True(manager.Appearance.UseMicaBackdrop);
    }

    [Fact]
    public void ResourceHistoryRepository_PruneOldSamples_RemovesStaleRecords()
    {
        var db = new DatabaseInitializer();
        db.Initialize();
        var repo = new ResourceHistoryRepository(db);

        var oldSample = new SystemMetrics
        {
            Timestamp = DateTime.UtcNow.AddDays(-10),
            CpuPercent = 12.0
        };
        var recentSample = new SystemMetrics
        {
            Timestamp = DateTime.UtcNow,
            CpuPercent = 25.0
        };

        repo.InsertSample(oldSample);
        repo.InsertSample(recentSample);

        int pruned = repo.PruneOldSamples(TimeSpan.FromDays(7));
        Assert.True(pruned >= 1);

        var recent = repo.GetRecentSamples(10);
        Assert.DoesNotContain(recent, s => s.Timestamp < DateTime.UtcNow.AddDays(-8));
    }
}

public class ByteSizeFormatterTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1024, "1.0 KB")]
    [InlineData(1048576, "1.0 MB")]
    [InlineData(1073741824, "1.0 GB")]
    public void Format_ConvertsBytesToReadableSuffix(long bytes, string expected)
    {
        var formatted = ByteSizeFormatter.Format(bytes);
        Assert.Equal(expected, formatted);
    }
}

public class PermissionManagerTests
{
    [Fact]
    public void CoreModules_AreGrantedPermissionsByDefault()
    {
        var pm = new PermissionManager();
        Assert.True(pm.HasPermission("WinForge.Module.Files", PermissionType.FileRead));
        Assert.True(pm.HasPermission("WinForge.App", PermissionType.AdministratorElevation));
    }

    [Fact]
    public void ThirdPartyPlugins_RequireExplicitGrant()
    {
        var pm = new PermissionManager();
        const string pluginId = "community.custom.plugin";

        Assert.False(pm.HasPermission(pluginId, PermissionType.FileWrite));

        pm.GrantPermission(pluginId, PermissionType.FileWrite);
        Assert.True(pm.HasPermission(pluginId, PermissionType.FileWrite));

        pm.RevokePermission(pluginId, PermissionType.FileWrite);
        Assert.False(pm.HasPermission(pluginId, PermissionType.FileWrite));
    }
}
