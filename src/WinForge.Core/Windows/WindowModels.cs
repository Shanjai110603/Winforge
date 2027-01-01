using WinForge.Common.Models;

namespace WinForge.Core.Windows;

public record RectBounds(int X, int Y, int Width, int Height);

public record DisplayMonitorInfo
{
    public string DeviceName { get; init; } = string.Empty;
    public string DisplayId { get; init; } = string.Empty;
    public RectBounds Bounds { get; init; } = new(0, 0, 1920, 1080);
    public RectBounds WorkingArea { get; init; } = new(0, 0, 1920, 1040);
    public bool IsPrimary { get; init; }
    public double DpiScale { get; init; } = 1.0;

    public string FormattedResolution => $"{Bounds.Width} × {Bounds.Height} {(IsPrimary ? "(Primary)" : "")}";
}

public record ZoneRect
{
    public int Id { get; init; }
    public double RelativeX { get; init; }      // 0.0 to 1.0
    public double RelativeY { get; init; }      // 0.0 to 1.0
    public double RelativeWidth { get; init; }  // 0.0 to 1.0
    public double RelativeHeight { get; init; } // 0.0 to 1.0

    public RectBounds ToAbsolute(RectBounds workArea, int padding = 8)
    {
        int x = (int)(workArea.X + (workArea.Width * RelativeX)) + padding;
        int y = (int)(workArea.Y + (workArea.Height * RelativeY)) + padding;
        int w = (int)(workArea.Width * RelativeWidth) - (padding * 2);
        int h = (int)(workArea.Height * RelativeHeight) - (padding * 2);
        return new RectBounds(x, y, Math.Max(w, 100), Math.Max(h, 100));
    }
}

public record ZoneLayout
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public List<ZoneRect> Zones { get; init; } = new();
    public bool IsCustom { get; init; }

    public int ZoneCount => Zones.Count;
}

public record CapturedWindowItem
{
    public IntPtr Handle { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public RectBounds Bounds { get; init; } = new(0, 0, 800, 600);
    public bool IsMaximized { get; init; }
    public bool IsAlwaysOnTop { get; set; }

    public string PinLabel => IsAlwaysOnTop ? "Unpin" : "Keep on top";
    public string DisplayName => string.IsNullOrWhiteSpace(Title) ? ProcessName : Title;
}

public record WorkspaceSnapshot
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public List<CapturedWindowItem> Windows { get; init; } = new();

    public string FormattedDate => CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public int WindowCount => Windows.Count;
}
