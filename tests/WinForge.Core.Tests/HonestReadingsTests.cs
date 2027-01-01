using System.Runtime.InteropServices;
using WinForge.Core.Clipboard;
using WinForge.Core.Hardware;
using WinForge.Core.Network;
using Xunit;

namespace WinForge.Core.Tests;

public class HonestReadingsTests
{
    [Fact]
    public void Gpu_AddsProgramsPerEngineAndTakesTheBusiestEngine()
    {
        Assert.Equal(55, GpuUsageReader.Combine(new[]
        {
            ("pid_1_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 30.0),
            ("pid_2_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 25.0),
            ("pid_1_luid_0x0_0x1_phys_0_eng_5_engtype_VideoDecode", 40.0)
        }));
        Assert.Null(GpuUsageReader.Combine(Array.Empty<(string, double)>()));
    }

    [Fact]
    public void Gpu_ReadsAPercentageOrNothing()
    {
        using var reader = new GpuUsageReader();
        Assert.Null(reader.Read());
        Thread.Sleep(300);
        if (reader.Read() is { } percent) Assert.InRange(percent, 0, 100);
    }

    [Theory]
    [InlineData("OK", null, null, "Unknown")] // "OK" only means the drive answers
    [InlineData("OK", 0, null, "Healthy")]
    [InlineData("OK", null, false, "Healthy")]
    [InlineData("OK", 1, false, "Warning")]
    [InlineData("OK", 0, true, "Failing")]
    [InlineData("Pred Fail", null, null, "Failing")]
    public void Drive_IsOnlyHealthyIfSomethingSaysSo(string basic, int? windows, bool? willFail, string expected) =>
        Assert.Equal(expected, DeviceHealthService.RateDrive(basic, windows, willFail).Status);

    [Fact]
    public async Task HardwareWithoutReadingsIsNotCalledFine()
    {
        var service = new DeviceHealthService();
        var cpu = await service.GetCpuThermalsAsync();
        if (cpu.TemperatureCelsius == null) Assert.Equal(HealthRating.Unknown, cpu.Rating);
        Assert.All(await service.GetDrivesHealthAsync(), d => Assert.Null(d.LifeRemainingPercent));
    }

    [Fact]
    public void Connections_AreCountedPerAppWithoutLocalOnes()
    {
        SocketConnectionItem To(string remote, int pid) => new() { ProcessId = pid, ProcessName = $"p{pid}", RemoteAddress = remote, RemotePort = 443, State = "Established" };
        var apps = NetworkService.CountByApp(new[] { To("1.1.1.1", 1), To("8.8.8.8", 1), To("2606:4700::1111", 1), To("9.9.9.9", 2), To("127.0.0.1", 3), To("[::1]", 3) });

        Assert.Equal(new[] { ("p1", 3, 75.0), ("p2", 1, 25.0) }, apps.Select(a => (a.ProcessName, a.ConnectionCount, a.PercentageOfTotal)));
    }
}

public class ClipboardMonitorTests
{
    [Fact]
    public async Task CopyingTheSameTextAgainMovesItToTheTop()
    {
        var service = new ClipboardStudioService();
        await service.AddItemAsync("a");
        await Task.Delay(20);
        await service.AddItemAsync("b");
        await Task.Delay(20);
        await service.AddItemAsync("a");
        Assert.Equal(new[] { "a", "b" }, service.GetHistory().Select(i => i.Text));
    }

    [Fact]
    public async Task HistoryDropsTheOldestUnpinnedItem()
    {
        var service = new ClipboardStudioService();
        var pinned = await service.AddItemAsync("keep");
        await service.SetPinnedAsync(pinned.Id, true);
        for (var i = 0; i < 250; i++) await service.AddItemAsync($"item {i}");
        var history = service.GetHistory();
        Assert.Equal(200, history.Count);
        Assert.Equal("keep", history[0].Text);
        Assert.DoesNotContain(history, h => h.Text == "item 0");
    }

    [Fact]
    public async Task RealClipboard_RecordsCopiedTextButNotWhatIsMarkedPrivate()
    {
        if (!OperatingSystem.IsWindows()) return;
        var service = new ClipboardStudioService();
        using var monitor = new ClipboardMonitor(service);
        Assert.True(monitor.Start());

        Copy("private one", "ExcludeClipboardContentFromMonitorProcessing", 1);
        await Task.Delay(400);
        Copy("private two", "CanIncludeInClipboardHistory", 0);
        await Task.Delay(400);
        Copy("allowed", "CanIncludeInClipboardHistory", 1);
        await WaitFor(service, "allowed");
        Copy("plain äöü 漢字");
        await WaitFor(service, "plain äöü 漢字");
        Assert.DoesNotContain(service.GetHistory(), i => i.Text.StartsWith("private"));

        monitor.Stop();
        Assert.False(monitor.IsRunning);
        Copy("after stop");
        await Task.Delay(400);
        Assert.DoesNotContain(service.GetHistory(), i => i.Text == "after stop");

        Assert.True(monitor.Start());
        Copy("started again");
        await WaitFor(service, "started again");
    }

    private static async Task WaitFor(ClipboardStudioService service, string text)
    {
        for (var i = 0; i < 50 && service.GetHistory().All(h => h.Text != text); i++) await Task.Delay(100);
        Assert.Contains(service.GetHistory(), h => h.Text == text);
    }

    private static void Copy(string text, string? markName = null, int markValue = 0)
    {
        var opened = false;
        for (var i = 0; i < 50 && !(opened = OpenClipboard(IntPtr.Zero)); i++) Thread.Sleep(20);
        Assert.True(opened);
        try
        {
            EmptyClipboard();
            SetClipboardData(13, Marshal.StringToHGlobalUni(text));
            if (markName != null)
            {
                var mark = Marshal.AllocHGlobal(4);
                Marshal.WriteInt32(mark, markValue);
                SetClipboardData(RegisterClipboardFormatW(markName), mark);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
}
