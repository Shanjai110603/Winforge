using WinForge.Common.Models;
using WinForge.Core.Applications;
using WinForge.Core.Files;
using WinForge.Core.Maintenance;
using WinForge.Core.Safety;
using WinForge.Core.Storage;
using Xunit;

namespace WinForge.Core.Tests;

/// <summary>Every deletion tool runs here on real files in a throwaway folder.</summary>
public class DeletionSafetyTests : IDisposable
{
    private sealed class FakeRecycleBin : IRecycleBin
    {
        public List<string> Recycled { get; } = new();
        public long Items { get; set; }
        public bool Refuse { get; set; }

        public void Recycle(string path)
        {
            if (Refuse) throw new IOException("bin unavailable");
            Recycled.Add(path);
            if (Directory.Exists(path)) Directory.Delete(path, true);
            else File.Delete(path);
        }

        public (long itemCount, long sizeBytes) Query() => (Items, Items * 10);
        public void Empty() => Items = 0;
    }

    private sealed class TestAppManager : AppManagerService
    {
        public string Base { get; init; } = string.Empty;
        public List<InstalledAppItem> Installed { get; } = new();
        public TestAppManager(IRecycleBin bin) : base(bin) { }
        protected override IReadOnlyList<string> GetLeftoverBaseDirectories() => new[] { Base };
        public override Task<IReadOnlyList<InstalledAppItem>> GetInstalledAppsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<InstalledAppItem>>(Installed);
    }

    private readonly string _root = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "WinForge_Deletion_" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly FakeRecycleBin _bin = new();

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private string Dir(params string[] parts) =>
        Directory.CreateDirectory(Path.Combine(new[] { _root }.Concat(parts).ToArray())).FullName;

    private static string Write(string folder, string name, int size = 4096, bool old = false)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, new byte[size]);
        if (old) Age(new FileInfo(path));
        return path;
    }

    private static void Age(FileSystemInfo info)
    {
        var when = DateTime.UtcNow.AddDays(-10);
        info.CreationTimeUtc = when;
        info.LastWriteTimeUtc = when;
    }

    private static bool TryLink(string link, string target)
    {
        try { Directory.CreateSymbolicLink(link, target); return true; }
        catch (IOException) { return false; } // Windows without the symlink privilege
    }

    private static JunkCategoryItem Junk(string path) => new() { Name = "Test", TargetPaths = new() { path } };

    // ---- System cleanup

    [Fact]
    public async Task Clean_DeletesOldFiles_KeepsRecentOnes()
    {
        var junk = Dir("junk");
        var old = Write(junk, "old.tmp", 100, old: true);
        var recent = Write(junk, "new.tmp");

        var result = await new SystemCleaner(null, _bin).CleanJunkAsync(new[] { Junk(junk) });

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.Equal(1, result.TotalFilesDeleted);
        Assert.Equal(100, result.TotalBytesReclaimed);
    }

    [Fact]
    public async Task Clean_NeverFollowsLinksOutOfTheFolder()
    {
        var junk = Dir("junk");
        var personal = Write(Dir("personal"), "thesis.docx", old: true);
        if (!TryLink(Path.Combine(junk, "link"), Path.GetDirectoryName(personal)!)) return;

        await new SystemCleaner(null, _bin).CleanJunkAsync(new[] { Junk(junk) });

        Assert.True(File.Exists(personal));
    }

    [Fact]
    public async Task Clean_RefusesProtectedFolders()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        // A huge age limit keeps this test harmless even if the guard ever regresses.
        var result = await new SystemCleaner(null, _bin).CleanJunkAsync(new[] { Junk(profile) }, olderThanHours: 24 * 365 * 100);

        Assert.Equal(0, result.TotalFilesDeleted);
        Assert.Single(result.Errors);
    }

    [Fact]
    public async Task RecycleBin_IsOfferedButNotSelected_AndEmptiedOnlyOnRequest()
    {
        _bin.Items = 3;
        var cleaner = new SystemCleaner(null, _bin);
        var item = (await cleaner.ScanJunkAsync()).Single(c => c.Id == "recycle_bin");
        Assert.False(item.IsSelected);

        await cleaner.CleanJunkAsync(new[] { item });
        Assert.Equal(3, _bin.Items);

        item.IsSelected = true;
        var result = await cleaner.CleanJunkAsync(new[] { item });
        Assert.Equal(0, _bin.Items);
        Assert.Equal(30, result.TotalBytesReclaimed);
    }

    // ---- Empty folders

    [Fact]
    public async Task EmptyFolders_ReadOnlyFolderIsDeleted()
    {
        var folder = Dir("readonly");
        new DirectoryInfo(folder).Attributes |= FileAttributes.ReadOnly;

        var result = await new EmptyFolderFinder().DeleteEmptyFoldersAsync(new[] { folder });

        Assert.True(result.Success, result.Message);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task EmptyFolders_NeverOffersChosenFolderGitDataOrLinks()
    {
        var finder = new EmptyFolderFinder();
        Assert.Empty((await finder.FindEmptyFoldersAsync(_root)).EmptyFolders);

        Dir("repo", ".git", "refs");
        TryLink(Path.Combine(_root, "link"), Dir("target"));
        var found = (await finder.FindEmptyFoldersAsync(_root)).EmptyFolders;

        Assert.Equal(new[] { "target" }, found.Select(f => f.FolderName));
    }

    [Fact]
    public async Task EmptyFolders_ReportsFailureWhenNothingWasDeleted()
    {
        var folder = Dir("full");
        Write(folder, "file.txt");
        var result = await new EmptyFolderFinder().DeleteEmptyFoldersAsync(new[] { folder });
        Assert.False(result.Success);
        Assert.Contains("not empty", result.Message);
    }

    // ---- Duplicates

    private async Task<(DuplicateDetector, IReadOnlyList<DuplicateGroup>)> ScanPair()
    {
        Write(Dir("dup"), "a.bin");
        Write(Dir("dup"), "b.bin");
        var detector = new DuplicateDetector(_bin);
        var groups = await detector.ScanDuplicatesAsync(new DuplicateScanOptions { RootDirectories = new() { _root } });
        Assert.Single(groups);
        return (detector, groups);
    }

    [Fact]
    public async Task Duplicates_DeletesSelectedAndKeepsOne()
    {
        var (detector, groups) = await ScanPair();
        groups[0].Items[0].IsSelectedForRemoval = true;
        var result = await detector.DeleteSelectedDuplicatesAsync(groups);

        Assert.True(result.Success, result.Message);
        Assert.Single(Directory.GetFiles(Dir("dup")));
    }

    [Fact]
    public async Task Duplicates_KeepsEverythingWhenAllCopiesAreSelected()
    {
        var (detector, groups) = await ScanPair();
        foreach (var item in groups[0].Items) item.IsSelectedForRemoval = true;
        var result = await detector.DeleteSelectedDuplicatesAsync(groups);

        Assert.False(result.Success);
        Assert.Equal(2, Directory.GetFiles(Dir("dup")).Length);
    }

    [Fact]
    public async Task Duplicates_SkipsFileThatChangedSinceTheScan()
    {
        var (detector, groups) = await ScanPair();
        var target = groups[0].Items[0];
        target.IsSelectedForRemoval = true;
        var changed = new byte[4096];
        changed[4000] = 1;
        File.WriteAllBytes(target.FullPath, changed);

        var result = await detector.DeleteSelectedDuplicatesAsync(groups);

        Assert.False(result.Success);
        Assert.True(File.Exists(target.FullPath));
    }

    [Fact]
    public async Task Duplicates_SameFileThroughLinkIsNotADuplicate()
    {
        var real = Dir("real");
        Write(real, "only.bin");
        TryLink(Path.Combine(_root, "link"), real);
        var groups = await new DuplicateDetector(_bin).ScanDuplicatesAsync(
            new DuplicateScanOptions { RootDirectories = new() { _root, real } });
        Assert.Empty(groups);
    }

    [Fact]
    public void Duplicates_SelectionChangeIsAnnouncedToTheScreen()
    {
        var item = new DuplicateFileItem();
        string? raised = null;
        item.PropertyChanged += (_, e) => raised = e.PropertyName;
        item.IsSelectedForRemoval = true;
        Assert.Equal(nameof(item.IsSelectedForRemoval), raised);
    }

    // ---- Developer caches

    [Fact]
    public async Task DeveloperCaches_OnlyListsFoldersWithTheirProjectFile()
    {
        Write(Dir("Program", "bin"), "app.dll", 2_000_000);
        Write(Dir(".cargo", "bin"), "tool.exe", 2_000_000);
        Write(Dir(".vscode", "ext", "node_modules"), "x.js", 2_000_000);
        Write(Dir(".vscode", "ext"), "package.json");
        Write(Dir(".vscode", "ext"), "package-lock.json");
        // npm's own installation, and a desktop app: deleting these folders would break them.
        Write(Dir("nodejs", "node_modules", "npm"), "package.json");
        Write(Dir("nodejs", "node_modules", "npm"), "package-lock.json");
        Write(Dir("nodejs", "node_modules", "npm", "node_modules"), "x.js", 2_000_000);
        Write(Dir("MyApp", "resources", "app"), "package.json");
        Write(Dir("MyApp", "resources", "app", "node_modules"), "x.js", 2_000_000);
        Write(Dir("site"), "package.json");
        Write(Dir("site"), "package-lock.json");
        Write(Dir("site", "node_modules", "lib", "bin"), "x.js", 2_000_000);

        var analyzer = new StorageAnalyzer(_bin);
        var found = (await analyzer.AnalyzeDirectoryAsync(_root)).DeveloperJunkFolders;
        Assert.Equal(Path.Combine(_root, "site", "node_modules"), Assert.Single(found).FullPath);

        var result = await analyzer.CleanDeveloperJunkAsync(found);
        Assert.True(result.Success, result.Message);
        Assert.Single(_bin.Recycled);
    }

    [Fact]
    public async Task DeveloperCaches_ReportsFailure()
    {
        Write(Dir("site"), "package.json");
        Write(Dir("site"), "package-lock.json");
        Write(Dir("site", "node_modules"), "x.js");
        _bin.Refuse = true;
        var result = await new StorageAnalyzer(_bin).CleanDeveloperJunkAsync(
            new[] { new DeveloperJunkItem(Path.Combine(_root, "site", "node_modules"), "node_modules", 1) });
        Assert.False(result.Success);
        Assert.Contains("bin unavailable", result.Message);
    }

    // ---- App leftovers

    [Fact]
    public async Task Leftovers_NothingOfferedWhileAppIsInstalled()
    {
        Dir("Contoso Editor");
        var app = new InstalledAppItem { Id = "ce", DisplayName = "Contoso Editor", Publisher = "Contoso" };
        var service = new TestAppManager(_bin) { Base = _root };
        service.Installed.Add(app);
        Assert.Empty(await service.ScanLeftoversAsync(app));
    }

    [Fact]
    public async Task Leftovers_RemovesOnlyTheAppsOwnFolder()
    {
        var own = Dir("Contoso Editor");
        var nested = Dir("Contoso", "Contoso Editor");
        Dir("Contoso", "Other App");
        Dir("Contoso Editor Pro");
        var app = new InstalledAppItem { Id = "ce", DisplayName = "Contoso Editor 2.1", Publisher = "Contoso" };
        var service = new TestAppManager(_bin) { Base = _root };

        var found = await service.ScanLeftoversAsync(app);
        Assert.Equal(new[] { own, nested }.Order(), found.Select(f => f.Path).Order());

        var result = await service.PurgeLeftoversAsync(found);
        Assert.True(result.Success, result.Message);
        Assert.True(Directory.Exists(Path.Combine(_root, "Contoso", "Other App")));
        Assert.True(Directory.Exists(Path.Combine(_root, "Contoso Editor Pro")));
    }

    [Fact]
    public async Task Leftovers_KeepsFolderUsedByAnotherApp()
    {
        var shared = Dir("Contoso Editor");
        var service = new TestAppManager(_bin) { Base = _root };
        service.Installed.Add(new InstalledAppItem { Id = "x", DisplayName = "Plugin", InstallLocation = Path.Combine(shared, "plugin") });
        Assert.Empty(await service.ScanLeftoversAsync(new InstalledAppItem { Id = "ce", DisplayName = "Contoso Editor" }));
    }

    // ---- Shared rules

    [Fact]
    public void PathGuard_ProtectsSystemAndPersonalFolders()
    {
        Assert.True(PathGuard.IsProtected(Path.GetPathRoot(_root)!));
        Assert.True(PathGuard.IsProtected(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Assert.True(PathGuard.IsProtected(Path.Combine(_root, "repo", ".git", "refs")));
        Assert.False(PathGuard.IsProtected(_root));

        if (!OperatingSystem.IsWindows()) return;
        Assert.True(PathGuard.IsProtected(@"C:\Windows\System32"));
        Assert.True(PathGuard.IsProtected(@"C:\Program Files\Git\bin"));
        Assert.True(PathGuard.IsProtected(@"C:\PROGRA~1\Common Files"));
    }

    [Fact]
    public void WindowsRecycleBin_MovesFileOffDisk()
    {
        if (!OperatingSystem.IsWindows()) return;
        var file = Write(Dir("bin-test"), "recycle-me.txt");
        new WindowsRecycleBin().Recycle(file);
        Assert.False(File.Exists(file));
        Assert.True(new WindowsRecycleBin().Query().itemCount > 0);
    }
}
