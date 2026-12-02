using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;
using CrispShot.Core.Ocr;

namespace CrispShot.Core.Guides;

/// <summary>One RAWINPUTDEVICE entry, as plain values so a unit test can read what is requested.</summary>
public readonly struct RawDeviceRequest
{
    public RawDeviceRequest(ushort usagePage, ushort usage, uint flags, bool withWindow)
    {
        UsagePage = usagePage;
        Usage = usage;
        Flags = flags;
        WithWindow = withWindow;
    }

    public ushort UsagePage { get; }
    public ushort Usage { get; }
    public uint Flags { get; }

    /// <summary>True when the entry names the receiving window (RIDEV_REMOVE requires none).</summary>
    public bool WithWindow { get; }
}

/// <summary>
/// What automatic click capture asks Windows for: the mouse (HID usage page 1, usage 2) and
/// nothing else, with RIDEV_INPUTSINK so clicks in other apps arrive; removed with RIDEV_REMOVE.
/// The keyboard (usage 6) is never requested.
/// </summary>
public static class RawMouseRequest
{
    public const ushort UsagePageGenericDesktop = 1;
    public const ushort UsageMouse = 2;
    public const uint RIDEV_REMOVE = 0x00000001;
    public const uint RIDEV_INPUTSINK = 0x00000100;

    public static IReadOnlyList<RawDeviceRequest> Register() =>
        new[] { new RawDeviceRequest(UsagePageGenericDesktop, UsageMouse, RIDEV_INPUTSINK, withWindow: true) };

    public static IReadOnlyList<RawDeviceRequest> Remove() =>
        new[] { new RawDeviceRequest(UsagePageGenericDesktop, UsageMouse, RIDEV_REMOVE, withWindow: false) };

    // RAWMOUSE.usButtonFlags bits.
    public const ushort RI_MOUSE_LEFT_BUTTON_DOWN = 0x0001;
    public const ushort RI_MOUSE_RIGHT_BUTTON_DOWN = 0x0004;

    /// <summary>The click a raw mouse report starts: left or right button down. Everything else
    /// (button up, middle button, wheel, movement) gives <see cref="ClickAction.None"/>.</summary>
    public static ClickAction FromButtonFlags(ushort buttonFlags)
    {
        if ((buttonFlags & RI_MOUSE_LEFT_BUTTON_DOWN) != 0) return ClickAction.Click;
        if ((buttonFlags & RI_MOUSE_RIGHT_BUTTON_DOWN) != 0) return ClickAction.RightClick;
        return ClickAction.None;
    }
}

public enum ClickDecision { Ignore, Capture, MakeDoubleClick }

/// <summary>
/// Turns button presses into steps: the second press of a double-click upgrades the step the
/// first one made, and presses closer together than <see cref="MinInterval"/> are dropped (at
/// most about four steps a second).
/// </summary>
public sealed class ClickThrottle
{
    public const int MinInterval = 250;

    private readonly int _doubleClickTime;
    private readonly SizeI _doubleClickSize;
    private long _lastTime = long.MinValue / 2;
    private PointI _lastPoint;
    private ClickAction _lastAction;
    private bool _lastWasStep;

    /// <param name="doubleClickTime">GetDoubleClickTime, in milliseconds.</param>
    /// <param name="doubleClickSize">SM_CXDOUBLECLK by SM_CYDOUBLECLK, in pixels.</param>
    public ClickThrottle(int doubleClickTime, SizeI doubleClickSize)
    {
        _doubleClickTime = doubleClickTime > 0 ? doubleClickTime : 500;
        _doubleClickSize = new SizeI(Math.Max(1, doubleClickSize.Width), Math.Max(1, doubleClickSize.Height));
    }

    /// <summary>Decides what a press does. <paramref name="timeMs"/> is a monotonic clock.</summary>
    public ClickDecision Next(ClickAction action, PointI at, long timeMs)
    {
        if (action == ClickAction.None) return ClickDecision.Ignore;
        long since = timeMs - _lastTime;
        bool sameSpot = Math.Abs(at.X - _lastPoint.X) * 2 <= _doubleClickSize.Width &&
                        Math.Abs(at.Y - _lastPoint.Y) * 2 <= _doubleClickSize.Height;
        ClickDecision decision;
        if (action == ClickAction.Click && _lastAction == ClickAction.Click && _lastWasStep && since <= _doubleClickTime && sameSpot)
            decision = ClickDecision.MakeDoubleClick;
        else if (since < MinInterval)
            decision = ClickDecision.Ignore;
        else
            decision = ClickDecision.Capture;

        // A third press after a double-click starts over rather than upgrading again.
        _lastWasStep = decision == ClickDecision.Capture;
        if (decision != ClickDecision.Ignore)
        {
            _lastTime = timeMs;
            _lastPoint = at;
            _lastAction = action;
        }
        return decision;
    }
}

/// <summary>One UI Automation element on the way up from the point clicked.</summary>
public readonly struct UiaNode
{
    public UiaNode(string controlType, string name)
    {
        ControlType = controlType ?? "";
        Name = name ?? "";
    }

    /// <summary>The control type's programmatic name, for example "ControlType.Button".</summary>
    public string ControlType { get; }
    public string Name { get; }
}

/// <summary>Picks the control a click was on from the UI Automation ancestry of the point.</summary>
public static class ClickTargetChooser
{
    /// <summary>How many ancestors are considered; deeper names belong to containers, not the control.</summary>
    public const int MaxDepth = 6;

    public static TargetKind KindOf(string controlType)
    {
        string t = controlType ?? "";
        int dot = t.LastIndexOf('.');
        if (dot >= 0) t = t.Substring(dot + 1);
        switch (t)
        {
            case "Button":
            case "SplitButton":
                return TargetKind.Button;
            case "Hyperlink":
                return TargetKind.Link;
            case "Edit":
            case "Document":
            case "Spinner":
                return TargetKind.Field;
            case "CheckBox":
                return TargetKind.CheckBox;
            case "RadioButton":
                return TargetKind.RadioButton;
            case "ComboBox":
            case "List":
                return TargetKind.List;
            case "ListItem":
            case "DataItem":
                return TargetKind.ListItem;
            case "MenuItem":
                return TargetKind.MenuItem;
            case "TabItem":
                return TargetKind.Tab;
            case "TreeItem":
                return TargetKind.TreeItem;
            case "Text":
                return TargetKind.Text;
            default:
                return TargetKind.Unknown;
        }
    }

    /// <summary>
    /// <paramref name="chain"/> starts at the element under the point and walks up. The nearest
    /// control that can be acted on wins (a check box rather than its label text); it borrows the
    /// name of a text element below it when it has none. Otherwise the nearest named element
    /// that is not a window or container gives the name. Returns null when nothing usable is found.
    /// </summary>
    public static (TargetKind Kind, string Name)? Choose(IReadOnlyList<UiaNode> chain)
    {
        if (chain == null || chain.Count == 0) return null;
        string? textBelow = null;
        int depth = Math.Min(chain.Count, MaxDepth);
        for (int i = 0; i < depth; i++)
        {
            var node = chain[i];
            if (IsBoundary(node.ControlType)) break;
            var kind = KindOf(node.ControlType);
            string name = StepText.CleanName(node.Name);
            if (kind != TargetKind.Unknown && kind != TargetKind.Text)
            {
                if (name.Length > 0) return (kind, name);
                if (textBelow != null) return (kind, textBelow);
                continue;
            }
            if (name.Length > 0 && textBelow == null) textBelow = name;
        }
        return textBelow != null ? (TargetKind.Unknown, textBelow) : null;
    }

    private static bool IsBoundary(string controlType)
    {
        string t = controlType ?? "";
        return t.EndsWith("Window", StringComparison.Ordinal) || t.EndsWith("TitleBar", StringComparison.Ordinal) ||
               t.EndsWith("Pane", StringComparison.Ordinal) || t.EndsWith("Group", StringComparison.Ordinal) ||
               t.EndsWith("ToolBar", StringComparison.Ordinal) || t.EndsWith("StatusBar", StringComparison.Ordinal) ||
               t.EndsWith("Table", StringComparison.Ordinal) || t.EndsWith("Tree", StringComparison.Ordinal) ||
               t.EndsWith("Tab", StringComparison.Ordinal) || t.EndsWith("Menu", StringComparison.Ordinal) ||
               t.EndsWith("MenuBar", StringComparison.Ordinal);
    }
}

/// <summary>The words OCR found nearest to a click, when UI Automation gave no name.</summary>
public static class OcrNearest
{
    /// <summary>A whole line is used when it is short enough to be a label.</summary>
    public const int MaxLineLength = 40;

    /// <summary>The line (or, for a long line, the word) nearest to (<paramref name="x"/>,
    /// <paramref name="y"/>) within <paramref name="maxDistance"/> pixels; "" when there is none.</summary>
    public static string Pick(IReadOnlyList<OcrLineBox> lines, double x, double y, double maxDistance)
    {
        if (lines == null) return "";
        OcrLineBox? bestLine = null;
        OcrWordBox? bestWord = null;
        double best = double.MaxValue;
        foreach (var line in lines)
        {
            foreach (var w in line.Words)
            {
                if (StepText.CleanName(w.Text).Length == 0) continue;
                double dx = x < w.X ? w.X - x : x > w.Right ? x - w.Right : 0;
                double dy = y < w.Y ? w.Y - y : y > w.Bottom ? y - w.Bottom : 0;
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d < best)
                {
                    best = d;
                    bestLine = line;
                    bestWord = w;
                }
            }
        }
        if (bestWord == null || best > maxDistance) return "";
        string lineText = StepText.CleanName(LineText(bestLine!));
        return lineText.Length > 0 && lineText.Length <= MaxLineLength ? lineText : StepText.CleanName(bestWord.Text);
    }

    private static string LineText(OcrLineBox line)
    {
        if (!string.IsNullOrWhiteSpace(line.Text)) return line.Text;
        var parts = new List<string>();
        foreach (var w in line.Words) parts.Add(w.Text);
        return string.Join(" ", parts);
    }
}
