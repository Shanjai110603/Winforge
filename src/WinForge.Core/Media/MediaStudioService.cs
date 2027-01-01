using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using WinForge.Common.Models;

namespace WinForge.Core.Media;

public interface IMediaStudioService
{
    Task<CapturedImageItem> CaptureFullScreenAsync(string? customFileName = null);
    Task<ActionResult> RedactRegionAsync(string imagePath, Rectangle region, bool blackout = true);
    IReadOnlyList<CapturedImageItem> GetRecentCaptures();
    string CapturesFolder { get; }
}

public class MediaStudioService : IMediaStudioService
{
    private readonly string _capturesDir;
    private readonly List<CapturedImageItem> _recentCaptures = new();

    #region Win32 Display Metrics

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    #endregion

    public MediaStudioService(string? folder = null)
    {
        _capturesDir = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinForge", "Captures");
        Directory.CreateDirectory(_capturesDir);
        LoadEarlierCaptures();
    }

    public string CapturesFolder => _capturesDir;

    private void LoadEarlierCaptures()
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var file in new DirectoryInfo(_capturesDir).GetFiles("*.png").OrderByDescending(f => f.LastWriteTimeUtc).Take(50))
        {
            try
            {
                // Without validation only the header is read, which has the size.
                using var stream = file.OpenRead();
                using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);
                _recentCaptures.Add(new CapturedImageItem { FilePath = file.FullName, FileName = file.Name, Width = image.Width, Height = image.Height, CapturedAt = file.LastWriteTimeUtc });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { } // Not a picture
        }
    }

    public IReadOnlyList<CapturedImageItem> GetRecentCaptures() => _recentCaptures.OrderByDescending(c => c.CapturedAt).ToList();

    public async Task<CapturedImageItem> CaptureFullScreenAsync(string? customFileName = null)
    {
        return await Task.Run(() =>
        {
            int left = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int top = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int width = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int height = GetSystemMetrics(SM_CYVIRTUALSCREEN);

            if (width <= 0 || height <= 0)
            {
                left = 0;
                top = 0;
                width = GetSystemMetrics(SM_CXSCREEN);
                height = GetSystemMetrics(SM_CYSCREEN);
            }

            if (width <= 0) width = 1920;
            if (height <= 0) height = 1080;

            var fileName = string.IsNullOrWhiteSpace(customFileName)
                ? $"Capture_{DateTime.Now:yyyyMMdd_HHmmss}.png"
                : customFileName;

            var filePath = Path.Combine(_capturesDir, fileName);

            using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using var gfx = Graphics.FromImage(bmp);
            gfx.CopyFromScreen(left, top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);

            bmp.Save(filePath, ImageFormat.Png);

            var item = new CapturedImageItem
            {
                FilePath = filePath,
                FileName = fileName,
                Width = width,
                Height = height,
                CapturedAt = DateTime.UtcNow
            };

            _recentCaptures.Insert(0, item);
            return item;
        });
    }

    public async Task<ActionResult> RedactRegionAsync(string imagePath, Rectangle region, bool blackout = true)
    {
        return await Task.Run(() =>
        {
            if (!File.Exists(imagePath))
            {
                return ActionResult.Fail("Target image not found.");
            }

            try
            {
                // Read into memory stream to prevent GDI+ locking the file on disk
                byte[] fileBytes = File.ReadAllBytes(imagePath);
                using (var ms = new MemoryStream(fileBytes))
                using (var bmp = new Bitmap(ms))
                {
                    region.Intersect(new Rectangle(0, 0, bmp.Width, bmp.Height));
                    if (region.Width <= 0 || region.Height <= 0) return ActionResult.Fail("The chosen area is outside the picture.");

                    using (var gfx = Graphics.FromImage(bmp))
                    {
                        if (blackout)
                        {
                            using var brush = new SolidBrush(Color.Black);
                            gfx.FillRectangle(brush, region);
                        }
                        else
                        {
                            // Pixelate / gray out
                            using var brush = new SolidBrush(Color.FromArgb(180, Color.DarkSlateGray));
                            gfx.FillRectangle(brush, region);
                        }
                    }

                    var tempPath = Path.Combine(Path.GetDirectoryName(imagePath)!, $"redacted_{Guid.NewGuid():N}.png");
                    bmp.Save(tempPath, ImageFormat.Png);

                    File.Move(tempPath, imagePath, overwrite: true);
                }

                return ActionResult.Ok("The chosen area is black now. The original picture was replaced.", affectedCount: 1);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Failed to redact image: {ex.Message}");
            }
        });
    }
}
