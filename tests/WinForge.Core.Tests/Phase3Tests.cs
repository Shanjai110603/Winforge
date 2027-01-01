using WinForge.Core.Applications;
using WinForge.Core.Clipboard;
using WinForge.Core.Media;
using Xunit;

namespace WinForge.Core.Tests;

public class ClipboardStudioTests
{
    [Fact]
    public void AnalyzeSensitivity_DetectsAndMasksValidCreditCard()
    {
        var service = new ClipboardStudioService();
        // Valid Luhn card number: 4532 0151 1283 0366
        var text = "Customer payment card is 4532-0151-1283-0366 on file";
        var (isSensitive, type, masked) = service.AnalyzeSensitivity(text);

        Assert.True(isSensitive);
        Assert.Equal(SensitiveDataType.CreditCard, type);
        Assert.Contains("4532 •••• •••• 0366", masked);
        Assert.DoesNotContain("0151-1283", masked);
    }

    [Fact]
    public void AnalyzeSensitivity_IgnoresInvalidLuhnNumbers()
    {
        var service = new ClipboardStudioService();
        // Invalid Luhn number
        var text = "Reference number: 1234-5678-9012-3456";
        var (isSensitive, type, masked) = service.AnalyzeSensitivity(text);

        Assert.False(isSensitive);
        Assert.Equal(SensitiveDataType.None, type);
        Assert.Equal(text, masked);
    }

    [Fact]
    public void AnalyzeSensitivity_DetectsOpenAiApiKey()
    {
        var service = new ClipboardStudioService();
        var text = "sk-proj-abcdef1234567890abcdef123456";
        var (isSensitive, type, masked) = service.AnalyzeSensitivity(text);

        Assert.True(isSensitive);
        Assert.Equal(SensitiveDataType.ApiKey, type);
        Assert.Contains("••••••••••••••••", masked);
        Assert.DoesNotContain("abcdef1234567890abcdef123456", masked);
    }

    [Fact]
    public void AnalyzeSensitivity_DetectsAwsAccessKey()
    {
        var service = new ClipboardStudioService();
        var text = "export AWS_ACCESS_KEY_ID=AKIAIOSFODNN7EXAMPLE";
        var (isSensitive, type, masked) = service.AnalyzeSensitivity(text);

        Assert.True(isSensitive);
        Assert.Equal(SensitiveDataType.ApiKey, type);
        Assert.Contains("AKIA••••••••••••", masked);
    }

    [Fact]
    public void AnalyzeSensitivity_DetectsGitHubToken()
    {
        var service = new ClipboardStudioService();
        var text = "ghp_1234567890abcdefghijklmnopqrstuvwxyz";
        var (isSensitive, type, masked) = service.AnalyzeSensitivity(text);

        Assert.True(isSensitive);
        Assert.Equal(SensitiveDataType.ApiKey, type);
        Assert.Contains("ghp_••••••••••••••••", masked);
    }

    [Theory]
    [InlineData("  spaces  ", TextTransformType.Trim, "spaces")]
    [InlineData("WINFORGE", TextTransformType.LowerCase, "winforge")]
    [InlineData("winforge", TextTransformType.UpperCase, "WINFORGE")]
    [InlineData("hello world", TextTransformType.TitleCase, "Hello World")]
    [InlineData("hello world & more", TextTransformType.UrlEncode, "hello%20world%20%26%20more")]
    [InlineData("hello%20world%20%26%20more", TextTransformType.UrlDecode, "hello world & more")]
    [InlineData("winforge", TextTransformType.Base64Encode, "d2luZm9yZ2U=")]
    [InlineData("d2luZm9yZ2U=", TextTransformType.Base64Decode, "winforge")]
    public async Task TransformTextAsync_ExecutesTransformsAccurately(string input, TextTransformType transform, string expected)
    {
        var service = new ClipboardStudioService();
        var result = await service.TransformTextAsync(input, transform);
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task TransformTextAsync_StripsMarkdownSyntax()
    {
        var service = new ClipboardStudioService();
        var md = "**bold** and _italic_ and `code`";
        var stripped = await service.TransformTextAsync(md, TextTransformType.StripMarkdown);
        Assert.Equal("bold and italic and code", stripped);
    }

    [Fact]
    public async Task HistoryPinningAndClear_PreservesPinnedItems()
    {
        var service = new ClipboardStudioService();
        await service.ClearHistoryAsync();

        var item1 = await service.AddItemAsync("Temporary snippet");
        var item2 = await service.AddItemAsync("Permanent snippet");

        await service.SetPinnedAsync(item2.Id, true);
        await service.ClearHistoryAsync();

        var history = service.GetHistory();
        Assert.Single(history);
        Assert.Equal("Permanent snippet", history[0].Text);
        Assert.True(history[0].IsPinned);
    }
}

public class AppManagerModelsTests
{
    [Fact]
    public void InstalledAppItem_FormatsSizeCorrectly()
    {
        var zeroApp = new InstalledAppItem { EstimatedSizeBytes = 0 };
        Assert.Equal("Unknown size", zeroApp.FormattedSize);

        var kbApp = new InstalledAppItem { EstimatedSizeBytes = 512 * 1024 };
        Assert.Contains("KB", kbApp.FormattedSize);

        var mbApp = new InstalledAppItem { EstimatedSizeBytes = 45 * 1024 * 1024 };
        Assert.Contains("MB", mbApp.FormattedSize);

        var gbApp = new InstalledAppItem { EstimatedSizeBytes = (long)2.5 * 1024 * 1024 * 1024 };
        Assert.Contains("GB", gbApp.FormattedSize);
    }

    [Fact]
    public void LeftoverItem_PropertiesHoldCorrectValues()
    {
        var leftover = new LeftoverItem
        {
            Path = @"C:\Users\test\AppData\Roaming\OldVendor",
            Type = LeftoverType.Directory,
            SizeBytes = 1048576,
            Description = "Orphaned vendor directory"
        };

        Assert.Equal(LeftoverType.Directory, leftover.Type);
        Assert.Equal(@"C:\Users\test\AppData\Roaming\OldVendor", leftover.Path);
        Assert.Equal("Orphaned vendor directory", leftover.Description);
        Assert.Contains("MB", leftover.FormattedSize);
    }
}

public class MediaStudioModelsTests
{
    [Fact]
    public void CapturedImageItem_FormatsDimensionsAndTime()
    {
        var item = new CapturedImageItem
        {
            FileName = "WinForge_Capture_20261006.png",
            FilePath = @"C:\Captures\test.png",
            Width = 1920,
            Height = 1080,
            CapturedAt = new DateTime(2026, 10, 6, 14, 30, 0, DateTimeKind.Utc)
        };

        Assert.Equal("1920 × 1080 px", item.FormattedDimensions);
        Assert.Equal(item.CapturedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), item.FormattedTime);
    }
}

public class AppManagerSecurityTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\Test\\uninst.exe\" /silent", "C:\\Program Files\\Test\\uninst.exe", "/silent")]
    [InlineData("cmd.exe /c echo hello", "cmd.exe", "/c echo hello")]
    [InlineData("\"C:\\Program Files (x86)\\App\\uninstall.exe\"", "C:\\Program Files (x86)\\App\\uninstall.exe", "")]
    public void ParseUninstallCommand_ResolvesExecutableAndArguments(string cmd, string expectedExe, string expectedArgs)
    {
        var (exe, args) = AppManagerService.ParseUninstallCommand(cmd);
        Assert.Equal(expectedExe, exe);
        Assert.Equal(expectedArgs, args);
    }
}

public class MediaStudioServiceTests : IDisposable
{
    private readonly string _tempFile;

    public MediaStudioServiceTests()
    {
        _tempFile = Path.Combine(Path.GetTempPath(), $"WinForge_Media_{Guid.NewGuid():N}.png");
        using var bmp = new System.Drawing.Bitmap(100, 100);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        g.Clear(System.Drawing.Color.Red);
        bmp.Save(_tempFile, System.Drawing.Imaging.ImageFormat.Png);
    }

    public void Dispose()
    {
        try { if (File.Exists(_tempFile)) File.Delete(_tempFile); } catch { }
    }

    [Fact]
    public async Task RedactRegionAsync_AppliesSolidRedactionWithoutFileLock()
    {
        var service = new MediaStudioService();
        var result = await service.RedactRegionAsync(_tempFile, new System.Drawing.Rectangle(10, 10, 50, 50), blackout: true);

        Assert.True(result.Success);
        Assert.True(File.Exists(_tempFile));

        // Ensure file is completely unlocked and readable
        byte[] bytes = File.ReadAllBytes(_tempFile);
        Assert.NotEmpty(bytes);
    }
}

