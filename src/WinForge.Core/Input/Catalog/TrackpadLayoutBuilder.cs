namespace WinForge.Core.Input.Catalog;

public static class TrackpadLayoutBuilder
{
    public static List<VisualTrackpadGestureModel> BuildGestures(HashSet<string>? disabledGestures = null)
    {
        var list = new List<VisualTrackpadGestureModel>
        {
            new() { GestureId = "Tap1F", DisplayName = "1-Finger Tap", GestureDescription = "Primary click on single tap", Glyph = "\uE8EF" },
            new() { GestureId = "Tap2F", DisplayName = "2-Finger Tap", GestureDescription = "Secondary right-click", Glyph = "\uE8EF" },
            new() { GestureId = "Scroll2F", DisplayName = "2-Finger Scroll", GestureDescription = "Pan vertically and horizontally", Glyph = "\uE8CB" },
            new() { GestureId = "Pinch2F", DisplayName = "2-Finger Pinch", GestureDescription = "Pinch to zoom in or out", Glyph = "\uE71E" },
            new() { GestureId = "Swipe3F", DisplayName = "3-Finger Swipes", GestureDescription = "Task View (Up) & Alt-Tab (Left/Right)", Glyph = "\uE7C4" },
            new() { GestureId = "Tap3F", DisplayName = "3-Finger Tap", GestureDescription = "Windows Search / Cortana trigger", Glyph = "\uE721" },
            new() { GestureId = "Swipe4F", DisplayName = "4-Finger Swipes", GestureDescription = "Switch Virtual Desktops", Glyph = "\uE7F4" },
            new() { GestureId = "CornerClickL", DisplayName = "Bottom-Left Clickpad", GestureDescription = "Physical primary click zone", Glyph = "\uE945" },
            new() { GestureId = "CornerClickR", DisplayName = "Bottom-Right Clickpad", GestureDescription = "Physical secondary click zone", Glyph = "\uE945" }
        };

        foreach (var g in list)
        {
            if (disabledGestures != null && disabledGestures.Contains(g.GestureId))
            {
                g.State = HardwareControlState.Disabled;
            }
            else
            {
                g.State = HardwareControlState.Active;
            }
        }

        return list;
    }
}
