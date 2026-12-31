using System.Text.Json;
using WinForge.Common.Enums;
using WinForge.Core.Files;
using WinForge.Core.Maintenance;
using WinForge.Core.Processes;
using WinForge.Core.Storage;
using Xunit;

namespace WinForge.Core.Tests;

public class BulkRenameEngineTests : IDisposable
{
    private readonly string _testDir;
    private readonly BulkRenameEngine _engine;

    public BulkRenameEngineTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), $"WinForge_RenameTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDir);
        _engine = new BulkRenameEngine();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testDir))
            {
                Directory.Delete(_testDir, true);
            }
        }
        catch { }
    }

    [Fact]
    public void GeneratePreview_FindAndReplace_TransformsNamesCorrectly()
    {
        var file1 = Path.Combine(_testDir, "IMG_2026_vacation.jpg");
        var file2 = Path.Combine(_testDir, "IMG_2026_family.jpg");
        File.WriteAllText(file1, "dummy");
        File.WriteAllText(file2, "dummy");

        var rule = new RenameRule
        {
            FindText = "IMG_2026",
            ReplaceText = "Trip",
            MatchCase = false
        };

        var preview = _engine.GeneratePreview(new[] { file1, file2 }, rule);

        Assert.Equal(2, preview.Count);
        Assert.Equal("Trip_vacation.jpg", preview[0].NewFileName);
        Assert.Equal("Trip_family.jpg", preview[1].NewFileName);
        Assert.Equal(RenameItemStatus.Renamed, preview[0].Status);
        Assert.False(preview[0].HasConflict);
    }

    [Fact]
    public void GeneratePreview_CaseTransform_TransformsCaseCorrectly()
    {
        var file = Path.Combine(_testDir, "hello_world_test.txt");
        File.WriteAllText(file, "content");

        var rule = new RenameRule
        {
            CaseTransform = RenameCaseTransform.UpperCase
        };

        var preview = _engine.GeneratePreview(new[] { file }, rule);

        Assert.Single(preview);
        Assert.Equal("HELLO_WORLD_TEST.txt", preview[0].NewFileName);
    }

    [Fact]
    public void GeneratePreview_Numbering_AppendsFormattedNumbers()
    {
        var file1 = Path.Combine(_testDir, "photo_a.png");
        var file2 = Path.Combine(_testDir, "photo_b.png");
        File.WriteAllText(file1, "1");
        File.WriteAllText(file2, "2");

        var rule = new RenameRule
        {
            FindText = "photo_",
            ReplaceText = "Item_",
            AddNumbering = true,
            NumberStart = 1,
            NumberStep = 1,
            NumberPadding = 3
        };

        var preview = _engine.GeneratePreview(new[] { file1, file2 }, rule);

        Assert.Equal("Item_a_001.png", preview[0].NewFileName);
        Assert.Equal("Item_b_002.png", preview[1].NewFileName);
    }

    [Fact]
    public void GeneratePreview_DetectsDuplicateTargetConflict()
    {
        var file1 = Path.Combine(_testDir, "file_one.txt");
        var file2 = Path.Combine(_testDir, "file_two.txt");
        File.WriteAllText(file1, "1");
        File.WriteAllText(file2, "2");

        var rule = new RenameRule
        {
            FindText = "file_",
            ReplaceText = "fixed_name" // Both would become fixed_name.txt (or one has leftover suffix)
        };

        var preview1 = _engine.GeneratePreview(new[] { file1, file2 }, new RenameRule
        {
            FindText = "file_one",
            ReplaceText = "duplicate_name"
        });

        // Test with rule setting both to exact duplicate
        var conflictRule = new RenameRule
        {
            FindText = "one",
            ReplaceText = "target",
            Suffix = null
        };
        // file_one -> file_target
        // file_two: replace 'two' with 'target'
        var ruleBoth = new RenameRule
        {
            UseRegex = true,
            FindText = "(one|two)",
            ReplaceText = "target"
        };

        var previewConflict = _engine.GeneratePreview(new[] { file1, file2 }, ruleBoth);

        Assert.Equal(RenameItemStatus.Renamed, previewConflict[0].Status);
        Assert.Equal(RenameItemStatus.ConflictDuplicateTarget, previewConflict[1].Status);
        Assert.True(previewConflict[1].HasConflict);
    }

    [Fact]
    public async Task ExecuteRename_And_UndoRename_PerformsReversibleRename()
    {
        var originalFile = Path.Combine(_testDir, "sample_document.pdf");
        File.WriteAllText(originalFile, "Test PDF bytes");

        var rule = new RenameRule
        {
            Prefix = "Archived_"
        };

        var preview = _engine.GeneratePreview(new[] { originalFile }, rule);
        Assert.Equal(RenameItemStatus.Renamed, preview[0].Status);

        // Execute
        var result = await _engine.ExecuteRenameAsync(preview);
        Assert.True(result.Success);
        Assert.True(result.IsUndoable);
        Assert.NotNull(result.UndoPayloadJson);

        var expectedNewPath = Path.Combine(_testDir, "Archived_sample_document.pdf");
        Assert.True(File.Exists(expectedNewPath));
        Assert.False(File.Exists(originalFile));

        // Undo
        var undoResult = await _engine.UndoRenameAsync(result.UndoPayloadJson!);
        Assert.True(undoResult.Success);
        Assert.True(File.Exists(originalFile));
        Assert.False(File.Exists(expectedNewPath));
    }

    [Fact]
    public async Task ExecuteRenameAsync_CaseOnlyRename_SucceedsOnNTFS()
    {
        var file = Path.Combine(_testDir, "readme.txt");
        File.WriteAllText(file, "hello");

        var rule = new RenameRule
        {
            CaseTransform = RenameCaseTransform.UpperCase
        };

        var preview = _engine.GeneratePreview(new[] { file }, rule);
        Assert.Single(preview);
        Assert.Equal("README.txt", preview[0].NewFileName);
        Assert.False(preview[0].HasConflict);

        var result = await _engine.ExecuteRenameAsync(preview);
        Assert.True(result.Success);
        Assert.Equal(1, result.AffectedCount);

        var newPath = Path.Combine(_testDir, "README.txt");
        Assert.True(File.Exists(newPath));
        var files = Directory.GetFiles(_testDir);
        Assert.Contains(files, f => Path.GetFileName(f) == "README.txt");
    }
}

public class DuplicateDetectorTests : IDisposable
{
    private readonly string _testDir;
    private readonly DuplicateDetector _detector;

    public DuplicateDetectorTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), $"WinForge_DupTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDir);
        _detector = new DuplicateDetector();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testDir))
            {
                Directory.Delete(_testDir, true);
            }
        }
        catch { }
    }

    [Fact]
    public async Task ScanDuplicatesAsync_FindsIdenticalFiles()
    {
        var content = new string('A', 5000); // 5 KB
        var file1 = Path.Combine(_testDir, "original.txt");
        var file2 = Path.Combine(_testDir, "copy.txt");
        var file3 = Path.Combine(_testDir, "different.txt");

        File.WriteAllText(file1, content);
        File.WriteAllText(file2, content);
        File.WriteAllText(file3, new string('B', 5000)); // Same size, different content

        var options = new DuplicateScanOptions
        {
            RootDirectories = new() { _testDir },
            MinFileSizeBytes = 100
        };

        var groups = await _detector.ScanDuplicatesAsync(options);

        Assert.Single(groups);
        Assert.Equal(2, groups[0].Items.Count);
        Assert.True(groups[0].WastedBytes > 0);
    }

    [Fact]
    public void ApplySelectionPolicy_KeepOldest_SelectsNewerItemForRemoval()
    {
        var group = new DuplicateGroup
        {
            FileSizeBytes = 2048,
            HashHex = "ABC",
            Items = new List<DuplicateFileItem>
            {
                new() { FullPath = "C:\\file_old.txt", CreatedAt = DateTime.UtcNow.AddDays(-5), IsSelectedForRemoval = false },
                new() { FullPath = "C:\\file_new.txt", CreatedAt = DateTime.UtcNow, IsSelectedForRemoval = false }
            }
        };

        _detector.ApplySelectionPolicy(new[] { group }, DuplicateSelectionPolicy.KeepOldest);

        Assert.False(group.Items[0].IsSelectedForRemoval);
        Assert.True(group.Items[1].IsSelectedForRemoval);
    }
}

public class StorageAnalyzerTests : IDisposable
{
    private readonly string _testDir;
    private readonly StorageAnalyzer _analyzer;

    public StorageAnalyzerTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), $"WinForge_StorageTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDir);
        _analyzer = new StorageAnalyzer();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testDir))
            {
                Directory.Delete(_testDir, true);
            }
        }
        catch { }
    }

    [Fact]
    public async Task AnalyzeDirectoryAsync_ComputesCorrectTotalsAndCategories()
    {
        var subDir = Path.Combine(_testDir, "sub");
        Directory.CreateDirectory(subDir);

        File.WriteAllBytes(Path.Combine(_testDir, "video.mp4"), new byte[2000]);
        File.WriteAllBytes(Path.Combine(subDir, "doc.pdf"), new byte[1000]);

        var result = await _analyzer.AnalyzeDirectoryAsync(_testDir, maxDepth: 2);

        Assert.NotNull(result.RootNode);
        Assert.Equal(3000, result.TotalSizeBytes);
        Assert.Equal(2, result.TotalFileCount);
        Assert.NotEmpty(result.Categories);
    }
}

public class ProcessManagerTests
{
    [Fact]
    public async Task GetProcessesAsync_ReturnsActiveProcessesWithCurrentProcessIncluded()
    {
        var pm = new ProcessManager();
        var processes = await pm.GetProcessesAsync();

        Assert.NotEmpty(processes);

        var currentPid = Environment.ProcessId;
        var current = processes.FirstOrDefault(p => p.Id == currentPid);
        Assert.NotNull(current);
        Assert.True(current.WorkingSetBytes > 0);
    }

    [Fact]
    public async Task TerminateProcess_GuardsCriticalSystemProcesses()
    {
        var pm = new ProcessManager();
        // csrss or explorer PID check
        var processes = await pm.GetProcessesAsync();
        var sysProc = processes.FirstOrDefault(p => p.IsSystemProcess);

        if (sysProc != null)
        {
            var result = await pm.TerminateProcessAsync(sysProc.Id, force: false);
            Assert.False(result.Success);
            Assert.Contains("Refusing to terminate critical Windows system process", result.ErrorMessage);
        }
    }
}

public class SystemCleanerTests
{
    [Fact]
    public async Task ScanJunkAsync_DiscoversStandardCategories()
    {
        var cleaner = new SystemCleaner();
        var categories = await cleaner.ScanJunkAsync();

        Assert.NotEmpty(categories);
        Assert.Contains(categories, c => c.Id == "user_temp");

        var preview = cleaner.GenerateCleanPreview(categories);
        Assert.NotNull(preview.Title);
        Assert.Equal(ActionRisk.Review, preview.Risk);
    }
}
