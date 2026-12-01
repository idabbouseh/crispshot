using System.Collections.Generic;
using System.Globalization;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Selection;

/// <summary>Text shown by the overlay.</summary>
public static class OverlayText
{
    /// <summary>"1280 × 720".</summary>
    public static string Size(int width, int height) =>
        width.ToString(CultureInfo.InvariantCulture) + " × " + height.ToString(CultureInfo.InvariantCulture);

    /// <summary>"#RRGGBB" from 0xAARRGGBB (alpha ignored).</summary>
    public static string Color(uint argb) => "#" + (argb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);

    /// <summary>"x, y".</summary>
    public static string Position(PointI p) =>
        p.X.ToString(CultureInfo.InvariantCulture) + ", " + p.Y.ToString(CultureInfo.InvariantCulture);
}

/// <summary>One entry of the overlay's hint bar.</summary>
public sealed class HintItem
{
    public HintItem(string key, string label, bool isActive, OverlayMode? mode)
    {
        Key = key;
        Label = label;
        IsActive = isActive;
        Mode = mode;
    }

    /// <summary>Key cap text ("E", "Esc"); empty for none.</summary>
    public string Key { get; }
    public string Label { get; }
    public bool IsActive { get; }
    /// <summary>The mode this entry switches to, or null for a plain hint.</summary>
    public OverlayMode? Mode { get; }
}

public static class HintBar
{
    private static readonly OverlayMode[] CycleOrder =
        { OverlayMode.Capture, OverlayMode.Edit, OverlayMode.Text, OverlayMode.Record, OverlayMode.Scroll };

    /// <summary>All modes in the order Tab cycles through them.</summary>
    public static IReadOnlyList<OverlayMode> ModeOrder => CycleOrder;

    public static string KeyFor(OverlayMode mode) => mode switch
    {
        OverlayMode.Edit => "E",
        OverlayMode.Text => "T",
        OverlayMode.Record => "R",
        OverlayMode.Scroll => "S",
        _ => "",
    };

    public static string LabelFor(OverlayMode mode) => mode switch
    {
        OverlayMode.Edit => "Edit",
        OverlayMode.Text => "Text",
        OverlayMode.Record => "Record",
        OverlayMode.Scroll => "Scroll",
        _ => "Capture",
    };

    /// <summary>
    /// The entries for the hint bar: one per available mode (the active one highlighted) when mode
    /// switching is allowed, else only the active mode; then the phase hint and Esc.
    /// </summary>
    public static IReadOnlyList<HintItem> Build(IReadOnlyCollection<OverlayMode> available, OverlayMode active, bool allowSwitch, SelectionPhase phase)
    {
        var items = new List<HintItem>();
        if (allowSwitch)
        {
            foreach (var mode in CycleOrder)
            {
                if (mode == active || Contains(available, mode)) items.Add(new HintItem(KeyFor(mode), LabelFor(mode), mode == active, mode));
            }
        }
        else
        {
            items.Add(new HintItem("", LabelFor(active), true, active));
        }
        if (phase == SelectionPhase.Adjusting) items.Add(new HintItem("Enter", "Confirm", false, null));
        items.Add(new HintItem("Esc", "Cancel", false, null));
        return items;
    }

    private static bool Contains(IReadOnlyCollection<OverlayMode> modes, OverlayMode mode)
    {
        foreach (var m in modes)
        {
            if (m == mode) return true;
        }
        return false;
    }
}
