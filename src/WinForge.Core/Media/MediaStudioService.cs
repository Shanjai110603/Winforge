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

    public MediaStudioService()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _capturesDir = Path.Combine(localAppData, "WinForge", "Captures");
        Directory.CreateDirectory(_capturesDir);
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

                return ActionResult.Ok("Applied redaction mask over specified region.", affectedCount: 1);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Failed to redact image: {ex.Message}");
            }
        });
    }
}
