using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Selection;
using Xunit;

namespace CrispShot.Tests.Selection;

public class SelectionMachineTests
{
    // Left monitor at negative coordinates (100%), primary at 0,0 (150%).
    internal static ScreenLayout TwoMonitors() => new ScreenLayout(new[]
    {
        new ScreenMonitor(new RectI(0, 0, 2560, 1440), 1.5),
        new ScreenMonitor(new RectI(-1920, 200, 1920, 1080), 1.0),
    });

    private static readonly RectI Front = new RectI(100, 100, 400, 300);
    private static readonly RectI Back = new RectI(50, 50, 1000, 800);
    private static readonly RectI Spanning = new RectI(-500, 300, 1000, 400);

    private static SelectionMachine Create(bool adjust = false, bool detect = true, PointI? cursor = null, bool allowSwitch = true,
        OverlayMode initial = OverlayMode.Capture, params OverlayMode[] available)
    {
        var options = new SelectionOptions
        {
            AdjustBeforeCapture = adjust,
            DetectWindows = detect,
            AllowModeSwitch = allowSwitch,
            InitialMode = initial,
            AvailableModes = available.Length > 0 ? available : new[] { OverlayMode.Capture, OverlayMode.Edit },
        };
        return new SelectionMachine(TwoMonitors(), new[] { Front, Back, Spanning }, options, cursor ?? new PointI(1500, 1000));
    }

    [Fact]
    public void HoverHighlightsTheFrontmostWindowUnderThePointer()
    {
        var m = Create();
        m.PointerMove(new PointI(150, 150));
        Assert.Equal(SelectionPhase.Hover, m.Phase);
        Assert.Equal(0, m.Hover.WindowIndex);
        Assert.Equal(Front, m.Highlight);

        m.PointerMove(new PointI(900, 700));
        Assert.Equal(1, m.Hover.WindowIndex);
        Assert.Equal(Back, m.Highlight);
    }

    [Fact]
    public void HoverFallsBackToTheMonitorAndClipsWindowsToTheScreen()
    {
        var m = Create();
        m.PointerMove(new PointI(2000, 1300));
        Assert.False(m.Hover.IsWindow);
        Assert.Equal(new RectI(0, 0, 2560, 1440), m.Highlight);

        m.PointerMove(new PointI(-1000, 1200));
        Assert.Equal(new RectI(-1920, 200, 1920, 1080), m.Highlight);

        // A window hanging off the top-left of the virtual screen is clipped to it.
        var layout = TwoMonitors();
        var hit = WindowLookup.Find(new[] { new RectI(-2000, 100, 500, 500) }, layout, new PointI(-1900, 300));
        Assert.Equal(RectI.FromLTRB(-1920, 100, -1500, 600), hit.Bounds);
    }

    [Fact]
    public void WithoutWindowDetectionTheMonitorIsHighlighted()
    {
        var m = Create(detect: false);
        m.PointerMove(new PointI(150, 150));
        Assert.False(m.Hover.IsWindow);
        Assert.Equal(new RectI(0, 0, 2560, 1440), m.Highlight);
    }

    [Fact]
    public void ClickCommitsTheHoveredWindow()
    {
        var m = Create();
        m.PointerMove(new PointI(150, 150));
        m.PointerDown(new PointI(150, 150), PointerButton.Left);
        m.PointerMove(new PointI(152, 153)); // under the 4 px threshold
        Assert.Equal(SelectionPhase.Pressed, m.Phase);
        m.PointerUp(new PointI(152, 153), PointerButton.Left);
        Assert.Equal(SelectionOutcome.Commit, m.Outcome);
        Assert.Equal(Front, m.Result);
        Assert.Equal(0, m.ResultWindow);
    }

    [Fact]
    public void DragSelectsAnInclusiveRectangleInAnyDirection()
    {
        var m = Create();
        m.PointerDown(new PointI(300, 400), PointerButton.Left);
        m.PointerMove(new PointI(303, 400));
        Assert.Equal(SelectionPhase.Pressed, m.Phase);
        m.PointerMove(new PointI(304, 400));
        Assert.Equal(SelectionPhase.Dragging, m.Phase);
        m.PointerMove(new PointI(200, 300));
        Assert.Equal(RectI.FromLTRB(200, 300, 301, 401), m.Selection);
        m.PointerUp(new PointI(200, 300), PointerButton.Left);
        Assert.Equal(SelectionOutcome.Commit, m.Outcome);
        Assert.Equal(new RectI(200, 300, 101, 101), m.Result);
        Assert.Equal(-1, m.ResultWindow);
    }

    [Fact]
    public void DragAcrossMonitorsAndOffScreenIsClampedToTheVirtualScreen()
    {
        var m = Create(cursor: new PointI(-100, 500));
        m.PointerDown(new PointI(-100, 500), PointerButton.Left);
        m.PointerMove(new PointI(-5000, -5000));
        Assert.Equal(new PointI(-1920, 0), m.Cursor);
        Assert.Equal(RectI.FromLTRB(-1920, 0, -99, 501), m.Selection);
    }

    [Fact]
    public void SpaceMovesTheRectangleWhileDragging()
    {
        var m = Create();
        m.PointerDown(new PointI(100, 100), PointerButton.Left);
        m.PointerMove(new PointI(200, 200));
        m.KeyDown(OverlayKey.Space, false);
        m.PointerMove(new PointI(250, 230));
        Assert.Equal(new RectI(150, 130, 101, 101), m.Selection);
        m.KeyUp(OverlayKey.Space);
        m.PointerMove(new PointI(300, 230));
        Assert.Equal(new RectI(150, 130, 151, 101), m.Selection);
    }

    [Fact]
    public void ArrowsNudgeTheCursorWhileDragging()
    {
        var m = Create();
        m.PointerDown(new PointI(100, 100), PointerButton.Left);
        m.PointerMove(new PointI(200, 200));
        Assert.Equal(new PointI(201, 200), m.KeyDown(OverlayKey.Right, false));
        Assert.Equal(new PointI(201, 210), m.KeyDown(OverlayKey.Down, true));
        Assert.Equal(RectI.FromLTRB(100, 100, 202, 211), m.Selection);
    }

    [Fact]
    public void RightClickDuringADragOnlyResetsIt()
    {
        var m = Create();
        m.PointerDown(new PointI(100, 100), PointerButton.Left);
        m.PointerMove(new PointI(200, 200));
        m.PointerDown(new PointI(200, 200), PointerButton.Right);
        Assert.Equal(SelectionPhase.Hover, m.Phase);
        Assert.Equal(SelectionOutcome.None, m.Outcome);
        m.PointerDown(new PointI(200, 200), PointerButton.Right);
        Assert.Equal(SelectionOutcome.Cancel, m.Outcome);
    }

    [Fact]
    public void EscapeCancelsAndEnterWithoutSelectionTakesTheMonitorUnderTheCursor()
    {
        var m = Create();
        m.KeyDown(OverlayKey.Escape, false);
        Assert.Equal(SelectionOutcome.Cancel, m.Outcome);
        Assert.True(m.IsDone);

        m = Create(cursor: new PointI(-50, 900));
        m.KeyDown(OverlayKey.Enter, false);
        Assert.Equal(SelectionOutcome.Commit, m.Outcome);
        Assert.Equal(new RectI(-1920, 200, 1920, 1080), m.Result);
    }

    [Fact]
    public void CCopiesTheColour()
    {
        var m = Create();
        m.KeyDown(OverlayKey.C, false);
        Assert.Equal(SelectionOutcome.CopyColor, m.Outcome);
    }

    [Fact]
    public void HKeepsTheSelectionGoing()
    {
        var m = Create();
        m.KeyDown(OverlayKey.H, false);
        Assert.False(m.IsDone);
        Assert.Equal(SelectionOutcome.None, m.Outcome);
    }

    [Fact]
    public void AdjustModeKeepsTheSelectionEditableUntilEnter()
    {
        var m = Create(adjust: true);
        m.PointerDown(new PointI(1000, 1000), PointerButton.Left);
        m.PointerMove(new PointI(1199, 1099));
        m.PointerUp(new PointI(1199, 1099), PointerButton.Left);
        Assert.Equal(SelectionPhase.Adjusting, m.Phase);
        var sel = new RectI(1000, 1000, 200, 100);
        Assert.Equal(sel, m.Selection);

        // Resize from the bottom-right corner.
        m.PointerMove(new PointI(1200, 1100));
        Assert.Equal(HandleKind.BottomRight, m.HandleUnderCursor);
        m.PointerDown(new PointI(1200, 1100), PointerButton.Left);
        m.PointerMove(new PointI(1250, 1150));
        m.PointerUp(new PointI(1250, 1150), PointerButton.Left);
        Assert.Equal(new RectI(1000, 1000, 250, 150), m.Selection);

        // Move from the inside.
        m.PointerDown(new PointI(1100, 1050), PointerButton.Left);
        m.PointerMove(new PointI(1110, 1040));
        m.PointerUp(new PointI(1110, 1040), PointerButton.Left);
        Assert.Equal(new RectI(1010, 990, 250, 150), m.Selection);

        // Arrows move the selection; Shift moves 10 px.
        Assert.Null(m.KeyDown(OverlayKey.Left, true));
        Assert.Equal(new RectI(1000, 990, 250, 150), m.Selection);

        m.KeyDown(OverlayKey.Enter, false);
        Assert.Equal(SelectionOutcome.Commit, m.Outcome);
        Assert.Equal(new RectI(1000, 990, 250, 150), m.Result);
    }

    [Fact]
    public void AdjustModeClickOnWindowKeepsTheWindowUntilItIsChanged()
    {
        var m = Create(adjust: true);
        m.PointerDown(new PointI(150, 150), PointerButton.Left);
        m.PointerUp(new PointI(150, 150), PointerButton.Left);
        Assert.Equal(SelectionPhase.Adjusting, m.Phase);
        Assert.Equal(Front, m.Selection);
        m.DoubleClick(new PointI(150, 150));
        Assert.Equal(SelectionOutcome.Commit, m.Outcome);
        Assert.Equal(0, m.ResultWindow);

        m = Create(adjust: true);
        m.PointerDown(new PointI(150, 150), PointerButton.Left);
        m.PointerUp(new PointI(150, 150), PointerButton.Left);
        m.KeyDown(OverlayKey.Right, false);
        m.KeyDown(OverlayKey.Enter, false);
        Assert.Equal(-1, m.ResultWindow);
        Assert.Equal(Front.Offset(1, 0), m.Result);
    }

    [Fact]
    public void AdjustModePressOutsideStartsANewSelection()
    {
        var m = Create(adjust: true);
        m.PointerDown(new PointI(1000, 1000), PointerButton.Left);
        m.PointerMove(new PointI(1100, 1100));
        m.PointerUp(new PointI(1100, 1100), PointerButton.Left);
        m.PointerDown(new PointI(2000, 300), PointerButton.Left);
        Assert.Equal(SelectionPhase.Pressed, m.Phase);
        m.PointerMove(new PointI(2100, 400));
        Assert.Equal(SelectionPhase.Dragging, m.Phase);
        Assert.Equal(new RectI(2000, 300, 101, 101), m.Selection);
    }

    [Fact]
    public void ModeKeysToggleAndTabCyclesOnlyAvailableModes()
    {
        var m = Create(available: new[] { OverlayMode.Capture, OverlayMode.Edit, OverlayMode.Record });
        m.KeyDown(OverlayKey.T, false); // not available
        Assert.Equal(OverlayMode.Capture, m.Mode);
        m.KeyDown(OverlayKey.R, false);
        Assert.Equal(OverlayMode.Record, m.Mode);
        m.KeyDown(OverlayKey.R, false);
        Assert.Equal(OverlayMode.Capture, m.Mode);
        m.KeyDown(OverlayKey.Tab, false);
        Assert.Equal(OverlayMode.Edit, m.Mode);
        m.KeyDown(OverlayKey.Tab, false);
        Assert.Equal(OverlayMode.Record, m.Mode);
        m.KeyDown(OverlayKey.Tab, false);
        Assert.Equal(OverlayMode.Capture, m.Mode);
        m.KeyDown(OverlayKey.Tab, true);
        Assert.Equal(OverlayMode.Record, m.Mode);
    }

    [Fact]
    public void ModeKeysAreIgnoredWhenSwitchingIsNotAllowed()
    {
        var m = Create(allowSwitch: false, initial: OverlayMode.Record, available: new[] { OverlayMode.Record, OverlayMode.Edit });
        m.KeyDown(OverlayKey.E, false);
        m.KeyDown(OverlayKey.Tab, false);
        Assert.Equal(OverlayMode.Record, m.Mode);
        var hints = HintBar.Build(new[] { OverlayMode.Record }, m.Mode, false, m.Phase);
        Assert.Equal(new[] { "Record", "Cancel" }, hints.Select(h => h.Label).ToArray());
        Assert.True(hints[0].IsActive);
    }

    [Fact]
    public void EventsAfterDoneAreIgnored()
    {
        var m = Create();
        m.KeyDown(OverlayKey.Escape, false);
        m.PointerDown(new PointI(10, 10), PointerButton.Left);
        m.KeyDown(OverlayKey.Enter, false);
        Assert.Equal(SelectionOutcome.Cancel, m.Outcome);
    }
}
