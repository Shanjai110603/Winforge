using WinForge.Common;
using WinForge.Core.Developer;
using WinForge.Core.Media;
using WinForge.Core.Network;
using WinForge.Core.Processes;
using WinForge.Core.Storage;
using WinForge.Core.Virtualization;
using WinForge.Core.Windows;
using Xunit;

namespace WinForge.Core.Tests;

public class ToolsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wf_tools_{Guid.NewGuid():N}");

    public ToolsTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private class ElevatedRunner : ICommandRunner
    {
        public int? Answer { get; init; }
        public List<string> Asked { get; } = new();
        public string? Find(string fileName) => null;
        public Task<(int ExitCode, string Output)> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int?> RunElevatedAsync(string program, string arguments, CancellationToken cancellationToken = default)
        {
            Asked.Add(arguments);
            return Task.FromResult(Answer);
        }
    }

    [Fact]
    public void WindowsRepair_RunsBothToolsFromTheSystemFolder()
    {
        var arguments = WinForge.Core.Maintenance.WindowsRepair.GetArguments("S");
        Assert.StartsWith("/d /s /c \"", arguments); // With /s, cmd removes only the outer quotes
        Assert.EndsWith("& pause\"", arguments);
        Assert.True(arguments.IndexOf("Dism.exe", StringComparison.Ordinal) < arguments.IndexOf("sfc.exe", StringComparison.Ordinal));
    }

    [Fact]
    public void CommandLine_IsSplitLikeWindowsDoes()
    {
        Assert.Equal(new[] { @"C:\Program Files\WinForge.App.exe", "--analyze", @"D:\My Files" }, CommandLine.Split(@"""C:\Program Files\WinForge.App.exe""  --analyze ""D:\My Files"""));
        Assert.Equal(new[] { "--analyze", @"C:\" }, CommandLine.Split(@"--analyze ""C:\"""));
        Assert.Empty(CommandLine.Split(" "));
    }

    [Fact]
    public void LinuxList_IgnoresHeadingsAndMessagesInAnyLanguage()
    {
        var distros = VirtualizationService.ReadDistros("  NAME              STATE           VERSION\r\n* Ubuntu-22.04      Running         2\r\n  Oracle Linux 9    Wird beendet    1\r\n");
        Assert.Equal(new[] { "Ubuntu-22.04", "Oracle Linux 9" }, distros.Select(d => d.Name));
        Assert.True(distros[0].IsDefault && distros[0].IsRunning);
        Assert.Equal(1, distros[1].Version);
        Assert.Empty(VirtualizationService.ReadDistros("Windows Subsystem for Linux has no installed distributions.\r\nUse 'wsl.exe --list --online' to list version 2"));
    }

    [Fact]
    public async Task Dns_IsNotReportedAsChangedWithoutPermissionOrEffect()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.False((await new NetworkService(new ElevatedRunner { Answer = null }).SetDnsPresetAsync("Ethernet", DnsPreset.GooglePublic)).Success);
        Assert.False((await new NetworkService(new ElevatedRunner { Answer = 1 }).SetDnsPresetAsync("Ethernet", DnsPreset.GooglePublic)).Success);
        Assert.False((await new NetworkService(new ElevatedRunner { Answer = 0 }).SetDnsPresetAsync("No such adapter", DnsPreset.GooglePublic)).Success);

        var runner = new ElevatedRunner { Answer = 0 };
        Assert.False((await new NetworkService(runner).SetDnsPresetAsync("x\" & calc & \"", DnsPreset.GooglePublic)).Success);
        Assert.Empty(runner.Asked);
    }

    [Fact]
    public void Wifi_ReadsSecurityAndPasswordFromTheProfile()
    {
        const string profile = "<WLANProfile xmlns='http://www.microsoft.com/networking/WLAN/profile/v1'><MSM><security><authEncryption><authentication>WPA3SAE</authentication></authEncryption><sharedKey><protected>{0}</protected><keyMaterial>secret: 1</keyMaterial></sharedKey></security></MSM></WLANProfile>";
        var item = WifiProfiles.Read("Home", string.Format(profile, "true"));
        Assert.Equal("WPA3", item.Authentication);
        Assert.True(item.HasKey);
        Assert.Null(WifiProfiles.ReadPassword(string.Format(profile, "true")));
        Assert.Equal("secret: 1", WifiProfiles.ReadPassword(string.Format(profile, "false")));
        Assert.NotNull(WifiProfiles.GetAll()); // Works on a PC without Wi-Fi too
    }

    [Fact]
    public void Jwt_WithSeveralAudiencesIsValid()
    {
        static string Part(string json) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var result = new DeveloperService().InspectJwt($"{Part("""{"alg":"HS256"}""")}.{Part("""{"sub":5,"aud":["web","app"]}""")}.x");
        Assert.True(result.IsValid);
        Assert.Equal("web, app", result.Audience);
        Assert.Equal("5", result.Subject);
    }

    [Fact]
    public void Passwords_ContainEveryChosenKind()
    {
        for (var i = 0; i < 200; i++)
        {
            var password = new DeveloperService().GeneratePassword(6, true, true, true, true);
            Assert.Equal(6, password.Length);
            Assert.Contains(password, char.IsAsciiLetterUpper);
            Assert.Contains(password, char.IsAsciiLetterLower);
            Assert.Contains(password, char.IsAsciiDigit);
            Assert.Contains(password, c => !char.IsAsciiLetterOrDigit(c));
        }
    }

    [Fact]
    public void Workspaces_AreKeptWithoutWindowHandles()
    {
        var path = Path.Combine(_folder, "deep", "workspaces.json");
        Assert.Empty(new WorkspaceStore(path).Load());
        new WorkspaceStore(path).Save(new[]
        {
            new WorkspaceSnapshot { Name = "Work", Windows = { new CapturedWindowItem { Handle = 42, ProcessName = "code", Bounds = new RectBounds(1, 2, 300, 400), IsMaximized = true } } }
        });
        var saved = Assert.Single(new WorkspaceStore(path).Load());
        var window = Assert.Single(saved.Windows);
        Assert.Equal("Work", saved.Name);
        Assert.Equal(IntPtr.Zero, window.Handle);
        Assert.Equal(new RectBounds(1, 2, 300, 400), window.Bounds);
        Assert.True(window.IsMaximized);
    }

    [Fact]
    public async Task Screenshots_AreListedAfterARestartAndOnlyTheChosenAreaIsHidden()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = Path.Combine(_folder, "one.png");
        using (var picture = new System.Drawing.Bitmap(40, 30))
        {
            using (var graphics = System.Drawing.Graphics.FromImage(picture)) graphics.Clear(System.Drawing.Color.White);
            picture.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }

        var service = new MediaStudioService(_folder);
        var capture = Assert.Single(service.GetRecentCaptures());
        Assert.Equal((40, 30), (capture.Width, capture.Height));
        Assert.True((await service.RedactRegionAsync(path, new System.Drawing.Rectangle(30, 20, 500, 500))).Success);
        Assert.False((await service.RedactRegionAsync(path, new System.Drawing.Rectangle(100, 100, 5, 5))).Success);

        using var result = new System.Drawing.Bitmap(path);
        Assert.Equal(System.Drawing.Color.White.ToArgb(), result.GetPixel(29, 19).ToArgb());
        Assert.Equal(System.Drawing.Color.Black.ToArgb(), result.GetPixel(39, 29).ToArgb());
    }

    [Fact]
    public async Task Processes_ShowProcessorUseOnTheFirstLook()
    {
        using var stop = new CancellationTokenSource();
        var work = Task.Run(() => { while (!stop.IsCancellationRequested) { } });
        try
        {
            var own = (await new ProcessManager().GetProcessesAsync()).First(p => p.Id == Environment.ProcessId);
            Assert.True(own.CpuPercent > 0);
        }
        finally
        {
            stop.Cancel();
            await work;
        }
    }
}
