using WinForge.Common.Models;
using WinForge.Core.Actions;
using WinForge.Core.Events;
using WinForge.Core.Files;
using WinForge.Core.Privacy;
using WinForge.Core.Security;
using WinForge.Core.Storage;
using Xunit;

namespace WinForge.Core.Tests;

public class SecurityPrivacyAndUndoTests
{
    private class DecliningRunner : ICommandRunner
    {
        public List<string> Asked { get; } = new();
        public string? Find(string fileName) => null;
        public Task<(int ExitCode, string Output)> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<int?> RunElevatedAsync(string program, string arguments, CancellationToken cancellationToken = default)
        {
            Asked.Add(arguments);
            return Task.FromResult<int?>(null);
        }
    }

    [Theory]
    [InlineData(397568u, true, true)]    // 0x061100: Defender on, up to date
    [InlineData(397584u, true, false)]   // 0x061110: on, old definitions
    [InlineData(393472u, false, true)]   // 0x060100: Defender off, next to another antivirus
    [InlineData(266240u, true, true)]    // 0x041000: another antivirus on
    public void AntivirusState_IsReadFromTheRightBits(uint state, bool isOn, bool isUpToDate) =>
        Assert.Equal((isOn, isUpToDate), SecurityMonitorService.ReadProductState(state));

    [Fact]
    public void Hardening_ChangesOnlyWhatIsOff()
    {
        Assert.Empty(SecurityMonitorService.GetHardeningSteps(new SecurityShieldStatus { IsFirewallActive = true, IsUacOptimal = true, IsUsbAutorunDisabled = true }));
        var step = Assert.Single(SecurityMonitorService.GetHardeningSteps(new SecurityShieldStatus { IsUacOptimal = true, IsUsbAutorunDisabled = true }));
        Assert.Contains("firewall", step.Description);
    }

    [Fact]
    public async Task SecurityStatus_CountsOnlyWhatWindowsAnswered()
    {
        if (!OperatingSystem.IsWindows()) return;
        var status = await new SecurityMonitorService().GetSecurityShieldStatusAsync();
        Assert.InRange(status.TotalChecksCount, 1, 5);
        Assert.InRange(status.PassedChecksCount, 0, status.TotalChecksCount);
        foreach (var message in new[] { status.AntivirusStatusMessage, status.FirewallStatusMessage, status.UacStatusMessage, status.BitLockerStatusMessage, status.UsbStatusMessage })
        {
            Assert.NotEmpty(message);
        }
        Assert.NotEqual("The firewall could not be checked.", status.FirewallStatusMessage);
    }

    [Fact]
    public async Task Hardening_DeclinedByTheUser_IsNotReportedAsDone()
    {
        if (!OperatingSystem.IsWindows()) return;
        var runner = new DecliningRunner();
        var service = new SecurityMonitorService(runner);
        var isNeeded = SecurityMonitorService.GetHardeningSteps(await service.GetSecurityShieldStatusAsync()).Count > 0;
        Assert.Equal(!isNeeded, (await service.HardenSecuritySettingsAsync()).Success);
        Assert.Equal(isNeeded ? 1 : 0, runner.Asked.Count);
    }

    [Fact]
    public async Task ActivityHistory_DeclinedByTheUser_IsNotReportedAsDone()
    {
        if (!OperatingSystem.IsWindows()) return;
        var result = await new PrivacyService(new DecliningRunner()).ToggleSettingAsync("activity-history");
        Assert.False(result.Success);
        Assert.Contains("permission", result.Message);
    }

    [Fact]
    public async Task PrivacySetting_IsReallyChangedAndPutBack()
    {
        if (!OperatingSystem.IsWindows()) return;
        var service = new PrivacyService();
        bool Read() => service.GetPrivacySettings().First(s => s.Id == "feedback-frequency").IsPrivate;
        var before = Read();
        Assert.True((await service.ToggleSettingAsync("feedback-frequency")).Success);
        Assert.Equal(!before, Read());
        Assert.True((await service.ToggleSettingAsync("feedback-frequency")).Success);
        Assert.Equal(before, Read());
    }

    [Fact]
    public async Task RenameAndOrganize_CanBeUndoneFromTheAuditLog()
    {
        // Not in the temp folder: WinForge may refuse to work in some of those.
        var folder = Path.Combine(AppContext.BaseDirectory, $"undo_{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            var rename = new BulkRenameEngine();
            var organizer = new FileOrganizerService();
            var engine = new ActionEngine(new EventBus());
            FileUndoActions.Register(engine, rename, organizer);

            var original = Path.Combine(folder, "photo.txt");
            File.WriteAllText(original, "x");
            var result = await rename.ExecuteRenameAsync(rename.GeneratePreview(new[] { original }, new RenameRule { FindText = "photo", ReplaceText = "renamed" }));
            Assert.True(result.Success, result.Message);
            Assert.False(File.Exists(original));

            var manifest = Assert.IsType<string>(result.UndoPayloadJson);
            Assert.True((await engine.UndoAsync(1, FileUndoActions.Rename, manifest)).Success);
            Assert.True(File.Exists(original));
            Assert.False((await engine.UndoAsync(1, FileUndoActions.Rename, manifest)).Success); // Nothing is left to undo

            var organized = await organizer.ExecuteOrganizationAsync(await organizer.PreviewOrganizationAsync(folder, OrganizationStrategy.ByCategory));
            Assert.False(File.Exists(original));
            Assert.True((await engine.UndoAsync(2, FileUndoActions.Organize, organized.ManifestPath!)).Success);
            Assert.True(File.Exists(original));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
