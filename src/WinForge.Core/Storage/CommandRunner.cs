using System.ComponentModel;
using System.Diagnostics;

namespace WinForge.Core.Storage;

public interface ICommandRunner
{
    /// <summary>Full path of a program on PATH, or null.</summary>
    string? Find(string fileName);

    Task<(int ExitCode, string Output)> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default);

    /// <summary>Runs a Windows tool as administrator. Windows asks the user first. Null if they declined.</summary>
    Task<int?> RunElevatedAsync(string program, string arguments, CancellationToken cancellationToken = default);
}

public class CommandRunner : ICommandRunner
{
    public string? Find(string fileName)
    {
        // Only absolute folders: a program in the current folder must never be picked up.
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .Select(d => Path.Combine(d, fileName))
            .FirstOrDefault(File.Exists);
    }

    public async Task<(int ExitCode, string Output)> RunAsync(
        string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            // Some tools read settings from the current folder, so use a neutral one.
            WorkingDirectory = Environment.SystemDirectory
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new IOException($"Could not start {program}.");
        process.StandardInput.Close();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var errors = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            var text = await output;
            return (process.ExitCode, process.ExitCode == 0 ? text : $"{text}\n{await errors}");
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"{Path.GetFileName(program)} did not finish in time.");
        }
    }

    public async Task<int?> RunElevatedAsync(string program, string arguments, CancellationToken cancellationToken = default)
    {
        const int cancelledByUser = 1223;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            }) ?? throw new IOException($"Could not start {program}.");
            await process.WaitForExitAsync(cancellationToken);
            return process.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == cancelledByUser)
        {
            return null;
        }
    }
}
