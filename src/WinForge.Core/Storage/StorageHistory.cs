namespace WinForge.Core.Storage;

/// <summary>What is remembered about a scan: the total and the size of each large folder.</summary>
public record StorageSnapshot
{
    public DateTime TakenUtc { get; init; }
    public string RootPath { get; init; } = string.Empty;

    /// <summary>An administrator scan sees more, so it is only compared with another one.</summary>
    public bool IsElevated { get; init; }
    public long TotalBytes { get; init; }
    public Dictionary<string, long> Folders { get; init; } = new();
}

public record FolderGrowth(string FullPath, long BeforeBytes, long NowBytes)
{
    public long GrowthBytes => NowBytes - BeforeBytes;
    public string Details => BeforeBytes > 0
        ? $"{DeletionAdvisor.FormatBytes(BeforeBytes)} before, {DeletionAdvisor.FormatBytes(NowBytes)} now"
        : $"New or under 100 MB before, {DeletionAdvisor.FormatBytes(NowBytes)} now";
    public string FormattedGrowth => $"+{DeletionAdvisor.FormatBytes(GrowthBytes)}";
}

public record GrowthReport(DateTime SinceUtc, long TotalChangeBytes, IReadOnlyList<FolderGrowth> Folders)
{
    public string Summary
    {
        get
        {
            var change = TotalChangeBytes == 0 ? "The total size is the same"
                : TotalChangeBytes > 0 ? $"{DeletionAdvisor.FormatBytes(TotalChangeBytes)} more in total"
                : $"{DeletionAdvisor.FormatBytes(-TotalChangeBytes)} less in total";
            return $"Since {SinceUtc.ToLocalTime():yyyy-MM-dd}: {change}." + (Folders.Count == 0 ? " No folder grew by 100 MB or more." : string.Empty);
        }
    }
}

public interface IStorageHistoryStore
{
    void Save(StorageSnapshot snapshot);

    /// <summary>Newest first.</summary>
    IReadOnlyList<StorageSnapshot> GetAll(string rootPath, bool isElevated);
}

public interface IStorageHistoryService
{
    /// <summary>Remembers a scan and compares it with the one before. Null for the first scan.</summary>
    GrowthReport? Record(StorageScanResult result, bool isElevated);

    /// <summary>Scans and compares with about a month ago. Null if there was nothing to compare with.</summary>
    Task<GrowthReport?> CheckMonthlyGrowthAsync(string rootPath, CancellationToken cancellationToken = default);
}

public class StorageHistoryService : IStorageHistoryService
{
    public const long ReminderBytes = 5L * 1024 * 1024 * 1024;
    private const long RememberedFolderBytes = 100L * 1024 * 1024;

    private readonly IStorageHistoryStore _store;
    private readonly IStorageAnalyzer _analyzer;
    private readonly Func<DateTime> _now;

    public StorageHistoryService(IStorageHistoryStore store, IStorageAnalyzer analyzer, Func<DateTime>? now = null)
    {
        _store = store;
        _analyzer = analyzer;
        _now = now ?? (() => DateTime.UtcNow);
    }

    public GrowthReport? Record(StorageScanResult result, bool isElevated)
    {
        var snapshot = CreateSnapshot(result, isElevated);
        var previous = _store.GetAll(snapshot.RootPath, isElevated).FirstOrDefault();
        _store.Save(snapshot);
        return previous == null ? null : Compare(previous, result, RememberedFolderBytes);
    }

    public async Task<GrowthReport?> CheckMonthlyGrowthAsync(string rootPath, CancellationToken cancellationToken = default)
    {
        var result = await _analyzer.AnalyzeDirectoryAsync(rootPath, int.MaxValue, null, cancellationToken);
        var snapshot = CreateSnapshot(result, false);
        // The newest scan that is a month old, or else the oldest there is.
        var earlier = _store.GetAll(snapshot.RootPath, false);
        var baseline = earlier.FirstOrDefault(s => s.TakenUtc <= _now().AddDays(-28)) ?? earlier.LastOrDefault();
        _store.Save(snapshot);
        return baseline == null ? null : Compare(baseline, result, ReminderBytes);
    }

    private StorageSnapshot CreateSnapshot(StorageScanResult result, bool isElevated)
    {
        var folders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<StorageNode>(result.RootNode!.Children);
        while (pending.TryPop(out var node))
        {
            if (node.TotalSizeBytes < RememberedFolderBytes) continue;
            folders[node.FullPath] = node.TotalSizeBytes;
            foreach (var child in node.Children) pending.Push(child);
        }

        return new StorageSnapshot
        {
            TakenUtc = _now(),
            RootPath = Safety.PathGuard.Normalize(result.RootPath),
            IsElevated = isElevated,
            TotalBytes = result.TotalSizeBytes,
            Folders = folders
        };
    }

    public static GrowthReport Compare(StorageSnapshot before, StorageScanResult now, long minimumGrowth)
    {
        var old = new Dictionary<string, long>(before.Folders, StringComparer.OrdinalIgnoreCase);
        var grown = new List<FolderGrowth>();
        foreach (var child in now.RootNode!.Children) Visit(child);
        return new GrowthReport(before.TakenUtc, now.TotalSizeBytes - before.TotalBytes,
            grown.OrderByDescending(g => g.GrowthBytes).ToList());

        void Visit(StorageNode node)
        {
            var growth = GrowthOf(node);
            if (growth.GrowthBytes >= minimumGrowth)
            {
                // Name the folder where the growth really is, not every folder above it.
                var explained = node.Children.Select(c => GrowthOf(c).GrowthBytes).Where(g => g >= minimumGrowth).Sum();
                if (growth.GrowthBytes - explained >= minimumGrowth) grown.Add(growth);
            }
            // A folder can grow even if its parent did not, when something else was deleted.
            if (node.TotalSizeBytes >= minimumGrowth) foreach (var child in node.Children) Visit(child);
        }

        FolderGrowth GrowthOf(StorageNode node) => new(node.FullPath, old.GetValueOrDefault(node.FullPath), node.TotalSizeBytes);
    }
}
