using System.Security.Cryptography;
using System.Text;
using WinForge.Core.Files;
using WinForge.Core.Media;
using WinForge.Core.Storage;
using Xunit;

namespace WinForge.Core.Tests;

public class FileChecksumTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FileChecksumService _service = new();

    public FileChecksumTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "WinForge_Checksum_Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task ComputeHashes_ReturnsValidCryptographicHashes()
    {
        var testFile = Path.Combine(_tempDir, "sample.txt");
        var content = "WinForge 2026 Test Content";
        File.WriteAllText(testFile, content);

        var result = await _service.ComputeHashesAsync(testFile);

        Assert.NotNull(result);
        Assert.Equal("sample.txt", result.FileName);
        Assert.NotEmpty(result.Md5);
        Assert.NotEmpty(result.Sha1);
        Assert.NotEmpty(result.Sha256);
        Assert.NotEmpty(result.Sha512);

        // Verify SHA-256 against known .NET calculation
        using var sha256 = SHA256.Create();
        var expectedBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(content));
        var expectedHex = Convert.ToHexString(expectedBytes).ToLowerInvariant();
        Assert.Equal(expectedHex, result.Sha256);

        // Verify hash matching
        Assert.True(_service.VerifyHash(result.Sha256, expectedHex));
        Assert.True(_service.VerifyHash(result.Sha256, expectedHex.ToUpperInvariant()));
        Assert.False(_service.VerifyHash(result.Sha256, "1234567890abcdef"));
    }

    [Fact]
    public async Task ComputeHashes_ThrowsOnMissingFile()
    {
        var missingFile = Path.Combine(_tempDir, "non_existent_file.bin");
        await Assert.ThrowsAsync<FileNotFoundException>(() => _service.ComputeHashesAsync(missingFile));
    }
}

public class FileOrganizerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FileOrganizerService _service = new();

    public FileOrganizerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "WinForge_Organizer_Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task OrganizeAndUndo_CorrectlyCategorizesAndReverts()
    {
        // Setup mock test files in temp folder
        var docFile = Path.Combine(_tempDir, "contract.pdf");
        var imgFile = Path.Combine(_tempDir, "photo.png");
        var codeFile = Path.Combine(_tempDir, "program.cs");
        var archiveFile = Path.Combine(_tempDir, "backup.zip");

        File.WriteAllText(docFile, "sample pdf");
        File.WriteAllText(imgFile, "sample png");
        File.WriteAllText(codeFile, "sample code");
        File.WriteAllText(archiveFile, "sample zip");

        // 1. Preview
        var preview = await _service.PreviewOrganizationAsync(_tempDir, OrganizationStrategy.ByCategory);
        Assert.Equal(4, preview.TotalFiles);
        Assert.Contains(preview.PlannedMoves, m => m.RelativeDestinationFolder == "Documents");
        Assert.Contains(preview.PlannedMoves, m => m.RelativeDestinationFolder == "Images");
        Assert.Contains(preview.PlannedMoves, m => m.RelativeDestinationFolder == "Code");
        Assert.Contains(preview.PlannedMoves, m => m.RelativeDestinationFolder == "Archives");

        // 2. Execute
        var execResult = await _service.ExecuteOrganizationAsync(preview);
        Assert.True(execResult.Success);
        Assert.Equal(4, execResult.FilesMoved);
        Assert.NotNull(execResult.ManifestPath);

        // Verify files moved
        Assert.False(File.Exists(docFile));
        Assert.True(File.Exists(Path.Combine(_tempDir, "Documents", "contract.pdf")));
        Assert.True(File.Exists(Path.Combine(_tempDir, "Images", "photo.png")));
        Assert.True(File.Exists(Path.Combine(_tempDir, "Code", "program.cs")));
        Assert.True(File.Exists(Path.Combine(_tempDir, "Archives", "backup.zip")));

        // 3. Undo
        var undoResult = await _service.UndoOrganizationAsync(execResult.ManifestPath);
        Assert.True(undoResult.Success);
        Assert.Equal(4, undoResult.AffectedCount);

        // Verify files restored
        Assert.True(File.Exists(docFile));
        Assert.True(File.Exists(imgFile));
        Assert.True(File.Exists(codeFile));
        Assert.True(File.Exists(archiveFile));
    }
}

public class EmptyFolderFinderTests : IDisposable
{
    private readonly string _tempDir;
    private readonly EmptyFolderFinder _finder = new();

    public EmptyFolderFinderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "WinForge_EmptyFolder_Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task FindAndDeleteEmptyFolders_DetectsAndPurgesCorrectly()
    {
        // Create tree:
        // temp/
        //   empty1/
        //   empty2/nested_empty/
        //   not_empty/
        //     file.txt
        var empty1 = Path.Combine(_tempDir, "empty1");
        var empty2 = Path.Combine(_tempDir, "empty2");
        var nestedEmpty = Path.Combine(empty2, "nested_empty");
        var notEmpty = Path.Combine(_tempDir, "not_empty");

        Directory.CreateDirectory(empty1);
        Directory.CreateDirectory(nestedEmpty);
        Directory.CreateDirectory(notEmpty);
        File.WriteAllText(Path.Combine(notEmpty, "file.txt"), "hello");

        var result = await _finder.FindEmptyFoldersAsync(_tempDir);

        Assert.NotEmpty(result.EmptyFolders);
        // empty1, nested_empty, and empty2 should all be marked empty
        Assert.Contains(result.EmptyFolders, f => f.FullPath == empty1);
        Assert.Contains(result.EmptyFolders, f => f.FullPath == nestedEmpty);
        Assert.DoesNotContain(result.EmptyFolders, f => f.FullPath == notEmpty);

        // Delete empty folders
        var deleteResult = await _finder.DeleteEmptyFoldersAsync(result.EmptyFolders.Select(f => f.FullPath).ToList());
        Assert.True(deleteResult.Success);

        Assert.False(Directory.Exists(empty1));
        Assert.False(Directory.Exists(nestedEmpty));
        Assert.True(Directory.Exists(notEmpty));
    }

    [Fact]
    public async Task DeleteEmptyFolders_SkipsNonEmptyFoldersSafely()
    {
        var nonFolder = Path.Combine(_tempDir, "has_files");
        Directory.CreateDirectory(nonFolder);
        File.WriteAllText(Path.Combine(nonFolder, "important.doc"), "secret data");

        // Attempting to delete non-empty folder
        var deleteResult = await _finder.DeleteEmptyFoldersAsync(new[] { nonFolder });

        // It must NOT delete the non-empty folder
        Assert.True(Directory.Exists(nonFolder));
        Assert.True(File.Exists(Path.Combine(nonFolder, "important.doc")));
        Assert.Equal(0, deleteResult.AffectedCount);
    }
}

public class ScreenColorPickerTests
{
    [Fact]
    public void ConvertColor_ConvertsPureRedAccurately()
    {
        var result = ScreenColorPickerService.ConvertColor(10, 20, 255, 0, 0);

        Assert.Equal(10, result.X);
        Assert.Equal(20, result.Y);
        Assert.Equal("#FF0000", result.Hex);
        Assert.Equal("rgb(255, 0, 0)", result.RgbString);
        Assert.Equal("hsl(0, 100%, 50%)", result.HslString);
        Assert.Equal("cmyk(0%, 100%, 100%, 0%)", result.CmykString);
    }

    [Fact]
    public void ConvertColor_ConvertsPureBlueAccurately()
    {
        var result = ScreenColorPickerService.ConvertColor(50, 100, 0, 0, 255);

        Assert.Equal("#0000FF", result.Hex);
        Assert.Equal("rgb(0, 0, 255)", result.RgbString);
        Assert.Equal("hsl(240, 100%, 50%)", result.HslString);
        Assert.Equal("cmyk(100%, 100%, 0%, 0%)", result.CmykString);
    }
}
