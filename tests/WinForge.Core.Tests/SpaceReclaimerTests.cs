using WinForge.Core.Maintenance;
using WinForge.Core.Safety;
using WinForge.Core.Storage;
using Xunit;
using Xunit.Abstractions;

namespace WinForge.Core.Tests;

public class SpaceReclaimerTests : IDisposable
{
    private sealed class FakeRunner : ICommandRunner
    {
        public Dictionary<string, Func<(int, string)>> Commands { get; } = new();
        public List<string> Ran { get; } = new();
        public Func<int?> Elevated { get; set; } = () => 0;

        public string? Find(string fileName) => Commands.Keys.Any(k => k.StartsWith(fileName + " ")) ? fileName : null;

        public Task<(int ExitCode, string Output)> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            var command = $"{program} {string.Join(" ", arguments)}";
            Ran.Add(command);
            return Task.FromResult(Commands[command]());
        }

        public Task<int?> RunElevatedAsync(string program, string arguments, CancellationToken cancellationToken = default)
        {
            Ran.Add(arguments);
            return Task.FromResult(Elevated());
        }
    }

    private sealed class TestReclaimer(ICommandRunner runner, string drive) : SpaceReclaimer(runner)
    {
        protected override string SystemDrive => drive;
    }

    private readonly ITestOutputHelper _output;
    private readonly FakeRunner _runner = new();
    private readonly string _root = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "WinForge_Reclaim_" + Guid.NewGuid().ToString("N"))).FullName;
    private TestReclaimer Reclaimer => new(_runner, _root);

    public SpaceReclaimerTests(ITestOutputHelper output) => _output = output;

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private string Make(int size, params string[] parts)
    {
        var path = Path.Combine(parts.Prepend(_root).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    private const int Big = 20 * 1024 * 1024;

    [Fact]
    public async Task ToolCacheShowsSizeBeforeAndAfter()
    {
        var file = Make(Big, "npm", "_cacache", "data");
        _runner.Commands["npm.cmd config get cache"] = () => (0, Path.Combine(_root, "npm") + "\r\n");
        _runner.Commands["npm.cmd cache clean --force"] = () => { File.Delete(file); return (0, ""); };

        var option = Assert.Single(await Reclaimer.GetOptionsAsync());
        Assert.Equal(Big, option.SizeBytes);
        var result = await Reclaimer.RunAsync(option);

        Assert.True(result.Success, result.Message);
        Assert.Contains("20 MB before, 0 B after", result.Message);
    }

    [Fact]
    public async Task FailedCommandIsReported()
    {
        Make(Big, "pip", "data");
        _runner.Commands["py.exe -m pip cache dir"] = () => (0, Path.Combine(_root, "pip"));
        _runner.Commands["py.exe -m pip cache purge"] = () => (1, "ERROR: cache is disabled");

        var result = await Reclaimer.RunAsync(Assert.Single(await Reclaimer.GetOptionsAsync()));
        Assert.False(result.Success);
        Assert.Contains("cache is disabled", result.Message);
    }

    [Fact]
    public async Task BrokenToolDoesNotHideOthers()
    {
        Make(Big, "nuget", "data");
        _runner.Commands["npm.cmd config get cache"] = () => throw new IOException("broken");
        _runner.Commands["dotnet.exe nuget locals all --list"] = () => (0, $"http-cache: {Path.Combine(_root, "none")}\nglobal-packages: {Path.Combine(_root, "nuget")}\n");
        Assert.Equal("nuget", Assert.Single(await Reclaimer.GetOptionsAsync()).Id);
    }

    [Fact]
    public async Task DockerTouchesOnlyTheBuildCache()
    {
        var size = "1.5GB (80%)";
        _runner.Commands["docker.exe system df --format {{.Type}}|{{.Reclaimable}}"] = () => (0, $"Images|9GB (90%)\nLocal Volumes|3GB\nBuild Cache|{size}\n");
        _runner.Commands["docker.exe builder prune --force"] = () => { size = "0B"; return (0, ""); };

        var option = Assert.Single(await Reclaimer.GetOptionsAsync());
        Assert.Equal(1_500_000_000, option.SizeBytes);
        Assert.True((await Reclaimer.RunAsync(option)).Success);
        Assert.All(_runner.Ran, c => Assert.True(c.Contains("system df") || c.Contains("builder prune")));
    }

    [Fact]
    public async Task HibernationExplainsItselfAndHandlesADeclinedPrompt()
    {
        var file = Make(Big, "hiberfil.sys");
        var option = Assert.Single(await Reclaimer.GetOptionsAsync());
        Assert.Contains("Fast Startup", option.Explanation);

        _runner.Elevated = () => null;
        Assert.Contains("declined", (await Reclaimer.RunAsync(option)).Message);

        _runner.Elevated = () => { File.Delete(file); return 0; };
        var result = await Reclaimer.RunAsync(option);
        Assert.True(result.Success, result.Message);
        Assert.Contains("turn it back on", result.Message);
    }

    [Fact]
    public async Task WindowsLeftoversAreNeverDeletedByWinForge()
    {
        var file = Make(Big, "Windows.old", "data");
        var option = Assert.Single(await Reclaimer.GetOptionsAsync());
        Assert.True(option.OpensWindowsSettings);
        Assert.False((await Reclaimer.RunAsync(option)).Success);
        Assert.True(File.Exists(file));
        Assert.Empty(_runner.Ran);
    }

    [Fact]
    public async Task BrowserCachesCoverEveryProfileAndNothingPersonal()
    {
        foreach (var profile in new[] { "Default", "Profile 1" })
        {
            Make(1, "Google", "Chrome", "User Data", profile, "Preferences");
            Make(1, "Google", "Chrome", "User Data", profile, "History");
            Make(1, "Google", "Chrome", "User Data", profile, "Cache", "Cache_Data", "f_1");
        }
        Make(1, "Google", "Chrome", "User Data", "Crashpad", "Cache", "Cache_Data", "x"); // Not a profile
        Make(1, "Mozilla", "Firefox", "Profiles", "abc.default", "cache2", "entries", "1");

        var found = BrowserCaches.Find(_root).ToList();
        Assert.Equal(new[] { "chrome_cache", "firefox_cache" }, found.Select(f => f.Id));
        Assert.Equal(2, found[0].TargetPaths.Count);
        Assert.All(found.SelectMany(f => f.TargetPaths), p => Assert.Contains("cache", Path.GetFileName(p), StringComparison.OrdinalIgnoreCase));
        await Task.CompletedTask;
    }

    /// <summary>Really cleans the npm and pip caches, so it only runs on a throwaway build machine.</summary>
    [Fact]
    public async Task RealToolsCleanTheirCaches()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("WINFORGE_FULL_SCAN") == null ||
            Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;

        var runner = new CommandRunner();
        foreach (var (program, arguments) in new[] { ("npm.cmd", new[] { "config", "get", "cache" }), ("pip.exe", new[] { "cache", "dir" }) })
        {
            var (_, output) = await runner.RunAsync(runner.Find(program)!, arguments, TimeSpan.FromMinutes(1));
            _output.WriteLine($"{program}: {output.Trim()}");
        }

        var (_, npmFolder) = await runner.RunAsync(runner.Find("npm.cmd")!, new[] { "config", "get", "cache" }, TimeSpan.FromMinutes(1));
        var seeded = Path.Combine(npmFolder.Trim(), "_cacache", "tmp", "winforge-test.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(seeded)!);
        File.WriteAllBytes(seeded, new byte[Big]);

        var reclaimer = new SpaceReclaimer();
        var options = await reclaimer.GetOptionsAsync();
        foreach (var option in options) _output.WriteLine($"{option.FormattedSize,10}  {option.Name}");

        var result = await reclaimer.RunAsync(options.Single(o => o.Id == "npm"));
        _output.WriteLine(result.Message);
        Assert.True(result.Success, result.Message);
        Assert.False(File.Exists(seeded));
    }
}
