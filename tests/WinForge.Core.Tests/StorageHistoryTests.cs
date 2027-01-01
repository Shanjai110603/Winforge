using WinForge.Common.IPC;
using WinForge.Core.IPC;
using WinForge.Core.Storage;
using WinForge.Database;
using WinForge.Database.Repositories;
using Xunit;

namespace WinForge.Core.Tests;

public class StorageHistoryTests
{
    private const long Gb = 1024L * 1024 * 1024;

    private sealed class MemoryStore : IStorageHistoryStore
    {
        public List<StorageSnapshot> Items { get; } = new();
        public void Save(StorageSnapshot snapshot) => Items.Add(snapshot);
        public IReadOnlyList<StorageSnapshot> GetAll(string rootPath, bool isElevated) =>
            Items.Where(i => i.RootPath == rootPath && i.IsElevated == isElevated).OrderByDescending(i => i.TakenUtc).ToList();
    }

    private sealed class FakeAnalyzer : IStorageAnalyzer
    {
        public StorageScanResult Result { get; set; } = new();
        public Task<StorageScanResult> AnalyzeDirectoryAsync(string rootPath, int maxDepth = 4, IProgress<(int scannedFiles, string currentPath)>? progress = null, CancellationToken cancellationToken = default) => Task.FromResult(Result);
        public Task<WinForge.Common.Models.ActionResult> CleanDeveloperJunkAsync(IReadOnlyList<DeveloperJunkItem> items, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "history-root");

    private static StorageNode Node(string path, long size, params StorageNode[] children) =>
        new() { Name = Path.GetFileName(path), FullPath = path, TotalSizeBytes = size, Children = children.ToList() };

    private static StorageScanResult Scan(long games, long videos) => new()
    {
        RootPath = Root,
        TotalSizeBytes = games + videos,
        RootNode = Node(Root, games + videos,
            Node(Path.Combine(Root, "user"), games + videos,
                Node(Path.Combine(Root, "user", "games"), games),
                Node(Path.Combine(Root, "user", "videos"), videos)))
    };

    [Fact]
    public void NamesTheFolderThatGrewNotItsParents()
    {
        var service = new StorageHistoryService(new MemoryStore(), new FakeAnalyzer());
        Assert.Null(service.Record(Scan(10 * Gb, 5 * Gb), false));
        Assert.Null(service.Record(Scan(50 * Gb, 5 * Gb), true)); // Never compared with a normal scan

        var report = service.Record(Scan(18 * Gb, 5 * Gb), false)!;
        var grown = Assert.Single(report.Folders);
        Assert.EndsWith("games", grown.FullPath);
        Assert.Equal(8 * Gb, grown.GrowthBytes);
        Assert.Contains("8 GB more", report.Summary);
    }

    [Fact]
    public void GrowthIsFoundEvenWhenTheTotalShrank()
    {
        var service = new StorageHistoryService(new MemoryStore(), new FakeAnalyzer());
        service.Record(Scan(10 * Gb, 20 * Gb), false);
        var report = service.Record(Scan(16 * Gb, 2 * Gb), false)!;
        Assert.EndsWith("games", Assert.Single(report.Folders).FullPath);
        Assert.Contains("12 GB less", report.Summary);
    }

    [Fact]
    public async Task MonthlyCheckComparesWithAMonthAgoAndIgnoresSmallGrowth()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var analyzer = new FakeAnalyzer { Result = Scan(10 * Gb, 1 * Gb) };
        var service = new StorageHistoryService(new MemoryStore(), analyzer, () => now);
        Assert.Null(await service.CheckMonthlyGrowthAsync(Root));

        // Scans in between must not hide slow growth.
        now = now.AddDays(20);
        service.Record(Scan(13 * Gb, 1 * Gb), false);
        now = now.AddDays(11);
        analyzer.Result = Scan(16 * Gb, 4 * Gb);
        var report = (await service.CheckMonthlyGrowthAsync(Root))!;
        Assert.Equal(6 * Gb, Assert.Single(report.Folders).GrowthBytes);
    }

    [Fact]
    public void HistoryIsStoredOncePerDay()
    {
        var db = new DatabaseInitializer();
        db.Initialize();
        var store = new StorageHistoryRepository(db);
        var root = "/test/" + Guid.NewGuid().ToString("N");
        var day = DateTime.UtcNow.Date;
        StorageSnapshot At(DateTime time, long total) => new() { TakenUtc = time, RootPath = root, TotalBytes = total, Folders = new() { ["a"] = total } };

        store.Save(At(day.AddDays(-1), 1));
        store.Save(At(day.AddHours(1), 2));
        store.Save(At(day.AddHours(2), 3));

        var all = store.GetAll(root, false);
        Assert.Equal(new long[] { 3, 1 }, all.Select(s => s.TotalBytes));
        Assert.Equal(3, all[0].Folders["a"]);
        Assert.Equal(DateTimeKind.Utc, all[0].TakenUtc.Kind);
        Assert.Empty(store.GetAll(root, true));
    }

    private sealed class FakeBroker : IBrokerClient
    {
        public bool Allowed { get; set; } = true;
        public string Json { get; set; } = "";
        public Task<bool> IsBrokerRunningAsync() => Task.FromResult(Allowed);
        public Task<bool> EnsureBrokerRunningAsync() => Task.FromResult(Allowed);
        public Task<BrokerResponse> SendRequestAsync(string method, string? parametersJson = null, CancellationToken cancellationToken = default, IProgress<string>? progress = null) =>
            Task.FromResult(BrokerResponse.Ok("1", Json));
    }

    [Fact]
    public async Task AdministratorScanSurvivesTheTripThroughTheBroker()
    {
        var deep = Node("leaf", 1);
        for (int i = 0; i < 200; i++) deep = Node("level" + i, 1, deep);
        var sent = new StorageScanResult
        {
            RootPath = Root, TotalSizeBytes = 7, UnreadableFolderCount = 2, DriveUsedBytes = 9, RootNode = deep,
            TopLargestFiles = { new StorageFileItem("p", "n", ".x", 5, DateTime.UtcNow) },
            Categories = { new StorageCategorySummary("Videos", 4, 1, "#fff") { PercentageOfTotal = 50 } },
            DeveloperJunkFolders = { new DeveloperJunkItem("p", "bin", 3) }
        };

        var broker = new FakeBroker { Json = sent.ToJson() };
        var received = (await new ElevatedStorageScanner(broker).ScanAsync(Root))!;
        Assert.Equal(sent.Summary, received.Summary);
        Assert.Equal(sent.ToJson(), received.ToJson());
        Assert.Equal(50, received.Categories[0].PercentageOfTotal);

        broker.Allowed = false;
        Assert.Null(await new ElevatedStorageScanner(broker).ScanAsync(Root));
    }
}
