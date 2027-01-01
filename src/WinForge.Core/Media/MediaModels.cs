using WinForge.Common.Models;

namespace WinForge.Core.Media;

public class CapturedImageItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public int Width { get; init; }
    public int Height { get; init; }
    public DateTime CapturedAt { get; init; } = DateTime.UtcNow;
    public string? ExtractedOcrText { get; set; }

    public string FormattedDimensions => $"{Width} × {Height} px";
    public string FormattedTime => CapturedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
}
