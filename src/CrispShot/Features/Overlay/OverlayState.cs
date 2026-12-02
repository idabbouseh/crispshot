using System.Collections.Generic;
using CrispShot.Core.Geometry;
using CrispShot.Core.Selection;
using CrispShot.Themes;
using Drawing = System.Drawing;

namespace CrispShot.Features.Overlay;

/// <summary>Theme colours the overlay uses, read once per selection (the overlay does not animate
/// or follow theme changes while it is up).</summary>
internal sealed class OverlayColors
{
    public Drawing.Color Accent { get; set; } = Drawing.Color.FromArgb(0x00, 0x5F, 0xB8);
    public Drawing.Color TextOnAccent { get; set; } = Drawing.Color.White;

    public static OverlayColors FromTheme()
    {
        var accent = ThemeManager.Accent;
        var onAccent = ThemeManager.GetColor("TextOnAccentBrush");
        var colors = new OverlayColors { Accent = Drawing.Color.FromArgb(255, accent.R, accent.G, accent.B) };
        // GetColor returns transparent before the theme is initialised; fall back to contrast.
        colors.TextOnAccent = onAccent.A == 0
            ? (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B > 150 ? Drawing.Color.Black : Drawing.Color.White)
            : Drawing.Color.FromArgb(255, onAccent.R, onAccent.G, onAccent.B);
        return colors;
    }
}

/// <summary>
/// Everything the overlay draws, as plain data. <see cref="OverlayRenderer"/> turns it into
/// pixels on any <c>Graphics</c>, so self-tests snapshot states without showing a window.
/// </summary>
internal sealed class OverlayState
{
    public ScreenLayout Layout { get; set; } = null!;
    public SelectionPhase Phase { get; set; }
    /// <summary>The bright area with the accent border (empty: everything dimmed).</summary>
    public RectI Highlight { get; set; }
    public PointI Cursor { get; set; }
    public bool ShowHandles { get; set; }
    public bool ShowSizeLabel { get; set; }
    public bool ShowMagnifier { get; set; }
    /// <summary>The colour under the pointer was just copied: the readout says "Copied #RRGGBB".</summary>
    public bool ColorCopied { get; set; }
    /// <summary>Hint bar entries; empty hides the bar.</summary>
    public IReadOnlyList<HintItem> Hints { get; set; } = new HintItem[0];
    public OverlayColors Colors { get; set; } = new OverlayColors();

    public static OverlayState From(SelectionMachine machine, bool magnifierEnabled, OverlayColors colors, bool colorCopied = false)
    {
        var phase = machine.Phase;
        var highlight = machine.Highlight;
        bool resizing = phase == SelectionPhase.Adjusting && machine.ActiveHandle != HandleKind.None && machine.ActiveHandle != HandleKind.Move;
        return new OverlayState
        {
            Layout = machine.Layout,
            Phase = phase,
            Highlight = highlight,
            Cursor = machine.Cursor,
            ShowHandles = phase == SelectionPhase.Adjusting,
            ShowSizeLabel = !highlight.IsEmpty && phase != SelectionPhase.Done,
            ShowMagnifier = magnifierEnabled &&
                (phase == SelectionPhase.Hover || phase == SelectionPhase.Pressed || phase == SelectionPhase.Dragging || resizing),
            Hints = phase == SelectionPhase.Done
                ? new HintItem[0]
                : HintBar.Build(machine.Options.AvailableModes, machine.Mode, machine.Options.AllowModeSwitch, phase),
            Colors = colors,
            ColorCopied = colorCopied,
        };
    }
}
