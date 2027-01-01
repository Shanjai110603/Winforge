using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Automation;
using WinForge.Core.Events;
using WinForge.Core.Maintenance;
using WinForge.Core.Profiles;
using WinForge.Core.Storage;
using WinForge.Database;
using WinForge.Database.Repositories;
using Xunit;

namespace WinForge.Core.Tests;

internal class FakePowerMode : IPowerModeController
{
    public PowerMode? Mode { get; set; } = PowerMode.Balanced;
    public bool Refuse { get; set; }
    public PowerMode? GetMode() => Mode;
    public bool SetMode(PowerMode mode)
    {
        if (Refuse) return false;
        Mode = mode;
        return true;
    }
}

public class ProfileServiceTests
{
    [Theory]
    [InlineData(@"D:\Steam\steamapps\common\Portal 2\portal2.exe", true)]
    [InlineData(@"C:\Program Files\Epic Games\Fortnite\Fortnite.exe", true)]
    [InlineData(@"C:\Program Files (x86)\Epic Games\Launcher\Portal\EpicGamesLauncher.exe", false)]
    [InlineData(@"C:\Steam\steamapps\common\Game\UnityCrashHandler64.exe", false)]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", false)]
    [InlineData(null, false)]
    public void Games_AreToldFromOtherPrograms(string? path, bool isGame) => Assert.Equal(isGame, WinForge.Core.Profiles.GameDetector.IsGame(path));

    [Theory]
    [InlineData(ProfileType.Battery, PowerMode.PowerSaver)]
    [InlineData(ProfileType.Gaming, PowerMode.HighPerformance)]
    [InlineData(ProfileType.Developer, PowerMode.Balanced)]
    public void Activate_ChangesThePowerSettingAndAnnouncesIt(ProfileType profile, PowerMode expected)
    {
        var power = new FakePowerMode { Mode = null };
        var bus = new EventBus();
        ProfileType? announced = null;
        bus.Subscribe<ProfileActivatedEvent>(e => announced = e.ProfileType);
        var service = new ProfileService(power, bus);

        Assert.True(service.Activate(profile).Success);
        Assert.Equal(expected, power.Mode);
        Assert.Equal(profile, service.Current);
        Assert.Equal(profile, announced);
    }

    [Fact]
    public void Activate_DoesNotSwitchWhenWindowsRefuses()
    {
        var bus = new EventBus();
        var announced = false;
        bus.Subscribe<ProfileActivatedEvent>(_ => announced = true);
        var service = new ProfileService(new FakePowerMode { Refuse = true }, bus);

        Assert.False(service.Activate(ProfileType.Gaming).Success);
        Assert.Equal(ProfileType.Balanced, service.Current);
        Assert.False(announced);
    }

    [Fact]
    public void LastProfileIsKeptOnlyWhileWindowsStillMatchesIt()
    {
        var power = new FakePowerMode { Mode = PowerMode.HighPerformance };
        Assert.Equal(ProfileType.Gaming, new ProfileService(power, null, ProfileType.Gaming).Current);
        Assert.Equal(ProfileType.Performance, new ProfileService(power, null, ProfileType.Battery).Current);
    }

    [Fact]
    public void RealPowerSettingCanBeChangedAndRestored()
    {
        if (!OperatingSystem.IsWindows()) return;
        var power = new WindowsPowerModeController();
        var before = power.GetMode();
        Assert.NotNull(before);
        try
        {
            Assert.True(power.SetMode(PowerMode.HighPerformance));
            Assert.Equal(PowerMode.HighPerformance, power.GetMode());
            Assert.True(power.SetMode(PowerMode.Balanced));
            Assert.Equal(PowerMode.Balanced, power.GetMode());
        }
        finally
        {
            power.SetMode(before!.Value);
        }
    }
}

public class AutomationActionTests
{
    private readonly EventBus _bus = new();
    private readonly List<NotificationRequestedEvent> _notifications = new();

    public AutomationActionTests() => _bus.Subscribe<NotificationRequestedEvent>(_notifications.Add);

    private static WorkflowRule Rule(TriggerType trigger, string value, params ActionDefinition[] actions) => new()
    {
        Name = "Test", Trigger = new TriggerDefinition { Type = trigger, TargetValue = value }, Actions = actions.ToList()
    };

    private static ActionDefinition Notify(string text = "hi") => new() { Type = ActionType.ShowNotification, ParameterValue = text };

    private async Task<AutomationEngineService> EngineWith(WorkflowRule rule, ISystemCleaner? cleaner = null, ICommandRunner? commands = null)
    {
        var engine = new AutomationEngineService(_bus, cleaner: cleaner, commands: commands);
        foreach (var builtIn in engine.GetWorkflows()) await engine.DeleteWorkflowAsync(builtIn.Id);
        var added = await engine.AddWorkflowAsync(rule);
        Assert.True(added.Success, added.Message);
        return engine;
    }

    [Fact]
    public async Task FailedActionIsReportedAndItsSuccessMessageIsNotShown()
    {
        var engine = await EngineWith(Rule(TriggerType.ProcessStarted, "app",
            new ActionDefinition { Type = ActionType.PurgeTempCache }, Notify("Files were deleted.")));

        Assert.Equal(0, await engine.ProcessTriggerAsync(TriggerType.ProcessStarted, "app.exe"));
        var shown = Assert.Single(_notifications);
        Assert.Equal("Warning", shown.Severity);
        Assert.DoesNotContain("Files were deleted.", shown.Message);
    }

    [Fact]
    public async Task BatteryRuleRunsOncePerDischarge()
    {
        var engine = await EngineWith(Rule(TriggerType.BatteryThreshold, "20", Notify()));

        Assert.Equal(0, await engine.ProcessTriggerAsync(TriggerType.BatteryThreshold, "21"));
        Assert.Equal(1, await engine.ProcessTriggerAsync(TriggerType.BatteryThreshold, "20"));
        Assert.Equal(0, await engine.ProcessTriggerAsync(TriggerType.BatteryThreshold, "19"));
        engine.ResetBatteryTriggers();
        Assert.Equal(1, await engine.ProcessTriggerAsync(TriggerType.BatteryThreshold, "18"));
    }

    [Theory]
    [InlineData(TriggerType.ProcessStarted, @"C:\Games\Steam.exe", "steam", 1)]
    [InlineData(TriggerType.ProcessStarted, "steam.exe", "steamwebhelper", 0)]
    [InlineData(TriggerType.TimeSchedule, "9:05", "09:05", 1)]
    [InlineData(TriggerType.TimeSchedule, "9:05", "19:05", 0)]
    [InlineData(TriggerType.NetworkConnected, "Home", "home", 1)]
    [InlineData(TriggerType.NetworkConnected, "Home", "Cafe", 0)]
    [InlineData(TriggerType.NetworkConnected, "", "Cafe", 1)]
    public async Task TriggersMatchTheirValue(TriggerType type, string wanted, string actual, int runs)
    {
        var engine = await EngineWith(Rule(type, wanted, Notify()));
        Assert.Equal(runs, await engine.ProcessTriggerAsync(type, actual));
    }

    [Theory]
    [InlineData("22:00-06:00", "23:30", true)]
    [InlineData("22:00-06:00", "05:00", true)]
    [InlineData("22:00-06:00", "12:00", false)]
    [InlineData("09:00-17:00", "12:00", true)]
    [InlineData("nonsense", "12:00", false)]
    public void TimeWindowMaySpanMidnight(string window, string now, bool expected) =>
        Assert.Equal(expected, AutomationEngineService.IsWithinTimeWindow(window, TimeOnly.Parse(now)));

    [Theory]
    [InlineData(TriggerType.BatteryThreshold, "abc", ActionType.ShowNotification, "hi")]
    [InlineData(TriggerType.TimeSchedule, "25:99", ActionType.ShowNotification, "hi")]
    [InlineData(TriggerType.ProcessStarted, "", ActionType.ShowNotification, "hi")]
    [InlineData(TriggerType.Manual, "", ActionType.SwitchProfile, "Turbo")]
    [InlineData(TriggerType.Manual, "", ActionType.SwitchProfile, "99")]
    [InlineData(TriggerType.Manual, "", ActionType.RunPowerShellScript, "task.ps1")]
    [InlineData(TriggerType.Manual, "", ActionType.KillProcess, "WinForge.App.exe")]
    public async Task RulesThatCannotWorkAreRefused(TriggerType trigger, string value, ActionType action, string parameter)
    {
        var engine = new AutomationEngineService(_bus);
        var result = await engine.AddWorkflowAsync(Rule(trigger, value, new ActionDefinition { Type = action, ParameterValue = parameter }));
        Assert.False(result.Success);
    }

    [Fact]
    public async Task CleanerActionDeletesOldTemporaryFilesAndNeverTheRecycleBin()
    {
        var cleaner = new FakeCleaner();
        var engine = await EngineWith(Rule(TriggerType.TimeSchedule, "18:00", new ActionDefinition { Type = ActionType.PurgeTempCache }), cleaner);

        Assert.Equal(1, await engine.ProcessTriggerAsync(TriggerType.TimeSchedule, "18:00"));
        Assert.Equal(new[] { "temp" }, cleaner.Cleaned);
    }

    [Fact]
    public async Task ScriptErrorsAreReported()
    {
        var script = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(script, "exit 3");
        try
        {
            ICommandRunner runner = OperatingSystem.IsWindows() ? new CommandRunner() : new FailingRunner();
            var engine = await EngineWith(Rule(TriggerType.Manual, "", new ActionDefinition { Type = ActionType.RunPowerShellScript, ParameterValue = script }), commands: runner);
            var result = await engine.ExecuteWorkflowAsync(engine.GetWorkflows()[0].Id);
            Assert.False(result.Success);
            Assert.Contains("error 3", result.Message);
        }
        finally
        {
            File.Delete(script);
        }
    }

    private class FailingRunner : ICommandRunner
    {
        public string? Find(string fileName) => null;
        public Task<(int ExitCode, string Output)> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult((3, string.Empty));
        public Task<int?> RunElevatedAsync(string program, string arguments, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private class FakeCleaner : ISystemCleaner
    {
        public List<string> Cleaned { get; } = new();

        public Task<IReadOnlyList<JunkCategoryItem>> ScanJunkAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<JunkCategoryItem>>(new[]
            {
                new JunkCategoryItem { Id = "temp", FileCount = 2 },
                new JunkCategoryItem { Id = "recycle_bin", FileCount = 5, IsSelected = false }
            });

        public Task<SystemCleanResult> CleanJunkAsync(IReadOnlyList<JunkCategoryItem> categories, int olderThanHours, CancellationToken cancellationToken = default)
        {
            Assert.True(olderThanHours >= 24);
            Cleaned.AddRange(categories.Select(c => c.Id));
            return Task.FromResult(new SystemCleanResult { TotalFilesDeleted = 2 });
        }

        public ActionPreview GenerateCleanPreview(IReadOnlyList<JunkCategoryItem> categories) => throw new NotSupportedException();
        public Task<ActionResult> FlushDnsAsync() => throw new NotSupportedException();
        public Task<ActionResult> RestartExplorerAsync() => throw new NotSupportedException();
        public Task<IReadOnlyList<WindowsServiceItem>> GetEssentialServicesAsync() => throw new NotSupportedException();
        public Task<ActionResult> RestartServiceAsync(string serviceName) => throw new NotSupportedException();
        public Task<DiskHealthStatus> CheckDiskHealthAsync(string driveLetter = "C:") => throw new NotSupportedException();
    }
}

public class AutomationTriggerMonitorTests
{
    private class FakeSignals : IAutomationSignals
    {
        public HashSet<string> Processes { get; } = new(StringComparer.OrdinalIgnoreCase) { "explorer" };
        public (int, bool)? Battery { get; set; }
        public string? Network { get; set; }
        public IReadOnlySet<string> GetProcessNames() => new HashSet<string>(Processes, StringComparer.OrdinalIgnoreCase);
        public (int Percent, bool Discharging)? GetBattery() => Battery;
        public string? GetNetworkName() => Network;
    }

    private static readonly DateTime Noon = new(2026, 1, 5, 12, 0, 0);
    private readonly FakeSignals _signals = new();

    private async Task<(AutomationEngineService, AutomationTriggerMonitor)> Create(TriggerType type, string value)
    {
        var engine = new AutomationEngineService(new EventBus());
        foreach (var rule in engine.GetWorkflows()) await engine.DeleteWorkflowAsync(rule.Id);
        await engine.AddWorkflowAsync(new WorkflowRule { Id = "r", Name = "r", Trigger = new TriggerDefinition { Type = type, TargetValue = value } });
        return (engine, new AutomationTriggerMonitor(engine, _signals));
    }

    private static async Task<int> Look(AutomationTriggerMonitor monitor, DateTime now) => (await Task.WhenAll(monitor.Look(now))).Sum();

    [Fact]
    public async Task ProgramStartRunsOnceAndNotForProgramsAlreadyOpen()
    {
        var (_, monitor) = await Create(TriggerType.ProcessStarted, "game.exe");
        _signals.Processes.Add("game");
        Assert.Equal(0, await Look(monitor, Noon));
        _signals.Processes.Remove("game");
        Assert.Equal(0, await Look(monitor, Noon));
        _signals.Processes.Add("game");
        Assert.Equal(1, await Look(monitor, Noon));
        Assert.Equal(0, await Look(monitor, Noon));
    }

    [Fact]
    public async Task ProgramExitRuns()
    {
        var (_, monitor) = await Create(TriggerType.ProcessExited, "explorer");
        Assert.Equal(0, await Look(monitor, Noon));
        _signals.Processes.Clear();
        Assert.Equal(1, await Look(monitor, Noon));
    }

    [Fact]
    public async Task ScheduleRunsExactlyOnceEvenIfALookIsLate()
    {
        var (_, monitor) = await Create(TriggerType.TimeSchedule, "12:01");
        Assert.Equal(0, await Look(monitor, Noon.AddSeconds(58)));
        Assert.Equal(1, await Look(monitor, Noon.AddSeconds(70)));
        Assert.Equal(0, await Look(monitor, Noon.AddSeconds(73)));
        Assert.Equal(1, await Look(monitor, Noon.AddDays(1).AddMinutes(2)));
    }

    [Fact]
    public async Task ScheduleMissedWhileAsleepIsNotRunLater()
    {
        var (_, monitor) = await Create(TriggerType.TimeSchedule, "12:01");
        await Look(monitor, Noon);
        Assert.Equal(0, await Look(monitor, Noon.AddHours(5)));
    }

    [Fact]
    public async Task BatteryOnlyCountsWhileDischarging()
    {
        var (_, monitor) = await Create(TriggerType.BatteryThreshold, "20");
        _signals.Battery = (10, false);
        Assert.Equal(0, await Look(monitor, Noon));
        _signals.Battery = (10, true);
        Assert.Equal(1, await Look(monitor, Noon));
        Assert.Equal(0, await Look(monitor, Noon));
    }

    [Fact]
    public async Task NetworkRunsWhenItChanges()
    {
        var (_, monitor) = await Create(TriggerType.NetworkConnected, "Home");
        Assert.Equal(0, await Look(monitor, Noon));
        _signals.Network = "Home";
        Assert.Equal(1, await Look(monitor, Noon));
        Assert.Equal(0, await Look(monitor, Noon));
    }
}

public class AutomationRuleRepositoryTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"winforge_rules_{Guid.NewGuid():N}.db");
    private readonly AutomationRuleRepository _store;

    public AutomationRuleRepositoryTests()
    {
        var db = new DatabaseInitializer(_path);
        db.Initialize();
        _store = new AutomationRuleRepository(db);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Fact]
    public async Task RulesSurviveARestart()
    {
        var first = new AutomationEngineService(new EventBus(), _store);
        await first.DeleteWorkflowAsync("rule-gaming-tuner");
        await first.ToggleWorkflowAsync("rule-dev-cache-cleaner");
        await first.AddWorkflowAsync(new WorkflowRule
        {
            Id = "mine", Name = "Mine", Description = "About",
            Trigger = new TriggerDefinition { Type = TriggerType.TimeSchedule, TargetValue = "07:30" },
            Conditions = { new ConditionDefinition { Type = ConditionType.TimeWindow, ExpectedValue = "00:00-23:59" } },
            Actions = { new ActionDefinition { Type = ActionType.ShowNotification, ParameterValue = "Good morning" } }
        });
        await first.ExecuteWorkflowAsync("mine");

        var second = new AutomationEngineService(new EventBus(), _store).GetWorkflows();

        Assert.Equal(new[] { "rule-battery-saver", "rule-dev-cache-cleaner", "mine" }, second.Select(r => r.Id));
        Assert.True(second[1].IsEnabled);
        var mine = second[2];
        Assert.Equal("About", mine.Description);
        Assert.Equal("07:30", mine.Trigger.TargetValue);
        Assert.Equal(ConditionType.TimeWindow, Assert.Single(mine.Conditions).Type);
        Assert.Equal("Good morning", Assert.Single(mine.Actions).ParameterValue);
        Assert.Equal(1, mine.ExecutionCount);
        Assert.NotNull(mine.LastTriggeredAt);
    }

    [Fact]
    public async Task DeletingEveryRuleDoesNotBringTheBuiltInOnesBack()
    {
        var engine = new AutomationEngineService(new EventBus(), _store);
        foreach (var rule in engine.GetWorkflows()) await engine.DeleteWorkflowAsync(rule.Id);
        Assert.Empty(new AutomationEngineService(new EventBus(), _store).GetWorkflows());
    }
}
