namespace WinForge.Core.Input.Catalog;

public static class ModularMouseLayoutBuilder
{
    public static List<VisualMouseButtonModel> BuildMouseButtons(
        MouseLayoutProfile profile,
        bool hasHorizontalWheel = false,
        HashSet<string>? disabledButtons = null,
        Dictionary<string, string>? customActions = null)
    {
        var buttons = new List<VisualMouseButtonModel>();

        // 1. Primary Left and Right Click
        buttons.Add(new VisualMouseButtonModel
        {
            ButtonId = "Left",
            DisplayName = "Primary Left Click",
            Description = "Standard selection and drag click"
        });

        buttons.Add(new VisualMouseButtonModel
        {
            ButtonId = "Right",
            DisplayName = "Secondary Right Click",
            Description = "Context menu click"
        });

        // 2. Middle Wheel Click
        buttons.Add(new VisualMouseButtonModel
        {
            ButtonId = "Middle",
            DisplayName = "Middle Click / Wheel",
            Description = "Auto-scroll & tab closing click"
        });

        // 3. Horizontal Wheel Tilt (if present)
        if (hasHorizontalWheel || profile == MouseLayoutProfile.Gaming8Button)
        {
            buttons.Add(new VisualMouseButtonModel
            {
                ButtonId = "TiltLeft",
                DisplayName = "Wheel Tilt Left",
                Description = "Horizontal pan left"
            });

            buttons.Add(new VisualMouseButtonModel
            {
                ButtonId = "TiltRight",
                DisplayName = "Wheel Tilt Right",
                Description = "Horizontal pan right"
            });
        }

        // 4. Thumb Cluster (5-button & 8-button)
        if (profile is MouseLayoutProfile.Ergonomic5Button or MouseLayoutProfile.Gaming8Button or MouseLayoutProfile.MmoGrid12Button)
        {
            buttons.Add(new VisualMouseButtonModel
            {
                ButtonId = "Thumb1",
                DisplayName = "Thumb Button 1 (Back)",
                Description = "Browser & Explorer Back (XButton1)"
            });

            buttons.Add(new VisualMouseButtonModel
            {
                ButtonId = "Thumb2",
                DisplayName = "Thumb Button 2 (Forward)",
                Description = "Browser & Explorer Forward (XButton2)"
            });
        }

        // 5. Gaming 8-Button extras (Sniper / DPI)
        if (profile == MouseLayoutProfile.Gaming8Button)
        {
            buttons.Add(new VisualMouseButtonModel
            {
                ButtonId = "Thumb3",
                DisplayName = "Thumb Button 3 (Sniper)",
                Description = "Momentary DPI shift or macro trigger"
            });

            buttons.Add(new VisualMouseButtonModel
            {
                ButtonId = "Dpi",
                DisplayName = "DPI Cycle Button",
                Description = "Toggle optical sensor sensitivity profiles"
            });
        }

        // Apply disabled states
        foreach (var b in buttons)
        {
            if (disabledButtons != null && disabledButtons.Contains(b.ButtonId))
            {
                b.State = HardwareControlState.Disabled;
            }
            else if (customActions != null && customActions.TryGetValue(b.ButtonId, out var action))
            {
                b.State = HardwareControlState.Customized;
                b.CustomAction = action;
            }
            else
            {
                b.State = HardwareControlState.Active;
            }
        }

        return buttons;
    }
}
