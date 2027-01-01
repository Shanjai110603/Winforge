using System.Diagnostics;
using WinForge.Core.Storage;
using Xunit;
using Xunit.Abstractions;

namespace WinForge.Core.Tests;

public class StorageScanTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _root = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "WinForge_Scan_" + Guid.NewGuid().ToString("N"))).FullName;

    public StorageScanTests(ITestOutputHelper output) => _output = output;

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private void Make(string relative, int size)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
    }

    // Reports synchronously, unlike Progress<T>.
    private sealed class Callback(Action action) : IProgress<(int, string)>
    {
        public void Report((int, string) value) => action();
    }

    [Fact]
    public async Task BiggestFoldersCanBeFollowedToAnyDepth()
    {
        Make("big/a/b/c/d/e/file.bin", 3_000_000);
        Make("big/tiny/file.bin", 10);
        Make("small/file.bin", 2_000_000);
        Make("top.bin", 500);

        var result = await new StorageAnalyzer().AnalyzeDirectoryAsync(_root, int.MaxValue);
        var node = result.RootNode!;
        Assert.Equal(new[] { "big", "small" }, node.Children.Select(c => c.Name));
        Assert.Equal(500, node.OwnFilesBytes);
        Assert.Equal(5_000_510, result.TotalSizeBytes); // Small folders still count in the total

        foreach (var name in new[] { "big", "a", "b", "c", "d", "e" }) node = node.Children.First(c => c.Name == name);
        Assert.Equal(3_000_000, node.TotalSizeBytes);
    }

    [Fact]
    public async Task HiddenFoldersAreMarked()
    {
        Make(".secret/inner/file.bin", 2_000_000);
        var hidden = new DirectoryInfo(Path.Combine(_root, ".secret"));
        if (OperatingSystem.IsWindows()) hidden.Attributes |= FileAttributes.Hidden;

        var root = (await new StorageAnalyzer().AnalyzeDirectoryAsync(_root)).RootNode!;
        Assert.False(root.IsHidden);
        Assert.Contains("Hidden", root.Children.Single().Details);
        Assert.True(root.Children.Single().Children.Single().IsHidden);
    }

    [Fact]
    public async Task ScanStopsWhenCancelled()
    {
        for (int i = 0; i < 250; i++) Make($"many/{i}.txt", 1);
        using var cts = new CancellationTokenSource();
        int reports = 0;
        var progress = new Callback(() => { reports++; cts.Cancel(); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new StorageAnalyzer().AnalyzeDirectoryAsync(_root, 4, progress, cts.Token));
        Assert.Equal(1, reports);
    }

    [Fact]
    public void SummaryExplainsWhatIsMissing()
    {
        const long gb = 1024L * 1024 * 1024;
        var text = new StorageScanResult
        {
            TotalSizeBytes = 80 * gb, DriveUsedBytes = 100 * gb, UnreadableFolderCount = 7, OnlineOnlyFileCount = 3
        }.Summary;
        Assert.Contains("100 GB used", text);
        Assert.Contains("The other 20 GB", text);
        Assert.Contains("7 folders could not be read", text);
        Assert.Contains("3 online-only files", text);
        Assert.DoesNotContain("Windows reports", new StorageScanResult().Summary);
    }

    [Fact]
    public async Task SparseFileCountsOnlyTheSpaceItUses()
    {
        if (!OperatingSystem.IsWindows()) return;
        Make("disk.vhdx", 10);
        var file = Path.Combine(_root, "disk.vhdx");
        using (var fsutil = Process.Start(new ProcessStartInfo("fsutil", $"sparse setflag \"{file}\"") { UseShellExecute = false })!)
        {
            fsutil.WaitForExit();
            if (fsutil.ExitCode != 0) return;
        }
        using (var stream = File.OpenWrite(file)) stream.SetLength(500_000_000);

        Assert.InRange((await new StorageAnalyzer().AnalyzeDirectoryAsync(_root)).TotalSizeBytes, 0, 10_000_000);
    }

    /// <summary>Read only. Runs only where WINFORGE_FULL_SCAN is set, because it takes minutes.</summary>
    [Fact]
    public async Task FullDriveScan()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("WINFORGE_FULL_SCAN") == null) return;
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!;

        var clock = Stopwatch.StartNew();
        var result = await new StorageAnalyzer().AnalyzeDirectoryAsync(drive, int.MaxValue);
        _output.WriteLine($"{clock.Elapsed.TotalSeconds:F0}s: {result.Summary}");
        foreach (var folder in result.RootNode!.Children.Take(8)) _output.WriteLine($"  {folder.FormattedSize,10}  {folder.Name}  |  {folder.Details}");
        Assert.InRange(result.TotalSizeBytes / (double)result.DriveUsedBytes!.Value, 0.7, 1.3);

        clock.Restart();
        var report = await new DeletionAdvisor().ScanAsync(drive);
        _output.WriteLine($"{clock.Elapsed.TotalSeconds:F0}s: {report.Summary}");
        foreach (var item in report.Items.Take(25)) _output.WriteLine($"  {item.VerdictText,-15}{item.FormattedSize,10}  {item.FullPath}  |  {item.Reason}");
        // The build machine holds only installed tools, no projects.
        Assert.DoesNotContain(report.Items, i => i.Name == "node_modules" && i.FullPath.Contains(@"\npm\"));
        Assert.DoesNotContain(report.Items, i => i.CanRecycle && WinForge.Core.Safety.PathGuard.IsProtected(i.FullPath));
    }
}
