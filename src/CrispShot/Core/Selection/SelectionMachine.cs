using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Selection;

public sealed class SelectionOptions
{
    /// <summary>Keep the selection editable (handles, move, nudge) until Enter or double-click.</summary>
    public bool AdjustBeforeCapture { get; set; }
    /// <summary>Highlight and click-select the window under the pointer; off: the monitor.</summary>
    public bool DetectWindows { get; set; } = true;
    /// <summary>Whether E, T, R, S and Tab switch modes.</summary>
    public bool AllowModeSwitch { get; set; } = true;
    /// <summary>The modes that can be switched to. The initial mode is always allowed.</summary>
    public IReadOnlyCollection<OverlayMode> AvailableModes { get; set; } = new[] { OverlayMode.Capture, OverlayMode.Edit };
    public OverlayMode InitialMode { get; set; }
    /// <summary>A press that moves less than this (in physical pixels, either axis) is a click.</summary>
    public int DragThreshold { get; set; } = 4;
    /// <summary>Grab distance for adjust handles, in device-independent pixels (scaled per monitor).</summary>
    public double HandleToleranceDip { get; set; } = 8;
}

/// <summary>
/// The overlay's selection logic as a pure state machine (PLAN 5.2): hover a window, click to take
/// it, drag a rectangle (Space moves it, arrows nudge the cursor), optionally adjust with handles,
/// switch modes with keys. The UI feeds pointer and key events in screen physical pixels and
/// renders from the public state; it never decides anything itself.
/// </summary>
public sealed class SelectionMachine
{
    private readonly IReadOnlyList<RectI> _windows;
    private PointI _anchor;
    private PointI _handleOrigin;
    private RectI _handleStart;
    private int _selectedWindow = -1;

    public SelectionMachine(ScreenLayout layout, IReadOnlyList<RectI>? windowsFrontToBack, SelectionOptions options, PointI cursor)
    {
        Layout = layout ?? throw new ArgumentNullException(nameof(layout));
        Options = options ?? throw new ArgumentNullException(nameof(options));
        _windows = options.DetectWindows && windowsFrontToBack != null ? windowsFrontToBack : new RectI[0];
        Mode = options.InitialMode;
        Cursor = layout.Clamp(cursor);
        Hover = WindowLookup.Find(_windows, layout, Cursor);
    }

    public ScreenLayout Layout { get; }
    public SelectionOptions Options { get; }
    public SelectionPhase Phase { get; private set; } = SelectionPhase.Hover;
    public OverlayMode Mode { get; private set; }
    /// <summary>The pointer position, always on the virtual screen.</summary>
    public PointI Cursor { get; private set; }
    /// <summary>The window or monitor under the pointer.</summary>
    public HoverTarget Hover { get; private set; }
    /// <summary>The selection while dragging or adjusting (empty otherwise).</summary>
    public RectI Selection { get; private set; }
    /// <summary>The handle being dragged in adjust mode.</summary>
    public HandleKind ActiveHandle { get; private set; }
    /// <summary>True while Space is held during a drag (the rectangle moves with the pointer).</summary>
    public bool SpaceHeld { get; private set; }

    public SelectionOutcome Outcome { get; private set; }
    /// <summary>The committed rectangle (inside the virtual screen).</summary>
    public RectI Result { get; private set; }
    /// <summary>The window index when the committed rectangle is exactly that window, else -1.</summary>
    public int ResultWindow { get; private set; } = -1;

    public bool IsDone => Phase == SelectionPhase.Done;

    /// <summary>The bright area: the hovered window before a drag, then the selection.</summary>
    public RectI Highlight => Phase switch
    {
        SelectionPhase.Hover => Hover.Bounds,
        SelectionPhase.Pressed => Hover.Bounds,
        SelectionPhase.Dragging => Selection,
        SelectionPhase.Adjusting => Selection,
        _ => Result,
    };

    /// <summary>The handle tolerance in pixels for the monitor under the pointer.</summary>
    public int HandleTolerance => Layout.MonitorAt(Cursor).Px(Options.HandleToleranceDip);

    /// <summary>The handle under the pointer in adjust mode, for the pointer shape.</summary>
    public HandleKind HandleUnderCursor =>
        Phase == SelectionPhase.Adjusting ? (ActiveHandle != HandleKind.None ? ActiveHandle : SelectionHandles.HitTest(Selection, Cursor, HandleTolerance)) : HandleKind.None;

    public void PointerMove(PointI p)
    {
        if (IsDone) return;
        p = Layout.Clamp(p);
        switch (Phase)
        {
            case SelectionPhase.Hover:
                Hover = WindowLookup.Find(_windows, Layout, p);
                break;
            case SelectionPhase.Pressed:
                if (Math.Abs(p.X - _anchor.X) >= Options.DragThreshold || Math.Abs(p.Y - _anchor.Y) >= Options.DragThreshold)
                {
                    Phase = SelectionPhase.Dragging;
                    Selection = DragRect(_anchor, p);
                }
                else
                {
                    Hover = WindowLookup.Find(_windows, Layout, p);
                }
                break;
            case SelectionPhase.Dragging:
                if (SpaceHeld) MoveAnchorWith(p);
                Selection = DragRect(_anchor, p);
                break;
            case SelectionPhase.Adjusting:
                if (ActiveHandle != HandleKind.None)
                {
                    Selection = SelectionHandles.Apply(_handleStart, ActiveHandle, p - _handleOrigin, Layout.VirtualBounds);
                    if (Selection != _handleStart) _selectedWindow = -1;
                }
                break;
        }
        Cursor = p;
    }

    public void PointerDown(PointI p, PointerButton button)
    {
        if (IsDone) return;
        p = Layout.Clamp(p);
        Cursor = p;
        if (button == PointerButton.Right)
        {
            // Right-click backs out of a selection in progress; with nothing in progress it cancels.
            if (Phase == SelectionPhase.Hover) Finish(SelectionOutcome.Cancel, RectI.Empty, -1);
            else ResetToHover();
            return;
        }
        if (button != PointerButton.Left) return;
        switch (Phase)
        {
            case SelectionPhase.Hover:
                Hover = WindowLookup.Find(_windows, Layout, p);
                _anchor = p;
                Phase = SelectionPhase.Pressed;
                break;
            case SelectionPhase.Adjusting:
                var handle = SelectionHandles.HitTest(Selection, p, HandleTolerance);
                if (handle == HandleKind.None)
                {
                    // Pressing outside starts over: a new drag, or a click on another window.
                    Selection = RectI.Empty;
                    _selectedWindow = -1;
                    Hover = WindowLookup.Find(_windows, Layout, p);
                    _anchor = p;
                    Phase = SelectionPhase.Pressed;
                }
                else
                {
                    ActiveHandle = handle;
                    _handleOrigin = p;
                    _handleStart = Selection;
                }
                break;
        }
    }

    public void PointerUp(PointI p, PointerButton button)
    {
        if (IsDone || button != PointerButton.Left) return;
        PointerMove(p);
        switch (Phase)
        {
            case SelectionPhase.Pressed:
                // A press that did not move far enough is a click on the hovered window or monitor.
                var target = WindowLookup.Find(_windows, Layout, Cursor);
                Hover = target;
                Select(target.Bounds, target.WindowIndex);
                break;
            case SelectionPhase.Dragging:
                Select(Selection, -1);
                break;
            case SelectionPhase.Adjusting:
                ActiveHandle = HandleKind.None;
                break;
        }
    }

    /// <summary>A double-click inside the selection in adjust mode captures it.</summary>
    public void DoubleClick(PointI p)
    {
        if (Phase == SelectionPhase.Adjusting && Selection.Contains(Layout.Clamp(p)))
            Finish(SelectionOutcome.Commit, Selection, _selectedWindow);
    }

    /// <summary>Handles a key press. Returns the new cursor position when the key moved the
    /// pointer (arrow nudge), so the UI can move the real pointer too.</summary>
    public PointI? KeyDown(OverlayKey key, bool shift)
    {
        if (IsDone) return null;
        switch (key)
        {
            case OverlayKey.Escape:
                Finish(SelectionOutcome.Cancel, RectI.Empty, -1);
                return null;
            case OverlayKey.Enter:
                if (Phase == SelectionPhase.Dragging || Phase == SelectionPhase.Adjusting)
                    Finish(SelectionOutcome.Commit, Selection, Phase == SelectionPhase.Adjusting ? _selectedWindow : -1);
                else
                    Finish(SelectionOutcome.Commit, Layout.MonitorAt(Cursor).Bounds, -1);
                return null;
            case OverlayKey.Space:
                if (Phase == SelectionPhase.Dragging) SpaceHeld = true;
                return null;
            case OverlayKey.C:
                Finish(SelectionOutcome.CopyColor, RectI.Empty, -1);
                return null;
            case OverlayKey.H:
                // Copies the colour without ending the selection; the overlay does the copying.
                return null;
            case OverlayKey.Tab:
                if (Options.AllowModeSwitch) Mode = NextMode(shift ? -1 : 1);
                return null;
            case OverlayKey.E:
                return SwitchMode(OverlayMode.Edit);
            case OverlayKey.T:
                return SwitchMode(OverlayMode.Text);
            case OverlayKey.R:
                return SwitchMode(OverlayMode.Record);
            case OverlayKey.S:
                return SwitchMode(OverlayMode.Scroll);
            case OverlayKey.Left:
            case OverlayKey.Right:
            case OverlayKey.Up:
            case OverlayKey.Down:
                return Nudge(key, shift ? 10 : 1);
            default:
                return null;
        }
    }

    public void KeyUp(OverlayKey key)
    {
        if (key == OverlayKey.Space) SpaceHeld = false;
    }

    private PointI? SwitchMode(OverlayMode mode)
    {
        if (!Options.AllowModeSwitch || !IsAvailable(mode)) return null;
        Mode = Mode == mode ? OverlayMode.Capture : mode;
        return null;
    }

    private OverlayMode NextMode(int step)
    {
        var order = HintBar.ModeOrder;
        int start = 0;
        for (int i = 0; i < order.Count; i++)
        {
            if (order[i] == Mode) start = i;
        }
        for (int n = 1; n <= order.Count; n++)
        {
            var candidate = order[((start + step * n) % order.Count + order.Count) % order.Count];
            if (IsAvailable(candidate)) return candidate;
        }
        return Mode;
    }

    private bool IsAvailable(OverlayMode mode)
    {
        if (mode == OverlayMode.Capture || mode == Options.InitialMode) return true;
        foreach (var m in Options.AvailableModes)
        {
            if (m == mode) return true;
        }
        return false;
    }

    private PointI? Nudge(OverlayKey key, int step)
    {
        int dx = key == OverlayKey.Left ? -step : key == OverlayKey.Right ? step : 0;
        int dy = key == OverlayKey.Up ? -step : key == OverlayKey.Down ? step : 0;
        if (Phase == SelectionPhase.Adjusting && ActiveHandle == HandleKind.None)
        {
            var moved = SelectionHandles.Apply(Selection, HandleKind.Move, new PointI(dx, dy), Layout.VirtualBounds);
            if (moved != Selection) _selectedWindow = -1;
            Selection = moved;
            return null;
        }
        var target = Layout.Clamp(Cursor.Offset(dx, dy));
        PointerMove(target);
        return Cursor;
    }

    private void MoveAnchorWith(PointI p)
    {
        // Space-drag moves the whole rectangle: shift the anchor by the pointer's movement, but
        // never so far that the rectangle would leave the screen.
        var delta = p - Cursor;
        var moved = Layout.Clamp(_anchor + delta);
        _anchor = moved;
    }

    private void Select(RectI rect, int windowIndex)
    {
        rect = rect.Intersect(Layout.VirtualBounds);
        if (rect.IsEmpty)
        {
            ResetToHover();
            return;
        }
        if (Options.AdjustBeforeCapture)
        {
            Selection = rect;
            _selectedWindow = windowIndex;
            ActiveHandle = HandleKind.None;
            Phase = SelectionPhase.Adjusting;
        }
        else
        {
            Finish(SelectionOutcome.Commit, rect, windowIndex);
        }
    }

    private void ResetToHover()
    {
        Phase = SelectionPhase.Hover;
        Selection = RectI.Empty;
        ActiveHandle = HandleKind.None;
        SpaceHeld = false;
        _selectedWindow = -1;
        Hover = WindowLookup.Find(_windows, Layout, Cursor);
    }

    private void Finish(SelectionOutcome outcome, RectI rect, int windowIndex)
    {
        if (outcome == SelectionOutcome.Commit)
        {
            rect = rect.Intersect(Layout.VirtualBounds);
            if (rect.IsEmpty) return;
        }
        Outcome = outcome;
        Result = rect;
        ResultWindow = outcome == SelectionOutcome.Commit ? windowIndex : -1;
        ActiveHandle = HandleKind.None;
        Phase = SelectionPhase.Done;
    }

    /// <summary>The rectangle between two pixels, both included (a drag from 10 to 19 is 10 wide).</summary>
    private RectI DragRect(PointI a, PointI b) =>
        RectI.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1)
            .Intersect(Layout.VirtualBounds);
}
