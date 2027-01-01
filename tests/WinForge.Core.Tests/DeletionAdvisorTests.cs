using WinForge.Core.Safety;
using WinForge.Core.Storage;
using Xunit;

namespace WinForge.Core.Tests;

public class DeletionAdvisorTests : IDisposable
{
    private sealed class FakeBin : IRecycleBin
    {
        public List<string> Recycled { get; } = new();
        public void Recycle(string path) => Recycled.Add(path);
        public (long itemCount, long sizeBytes) Query() => (0, 0);
        public void Empty() { }
    }

    private sealed class TestAdvisor : DeletionAdvisor
    {
        private readonly string _root;
        public TestAdvisor(string root, IRecycleBin bin) : base(bin) => _root = root;
        protected override string DownloadsFolder => Path.Combine(_root, "Downloads");
        protected override IReadOnlyList<KnownLocation> GetKnownLocations() =>
            new[] { new KnownLocation(Path.Combine(_root, "phone"), "Phone backup", DeletionVerdict.Review, "Use the phone app.") };
    }

    private const long Mb = 1024 * 1024;
    private readonly FakeBin _bin = new();
    private readonly string _root = PathGuard.Normalize(Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "WinForge_Advisor_" + Guid.NewGuid().ToString("N"))).FullName);
    private TestAdvisor Advisor => new(_root, _bin);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private string Make(string relative, long size, int ageDays = 0, string header = "")
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var stream = File.Create(path))
        {
            stream.Write(System.Text.Encoding.ASCII.GetBytes(header));
            stream.SetLength(size);
        }
        var when = DateTime.UtcNow.AddDays(-ageDays);
        File.SetCreationTimeUtc(path, when);
        File.SetLastWriteTimeUtc(path, when);
        File.SetLastAccessTimeUtc(path, when);
        return path;
    }

    private async Task<DeletionAdvice?> Judge(string relative)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        return (await Advisor.ScanAsync(_root)).Items.SingleOrDefault(i => i.FullPath == path);
    }

    [Theory]
    [InlineData("movies/old.mkv", 200, 400, "", DeletionVerdict.Review)]
    [InlineData("movies/new.mkv", 200, 3, "", DeletionVerdict.Keep)]
    [InlineData("vault/passwords.kdbx", 200, 900, "", DeletionVerdict.Keep)]
    [InlineData("vm/linux.vhdx", 200, 900, "", DeletionVerdict.Review)]
    [InlineData("Downloads/film.crdownload", 2, 60, "", DeletionVerdict.Safe)]
    [InlineData("Downloads/setup.msi", 2, 60, "", DeletionVerdict.Review)]
    [InlineData("work/crash.dmp", 2, 60, "MDMP", DeletionVerdict.Safe)]
    public async Task GivesExpectedVerdictWithReason(string path, int mb, int age, string header, DeletionVerdict expected)
    {
        Make(path, mb * Mb, age, header);
        var advice = await Judge(path);
        Assert.NotNull(advice);
        Assert.Equal(expected, advice.Verdict);
        Assert.NotEmpty(advice.Reason);
        Assert.False(advice.IsSelected);
        if (expected == DeletionVerdict.Keep) Assert.False(advice.CanRecycle);
    }

    [Theory]
    [InlineData("Downloads/fresh.crdownload", 1)] // Still downloading
    [InlineData("Downloads/setup.msi", 2)]
    [InlineData("work/oracle-export.dmp", 60)]    // A database export, not a crash dump
    [InlineData("tools/setup.exe", 400)]
    public async Task SaysNothingWithoutEvidence(string path, int age)
    {
        Make(path, 2 * Mb, age);
        Assert.Null(await Judge(path));
    }

    [Fact]
    public async Task ProgramFilesOutsideProgramFilesAreKept()
    {
        Make("Games/Chess/engine.dll", 10, 900);
        Make("Games/Chess/data/level.pak", 200 * Mb, 900);
        Assert.Equal(DeletionVerdict.Keep, (await Judge("Games/Chess/data/level.pak"))!.Verdict);
    }

    [Fact]
    public async Task RecognisesExtractedArchivesAndSecondCopies()
    {
        Make("a/photos.zip", 2 * Mb);
        Make("a/photos/1.jpg", 10);
        Make("a/report.pdf", 3 * Mb);
        Make("a/report (1).pdf", 3 * Mb);
        Assert.Contains("extracted", (await Judge("a/photos.zip"))!.Reason);
        var copy = (await Judge("a/report (1).pdf"))!;
        Assert.Equal(DeletionVerdict.Safe, copy.Verdict);
        Assert.EndsWith("report.pdf", copy.OriginalPath);
        Assert.Null(await Judge("a/report.pdf"));
    }

    [Fact]
    public async Task KnownLocationIsMeasuredOnceAndCannotBeRecycled()
    {
        Make("phone/backup.bin", 200 * Mb, 900);
        var report = await Advisor.ScanAsync(_root);
        var item = Assert.Single(report.Items);
        Assert.Equal(200 * Mb, item.SizeBytes);
        Assert.False(item.CanRecycle);

        item.IsSelected = true;
        Assert.False((await Advisor.RecycleAsync(report.Items)).Success);
        Assert.Empty(_bin.Recycled);
    }

    [Fact]
    public void Selection_CountsRangesAndSkipsWhatCannotBeDeleted()
    {
        DeletionAdvice Item(int n, bool canRecycle = true) => new() { Name = $"{n}", FullPath = $"{n}", SizeBytes = Mb, CanRecycle = canRecycle, Place = CleanupPlace.Maintenance };
        var items = new[] { Item(0), Item(1), Item(2, false), Item(3), Item(4) };
        var list = new DeletionSelection();
        list.Show(items);
        Assert.False(list.HasTicked);
        Assert.Equal(false, list.AllTicked);

        items[0].IsSelected = true; // As the tick box does
        Assert.Equal("Delete selected (1, 1 MB)...", list.DeleteText);
        Assert.Null(list.AllTicked);

        list.Set(items[1], true);
        list.Set(items[4], true, extend: true);
        Assert.Equal(new[] { "0", "1", "3", "4" }, list.Ticked.Select(i => i.Name));
        Assert.Equal(true, list.AllTicked);

        list.Set(items[3], false, extend: true); // Backwards, and off again
        Assert.Equal(new[] { "0", "1" }, list.Ticked.Select(i => i.Name));

        list.SetAll(_ => true);
        list.Remove(i => i.Name != "2");
        Assert.False(list.HasTicked);
        Assert.False(list.CanTick);
        Assert.Equal("Clean up...", Assert.Single(list.Items).ActionText);
    }

    [Fact]
    public async Task LargestFiles_CanBeDeletedUnlessAProgramNeedsThem()
    {
        DeletionAdvice Describe(string path) => DeletionAdvisor.DescribeLargeFile(new StorageFileItem(path, Path.GetFileName(path), Path.GetExtension(path), 1, DateTime.UtcNow));
        Make("game/engine.dll", 10);
        Assert.False(Describe(Make("game/data/world.pak", Mb)).CanRecycle);
        Assert.False(Describe(Make("a/passwords.kdbx", Mb)).CanRecycle);
        Assert.False(Describe(Path.Combine(_root, "gone.mkv")).CanRecycle);

        var film = Describe(Make("a/film.mkv", 2 * Mb));
        Assert.True(film.CanRecycle);
        film.IsSelected = true;
        Assert.True((await Advisor.RecycleAsync(new[] { film })).Success);
        Assert.Equal(new[] { film.FullPath }, _bin.Recycled);
    }

    [Fact]
    public async Task RecyclesOnlyTickedAndUnchangedItems()
    {
        var ticked = Make("a/one.mkv", 200 * Mb, 400);
        var changed = Make("a/two.mkv", 200 * Mb, 400);
        Make("a/three.mkv", 200 * Mb, 400);
        var report = await Advisor.ScanAsync(_root);
        foreach (var item in report.Items.Where(i => i.Name != "three.mkv")) item.IsSelected = true;
        File.SetLastWriteTimeUtc(changed, DateTime.UtcNow);

        var result = await Advisor.RecycleAsync(report.Items);

        Assert.True(result.Success, result.Message);
        Assert.Equal(new[] { ticked }, _bin.Recycled);
        Assert.Contains("changed since the scan", result.Message);
    }

    [Fact]
    public async Task BuildFolderIsSafeAndReportedOnce()
    {
        Make("site/package.json", 10);
        Make("site/package-lock.json", 10);
        Make("site/node_modules/lib/big.bin", 200 * Mb, 900);
        var item = Assert.Single((await Advisor.ScanAsync(_root)).Items);
        Assert.Equal("node_modules", item.Name);
        Assert.Equal(DeletionVerdict.Safe, item.Verdict);
        Assert.True(item.CanRecycle);
    }

    [Fact]
    public async Task SameSizeButDifferentContentsIsNotACopy()
    {
        Make("a/scan.pdf", 3 * Mb);
        Make("a/scan (1).pdf", 3 * Mb, header: "different");
        Assert.Null(await Judge("a/scan (1).pdf"));
    }

    [Fact]
    public async Task CopyIsKeptWhenItsOriginalIsTickedOrChanged()
    {
        var original = Make("a/film.mkv", 200 * Mb, 400);
        Make("a/film (1).mkv", 200 * Mb, 400);
        var report = await Advisor.ScanAsync(_root);
        foreach (var item in report.Items) item.IsSelected = true;
        await Advisor.RecycleAsync(report.Items);
        Assert.Equal(new[] { original }, _bin.Recycled);

        _bin.Recycled.Clear();
        report.Items.Single(i => i.FullPath == original).IsSelected = false;
        using (var stream = File.OpenWrite(original)) stream.WriteByte(1);
        Assert.False((await Advisor.RecycleAsync(report.Items)).Success);
        Assert.Empty(_bin.Recycled);
    }

    [Fact]
    public async Task AgeAndSizeCanBeChosen()
    {
        Make("a/clip.mkv", 60 * Mb, 200);
        Assert.Empty((await Advisor.ScanAsync(_root)).Items);
        var smaller = new DeletionAdvisorOptions { LargeFileBytes = 50 * Mb };
        Assert.Equal(DeletionVerdict.Review, Assert.Single((await Advisor.ScanAsync(_root, smaller)).Items).Verdict);
        Assert.Equal(DeletionVerdict.Keep, Assert.Single((await Advisor.ScanAsync(_root, smaller with { UnusedDays = 365 })).Items).Verdict);
    }

    [Fact]
    public async Task AlwaysKeepIsRespectedByEveryTool()
    {
        var film = Make("keep/film.mkv", 200 * Mb, 400);
        var copyA = Make("dup/a.bin", 5000);
        var copyB = Make("dup/b.bin", 5000);
        var junk = Make("junk/old.tmp", 100, 10);
        Make("site/package.json", 10);
        Make("site/package-lock.json", 10);
        Make("site/node_modules/patched.js", 2 * (int)Mb);
        var empty = Directory.CreateDirectory(Path.Combine(_root, "empty")).FullName;
        var before = await Advisor.ScanAsync(_root);
        foreach (var item in before.Items) item.IsSelected = item.CanRecycle;
        Assert.Equal(2, before.Items.Count(i => i.IsSelected));

        try
        {
            PathGuard.SetKeptPaths(new[]
            {
                Path.GetDirectoryName(film)!, copyA, Path.GetDirectoryName(junk)!, empty,
                Path.Combine(_root, "site", "node_modules", "patched.js")
            });

            Assert.Empty((await Advisor.ScanAsync(_root)).Items);
            Assert.False((await Advisor.RecycleAsync(before.Items)).Success);

            var detector = new WinForge.Core.Files.DuplicateDetector(_bin);
            var group = new WinForge.Core.Files.DuplicateGroup
            {
                Items = { new() { FullPath = copyA, IsSelectedForRemoval = true }, new() { FullPath = copyB } }
            };
            Assert.False((await detector.DeleteSelectedDuplicatesAsync(new[] { group })).Success);

            await new WinForge.Core.Maintenance.SystemCleaner(null, _bin).CleanJunkAsync(
                new[] { new WinForge.Core.Maintenance.JunkCategoryItem { Name = "Test", TargetPaths = new() { Path.GetDirectoryName(junk)! } } });
            Assert.True(File.Exists(junk));

            Assert.DoesNotContain((await new EmptyFolderFinder().FindEmptyFoldersAsync(_root)).EmptyFolders, f => f.FullPath == empty);
            Assert.False((await new EmptyFolderFinder().DeleteEmptyFoldersAsync(new[] { empty })).Success);
            Assert.Empty((await new StorageAnalyzer(_bin).AnalyzeDirectoryAsync(_root)).DeveloperJunkFolders);
            Assert.Empty(_bin.Recycled);
        }
        finally
        {
            PathGuard.SetKeptPaths(Array.Empty<string>());
        }
    }

    private sealed class RealLocations : DeletionAdvisor
    {
        public IReadOnlyList<string> Reasons => GetKnownLocations().Select(k => k.Reason).ToList();
    }

    [Fact]
    public void EveryKnownLocationHasAnExplanation()
    {
        var reasons = new RealLocations().Reasons;
        Assert.NotEmpty(reasons);
        Assert.All(reasons, r => Assert.True(r.Length > 20));
    }

    [Fact]
    public void SummarySaysWhenAccessIsNotRecorded()
    {
        Assert.Contains("not recording", new DeletionAdviceReport { AccessIsRecorded = false }.Summary);
        Assert.DoesNotContain("not recording", new DeletionAdviceReport().Summary);
    }

    [Fact]
    public async Task RealRulesRunOnThisComputer()
    {
        // Exercises the built-in known locations; only reads.
        var report = await new DeletionAdvisor(_bin).ScanAsync(Path.GetTempPath());
        Assert.NotEmpty(report.Summary);
        Assert.DoesNotContain(report.Items, i => i.IsSelected);
    }
}
