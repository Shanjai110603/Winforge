using System.Globalization;
using System.Text.RegularExpressions;
using WinForge.Common.Models;
using WinForge.Core.Safety;

namespace WinForge.Core.Storage;

public class ReclaimOption
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Explanation { get; init; } = string.Empty;
    public long SizeBytes { get; init; }

    /// <summary>What will run, shown to the user before they agree.</summary>
    public string Command { get; init; } = string.Empty;

    /// <summary>Folders the command empties.</summary>
    public IReadOnlyList<string> Paths { get; init; } = Array.Empty<string>();

    /// <summary>True when WinForge only opens the Windows page where the user does it.</summary>
    public bool OpensWindowsSettings { get; init; }

    public string FormattedSize => DeletionAdvisor.FormatBytes(SizeBytes);
    public string ButtonText => OpensWindowsSettings ? "Open Windows Settings" : "Free up...";
}

public interface ISpaceReclaimer
{
    Task<IReadOnlyList<ReclaimOption>> GetOptionsAsync(CancellationToken cancellationToken = default);
    Task<ActionResult> RunAsync(ReclaimOption option, CancellationToken cancellationToken = default);
}

/// <summary>
/// Frees space that must not simply be deleted, by running the cleanup command of the tool that owns it.
/// </summary>
public partial class SpaceReclaimer : ISpaceReclaimer
{
    private const long MinimumBytes = 10 * 1024 * 1024;
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CleanTimeout = TimeSpan.FromMinutes(15);

    private readonly ICommandRunner _runner;

    public SpaceReclaimer(ICommandRunner? runner = null)
    {
        _runner = runner ?? new CommandRunner();
    }

    protected virtual string SystemDrive => Path.GetPathRoot(Environment.SystemDirectory) ?? string.Empty;

    public async Task<IReadOnlyList<ReclaimOption>> GetOptionsAsync(CancellationToken cancellationToken = default)
    {
        var found = await Task.WhenAll(
            Try(() => NpmAsync(cancellationToken)),
            Try(() => PipAsync(cancellationToken)),
            Try(() => NuGetAsync(cancellationToken)),
            Try(() => DockerAsync(cancellationToken)),
            Try(() => Task.Run(Hibernation, cancellationToken)),
            Try(() => Task.Run(WindowsCleanup, cancellationToken)));

        return found.OfType<ReclaimOption>()
            .Where(o => o.SizeBytes >= MinimumBytes)
            .OrderByDescending(o => o.SizeBytes)
            .ToList();

        // A broken or slow tool must not hide the others.
        async Task<ReclaimOption?> Try(Func<Task<ReclaimOption?>> find)
        {
            try { return await find(); }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested) { return null; }
        }
    }

    public async Task<ActionResult> RunAsync(ReclaimOption option, CancellationToken cancellationToken = default)
    {
        try
        {
            foreach (var path in option.Paths) PathGuard.ThrowIfKept(path);

            switch (option.Id)
            {
                case "npm":
                    await RunToolAsync("npm.cmd", new[] { "cache", "clean", "--force" }, cancellationToken);
                    break;
                case "pip":
                    await RunToolAsync(PipProgram()?.Program, PipProgram()?.Prefix.Concat(new[] { "cache", "purge" }).ToArray() ?? Array.Empty<string>(), cancellationToken);
                    break;
                case "nuget":
                    await RunToolAsync("dotnet.exe", new[] { "nuget", "locals", "all", "--clear" }, cancellationToken);
                    break;
                case "docker":
                    await RunToolAsync("docker.exe", new[] { "builder", "prune", "--force" }, cancellationToken);
                    break;
                case "hibernation":
                    var exitCode = await _runner.RunElevatedAsync(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), "/hibernate off", cancellationToken);
                    if (exitCode == null) return ActionResult.Fail("Administrator permission was declined. Nothing was changed.");
                    if (exitCode != 0) return ActionResult.Fail($"Windows could not turn off hibernation (code {exitCode}).");
                    break;
                default:
                    return ActionResult.Fail("This is cleaned in Windows Settings.");
            }

            var after = await MeasureAsync(option, cancellationToken);
            var freed = Math.Max(0, option.SizeBytes - after);
            var message = $"{option.Name}: {option.FormattedSize} before, {DeletionAdvisor.FormatBytes(after)} after. Freed {DeletionAdvisor.FormatBytes(freed)}.";
            if (option.Id == "hibernation") message += " To turn it back on, run as administrator: powercfg /hibernate on";
            if (option.Id == "docker") message += " Docker reuses this space itself. Windows gets it back only when Docker's disk file is compacted.";
            return freed > 0 ? ActionResult.Ok(message) : ActionResult.Fail(message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ActionResult.Fail($"{option.Name}: {ex.Message}");
        }
    }

    private async Task RunToolAsync(string? program, string[] arguments, CancellationToken ct)
    {
        var (exitCode, output) = await AskAsync(program, arguments, CleanTimeout, ct)
            ?? throw new IOException("The program is no longer installed.");
        if (exitCode == 0) return;
        var reason = output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        throw new IOException($"The cleanup command failed (code {exitCode}). {reason}");
    }

    private async Task<(int ExitCode, string Output)?> AskAsync(string? program, string[] arguments, TimeSpan timeout, CancellationToken ct)
    {
        var path = program == null ? null : _runner.Find(program);
        return path == null ? null : await _runner.RunAsync(path, arguments, timeout, ct);
    }

    private async Task<string?> QueryAsync(string? program, string[] arguments, CancellationToken ct) =>
        await AskAsync(program, arguments, QueryTimeout, ct) is { ExitCode: 0 } answer ? answer.Output : null;

    private async Task<long> MeasureAsync(ReclaimOption option, CancellationToken ct)
    {
        if (option.Id == "docker") return await DockerBuildCacheAsync(ct) ?? 0;
        return await Task.Run(() => option.Paths.Sum(p => Measure(p, ct)), ct);
    }

    private static long Measure(string path, CancellationToken ct = default)
    {
        if (File.Exists(path)) return new FileInfo(path).Length;
        if (!Directory.Exists(path)) return 0;
        long total = 0;
        foreach (var file in PathGuard.EnumerateFiles(new DirectoryInfo(path), cancellationToken: ct))
        {
            try { total += file.Length; } catch (IOException) { }
        }
        return total;
    }

    private async Task<ReclaimOption?> NpmAsync(CancellationToken ct)
    {
        var folder = LastPath(await QueryAsync("npm.cmd", new[] { "config", "get", "cache" }, ct));
        if (folder == null) return null;
        // npm also keeps its logs here; the command empties only the package cache.
        folder = Path.Combine(folder, "_cacache");
        return new ReclaimOption
        {
            Id = "npm", Name = "npm package cache", Command = "npm cache clean --force", Paths = new[] { folder }, SizeBytes = Measure(folder, ct),
            Explanation = "Copies of downloaded packages. Your projects keep working; npm downloads packages again when needed."
        };
    }

    private (string Program, string[] Prefix)? PipProgram() =>
        _runner.Find("pip.exe") != null ? ("pip.exe", Array.Empty<string>())
        : _runner.Find("py.exe") != null ? ("py.exe", new[] { "-m", "pip" })
        : null;

    private async Task<ReclaimOption?> PipAsync(CancellationToken ct)
    {
        if (PipProgram() is not { } pip) return null;
        var folder = LastPath(await QueryAsync(pip.Program, pip.Prefix.Concat(new[] { "cache", "dir" }).ToArray(), ct));
        if (folder == null) return null;
        return new ReclaimOption
        {
            Id = "pip", Name = "Python package cache", Command = "pip cache purge", Paths = new[] { folder }, SizeBytes = Measure(folder, ct),
            Explanation = "Copies of downloaded packages. Installed packages are not touched."
        };
    }

    private async Task<ReclaimOption?> NuGetAsync(CancellationToken ct)
    {
        // Lines look like "global-packages: C:\Users\me\.nuget\packages\".
        var output = await QueryAsync("dotnet.exe", new[] { "nuget", "locals", "all", "--list" }, ct);
        var folders = (output ?? string.Empty)
            .Split('\n', StringSplitOptions.TrimEntries)
            .Select(line => line.IndexOf(": ", StringComparison.Ordinal) is var i and > 0 ? line[(i + 2)..].Trim() : string.Empty)
            .Where(p => p.Length > 0 && Path.IsPathFullyQualified(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (folders.Count == 0) return null;
        return new ReclaimOption
        {
            Id = "nuget", Name = ".NET package cache (NuGet)", Command = "dotnet nuget locals all --clear", Paths = folders, SizeBytes = folders.Sum(f => Measure(f, ct)),
            Explanation = "Downloaded .NET packages. They download again at the next build, so you need an internet connection then. Close Visual Studio first."
        };
    }

    private async Task<ReclaimOption?> DockerAsync(CancellationToken ct)
    {
        if (await DockerBuildCacheAsync(ct) is not { } size) return null;
        return new ReclaimOption
        {
            Id = "docker", Name = "Docker build cache", Command = "docker builder prune --force", SizeBytes = size,
            Explanation = "Leftover steps from building images. Your images, containers and volumes stay. The next build takes longer."
        };
    }

    private async Task<long?> DockerBuildCacheAsync(CancellationToken ct)
    {
        var output = await QueryAsync("docker.exe", new[] { "system", "df", "--format", "{{.Type}}|{{.Reclaimable}}" }, ct);
        var line = output?.Split('\n', StringSplitOptions.TrimEntries).FirstOrDefault(l => l.StartsWith("Build Cache|", StringComparison.Ordinal));
        return line == null ? null : ParseSize(line["Build Cache|".Length..]);
    }

    private ReclaimOption? Hibernation()
    {
        var file = new FileInfo(Path.Combine(SystemDrive, "hiberfil.sys"));
        if (!file.Exists) return null;
        return new ReclaimOption
        {
            Id = "hibernation", Name = "Hibernation file", Command = "powercfg /hibernate off (as administrator)", Paths = new[] { file.FullName }, SizeBytes = file.Length,
            Explanation = "Turns off Hibernate and Fast Startup, so Windows may start a little slower. On a laptop, work left open is lost if the battery runs out during sleep. Normal sleep still works, and you can turn this back on."
        };
    }

    private ReclaimOption? WindowsCleanup()
    {
        var folders = new[] { "Windows.old", "$WINDOWS.~BT", Path.Combine("Windows", "SoftwareDistribution", "Download") }
            .Select(f => Path.Combine(SystemDrive, f)).Where(Directory.Exists).ToList();
        return new ReclaimOption
        {
            Id = "windows", Name = "Old Windows and update files", Paths = folders, SizeBytes = folders.Sum(f => Measure(f)),
            OpensWindowsSettings = true,
            Explanation = "Windows removes these safely itself: choose \"Temporary files\" on the page that opens. Removing the previous Windows version means you can no longer go back to it."
        };
    }

    private static string? LastPath(string? output)
    {
        var line = output?.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return line != null && Path.IsPathFullyQualified(line) ? line : null;
    }

    [GeneratedRegex(@"^\s*([\d.]+)\s*([kKMGT]?)B")]
    private static partial Regex DockerSize();

    /// <summary>Docker prints decimal units, such as "1.24GB" or "1.24GB (50%)".</summary>
    internal static long ParseSize(string text)
    {
        var match = DockerSize().Match(text);
        if (!match.Success || !double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return 0;
        return (long)(number * match.Groups[2].Value.ToUpperInvariant() switch { "K" => 1e3, "M" => 1e6, "G" => 1e9, "T" => 1e12, _ => 1 });
    }
}
