using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CrispShot.Core.Geometry;
using CrispShot.Core.Selection;
using CrispShot.Native;
using CrispShot.Platform;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace CrispShot.Features.Overlay;

/// <summary>
/// The borderless, top-most form covering the whole virtual screen while the user selects
/// (PLAN 5.2). It only translates mouse and keys into <see cref="SelectionMachine"/> calls and
/// repaints what changed; all decisions are in the machine and all drawing in
/// <see cref="OverlayRenderer"/>. Shown with ShowDialog so it has its own message loop.
/// </summary>
internal sealed class OverlayForm : WinForms.Form
{
    private readonly OverlaySurface _surface;
    private readonly OverlayRenderer _renderer;
    private readonly OverlayColors _colors;
    private readonly bool _magnifier;
    private readonly Stopwatch _sinceTrigger;
    private readonly RectI _bounds;
    private OverlayFrame? _frame;
    private OverlayState? _state;
    private bool _cloaked;
    private int _paints;
    // The colour was copied at this point (H); the readout says so until the pointer moves or the timer ends.
    private PointI? _copiedAt;
    private WinForms.Timer? _copiedTimer;

    /// <summary>How long the readout shows "Copied #RRGGBB".</summary>
    internal static readonly TimeSpan CopiedFeedback = TimeSpan.FromMilliseconds(1200);

    public OverlayForm(SelectionMachine machine, OverlaySurface surface, OverlayRenderer renderer, bool magnifier, OverlayColors colors, Stopwatch sinceTrigger)
    {
        Machine = machine;
        _surface = surface;
        _renderer = renderer;
        _magnifier = magnifier;
        _colors = colors;
        _sinceTrigger = sinceTrigger;
        _bounds = surface.Bounds;

        SetStyle(WinForms.ControlStyles.AllPaintingInWmPaint | WinForms.ControlStyles.UserPaint |
                 WinForms.ControlStyles.OptimizedDoubleBuffer | WinForms.ControlStyles.Opaque, true);
        SetStyle(WinForms.ControlStyles.ResizeRedraw, false);
        AutoScaleMode = WinForms.AutoScaleMode.None;
        FormBorderStyle = WinForms.FormBorderStyle.None;
        StartPosition = WinForms.FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        MinimizeBox = false;
        MaximizeBox = false;
        ControlBox = false;
        Text = AppInfo.Name;
        BackColor = Drawing.Color.Black;
        Cursor = WinForms.Cursors.Cross;
        Location = new Drawing.Point(_bounds.X, _bounds.Y);
        Size = new Drawing.Size(_bounds.Width, _bounds.Height);
    }

    public SelectionMachine Machine { get; }

    /// <summary>Called once the overlay is visible and painted (self-tests drive it from here).</summary>
    public Action<OverlayForm>? WhenShown { get; set; }

    /// <summary>When set, real mouse messages are ignored, so a self-test that drives the
    /// handlers is not disturbed by the pointer resting on the overlay.</summary>
    public bool IgnoreRealPointer { get; set; }

    /// <summary>Milliseconds from the trigger to the first complete paint.</summary>
    public long ShownAfterMs { get; private set; } = -1;

    public OverlayState? CurrentState => _state;
    public OverlayFrame? CurrentFrame => _frame;

    protected override WinForms.CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // Tool window: no taskbar button and not in Alt+Tab, even for a moment.
            cp.ExStyle |= NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_TOPMOST;
            return cp;
        }
    }

    // ---- The handlers the mouse and keyboard call; self-tests call the same methods. ----

    internal void HandlePointerMove(PointI screen) => Apply(() => Machine.PointerMove(screen));

    internal void HandlePointerDown(PointI screen, PointerButton button) => Apply(() => Machine.PointerDown(screen, button));

    internal void HandlePointerUp(PointI screen, PointerButton button) => Apply(() => Machine.PointerUp(screen, button));

    internal void HandleDoubleClick(PointI screen) => Apply(() => Machine.DoubleClick(screen));

    internal void HandleKeyDown(OverlayKey key, bool shift)
    {
        if (key == OverlayKey.H)
        {
            CopyColor();
            return;
        }
        PointI? moved = null;
        Apply(() => moved = Machine.KeyDown(key, shift));
        if (moved.HasValue && !IgnoreRealPointer && !Machine.IsDone)
            WinForms.Cursor.Position = new Drawing.Point(moved.Value.X, moved.Value.Y);
    }

    internal void HandleKeyUp(OverlayKey key) => Apply(() => Machine.KeyUp(key));

    private void Apply(Action change)
    {
        if (Machine.IsDone) return;
        change();
        if (Machine.IsDone)
        {
            DialogResult = WinForms.DialogResult.OK;
            // Hide right away (natively, without touching the modal state) so nothing of the
            // overlay lingers on screen while the dialog loop unwinds.
            if (IsHandleCreated) User32.ShowWindow(Handle, NativeConstants.SW_HIDE);
            return;
        }
        UpdateView();
    }

    /// <summary>Copies "#RRGGBB" of the pixel under the pointer as text and keeps the overlay
    /// open; the magnifier's readout shows "Copied #RRGGBB" for a moment.</summary>
    private void CopyColor()
    {
        if (Machine.IsDone) return;
        var cursor = Machine.Cursor;
        uint? argb = _surface.PixelAt(cursor);
        if (!argb.HasValue) return;
        try
        {
            ClipboardService.SetText(OverlayText.Color(argb.Value));
        }
        catch (Exception ex)
        {
            Log.Warn("Could not copy the colour to the clipboard.", ex);
            return;
        }
        _copiedAt = cursor;
        if (_copiedTimer == null)
        {
            _copiedTimer = new WinForms.Timer { Interval = (int)CopiedFeedback.TotalMilliseconds };
            _copiedTimer.Tick += (_, _) =>
            {
                _copiedTimer.Stop();
                _copiedAt = null;
                if (!Machine.IsDone) UpdateView();
            };
        }
        _copiedTimer.Stop();
        _copiedTimer.Start();
        UpdateView();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _copiedTimer?.Dispose();
        base.Dispose(disposing);
    }

    private void UpdateView()
    {
        // The copied message belongs to the pixel that was copied: moving the pointer ends it.
        if (_copiedAt.HasValue && _copiedAt.Value != Machine.Cursor) _copiedAt = null;
        var state = OverlayState.From(Machine, _magnifier, _colors, colorCopied: _copiedAt.HasValue);
        var frame = _renderer.Compute(state, _surface);
        var dirty = OverlayRenderer.Dirty(_frame, frame, _bounds);
        _state = state;
        _frame = frame;
        UpdateCursorShape();
        if (!IsHandleCreated) return;
        // Repaint each area on its own: two small areas far apart (magnifier and hint bar) would
        // otherwise become one huge bounding box.
        foreach (var r in dirty)
        {
            Invalidate(new Drawing.Rectangle(r.X - _bounds.X, r.Y - _bounds.Y, r.Width, r.Height), false);
            if (dirty.Count > 1) Update();
        }
    }

    private void UpdateCursorShape()
    {
        var shape = Machine.HandleUnderCursor switch
        {
            HandleKind.Move => WinForms.Cursors.SizeAll,
            HandleKind.TopLeft or HandleKind.BottomRight => WinForms.Cursors.SizeNWSE,
            HandleKind.TopRight or HandleKind.BottomLeft => WinForms.Cursors.SizeNESW,
            HandleKind.Left or HandleKind.Right => WinForms.Cursors.SizeWE,
            HandleKind.Top or HandleKind.Bottom => WinForms.Cursors.SizeNS,
            _ => WinForms.Cursors.Cross,
        };
        if (Cursor != shape) Cursor = shape;
    }

    // ---- Window setup ----

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Cloaked until the first frame is painted, so the window never shows unpainted content.
        _cloaked = OverlayNative.SetCloak(Handle, true);
        OverlayNative.DisableTransitions(Handle);
        PlaceOnVirtualScreen();
    }

    protected override void OnShown(EventArgs e)
    {
        ShownEnterMs = _sinceTrigger.ElapsedMilliseconds;
        PaintsBeforeShown = _paints;
        try
        {
            var actual = WindowFinder.GetBounds(Handle);
            if (actual != _bounds)
            {
                Log.Warn("Overlay bounds were " + actual + " instead of " + _bounds + "; placing again.");
                PlaceOnVirtualScreen();
            }
            if (_state == null) UpdateView();
            if (_cloaked) PaintDirect();
            else Refresh();
            PaintedMs = _sinceTrigger.ElapsedMilliseconds;
        }
        finally
        {
            if (_cloaked && !OverlayNative.SetCloak(Handle, false)) Log.Warn("Could not uncloak the overlay.");
            _cloaked = false;
        }
        ShownAfterMs = _sinceTrigger.ElapsedMilliseconds;
        Activate();
        if (!User32.SetForegroundWindow(Handle)) Log.Info("The overlay could not take the foreground; keys may not reach it.");
        ActivatedMs = _sinceTrigger.ElapsedMilliseconds;
        // Raise Shown only now, so handlers see the measured time.
        base.OnShown(e);
        WhenShown?.Invoke(this);
    }

    // While the window is cloaked nobody can see a half-drawn frame, so the first full paint goes
    // straight to the window instead of through a screen-sized back buffer (one full-screen blit
    // and allocation fewer); the pending update region is then validated so it is not painted twice.
    private void PaintDirect()
    {
        try
        {
            using (var g = CreateGraphics())
                _renderer.Render(g, _state!, _frame!, _surface, _bounds, _bounds.Location);
            Validate();
            _paints++;
        }
        catch (Exception ex)
        {
            Log.Error("Painting the overlay failed; repainting normally.", ex);
            Refresh();
        }
    }

    /// <summary>Milestones of the show, in ms since the trigger (self-test breakdown).</summary>
    public long ShownEnterMs { get; private set; } = -1;
    public long PaintedMs { get; private set; } = -1;
    public long ActivatedMs { get; private set; } = -1;
    /// <summary>Full paints that happened before Shown (expected 0: Shown is posted ahead of WM_PAINT).</summary>
    public int PaintsBeforeShown { get; private set; }

    private void PlaceOnVirtualScreen()
    {
        if (!User32.SetWindowPos(Handle, NativeConstants.HWND_TOPMOST, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height,
                NativeConstants.SWP_NOACTIVATE))
            Log.Warn("SetWindowPos for the overlay failed, error " + Marshal.GetLastWin32Error() + ".");
    }

    protected override void WndProc(ref WinForms.Message m)
    {
        switch (m.Msg)
        {
            case OverlayNative.WM_GETMINMAXINFO:
                base.WndProc(ref m);
                // Windows clamps a window to the size of one monitor unless told otherwise.
                var info = Marshal.PtrToStructure<OverlayNative.MINMAXINFO>(m.LParam);
                info.ptMaxSize = new POINT(_bounds.Width, _bounds.Height);
                info.ptMaxPosition = new POINT(_bounds.X, _bounds.Y);
                info.ptMaxTrackSize = new POINT(Math.Max(info.ptMaxTrackSize.X, _bounds.Width), Math.Max(info.ptMaxTrackSize.Y, _bounds.Height));
                Marshal.StructureToPtr(info, m.LParam, false);
                m.Result = IntPtr.Zero;
                return;
            case OverlayNative.WM_DPICHANGED:
                // The overlay spans monitors with different DPIs and works in physical pixels:
                // never let anything rescale or move it.
                m.Result = IntPtr.Zero;
                return;
        }
        base.WndProc(ref m);
    }

    // ---- Painting ----

    protected override void OnPaintBackground(WinForms.PaintEventArgs e)
    {
        // Everything is painted in OnPaint; erasing first would flicker.
    }

    protected override void OnPaint(WinForms.PaintEventArgs e)
    {
        if (_state == null || _frame == null) UpdateView();
        var c = e.ClipRectangle;
        var clip = new RectI(c.X + _bounds.X, c.Y + _bounds.Y, c.Width, c.Height);
        if (clip == _bounds) _paints++;
        try
        {
            _renderer.Render(e.Graphics, _state!, _frame!, _surface, clip, _bounds.Location);
        }
        catch (Exception ex)
        {
            // A paint error must never leave a modal, invisible overlay behind.
            Log.Error("Painting the overlay failed.", ex);
        }
    }

    // ---- Input ----

    private PointI ToScreen(Drawing.Point client) => new PointI(client.X + _bounds.X, client.Y + _bounds.Y);

    private static PointerButton? ToButton(WinForms.MouseButtons b) => b switch
    {
        WinForms.MouseButtons.Left => PointerButton.Left,
        WinForms.MouseButtons.Right => PointerButton.Right,
        WinForms.MouseButtons.Middle => PointerButton.Middle,
        _ => null,
    };

    protected override void OnMouseMove(WinForms.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IgnoreRealPointer) HandlePointerMove(ToScreen(e.Location));
    }

    protected override void OnMouseDown(WinForms.MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var b = ToButton(e.Button);
        if (!IgnoreRealPointer && b.HasValue) HandlePointerDown(ToScreen(e.Location), b.Value);
    }

    protected override void OnMouseUp(WinForms.MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var b = ToButton(e.Button);
        if (!IgnoreRealPointer && b.HasValue) HandlePointerUp(ToScreen(e.Location), b.Value);
    }

    protected override void OnMouseDoubleClick(WinForms.MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (!IgnoreRealPointer && e.Button == WinForms.MouseButtons.Left) HandleDoubleClick(ToScreen(e.Location));
    }

    // Keys are taken in ProcessCmdKey: Tab and the arrows would otherwise be eaten as dialog
    // navigation keys before KeyDown is raised.
    protected override bool ProcessCmdKey(ref WinForms.Message msg, WinForms.Keys keyData)
    {
        var key = ToKey(keyData & WinForms.Keys.KeyCode);
        if (key == null) return base.ProcessCmdKey(ref msg, keyData);
        HandleKeyDown(key.Value, (keyData & WinForms.Keys.Shift) != 0);
        return true;
    }

    protected override void OnKeyUp(WinForms.KeyEventArgs e)
    {
        base.OnKeyUp(e);
        var key = ToKey(e.KeyCode);
        if (key.HasValue) HandleKeyUp(key.Value);
    }

    private static OverlayKey? ToKey(WinForms.Keys code) => code switch
    {
        WinForms.Keys.Escape => OverlayKey.Escape,
        WinForms.Keys.Enter => OverlayKey.Enter,
        WinForms.Keys.Space => OverlayKey.Space,
        WinForms.Keys.Tab => OverlayKey.Tab,
        WinForms.Keys.Left => OverlayKey.Left,
        WinForms.Keys.Right => OverlayKey.Right,
        WinForms.Keys.Up => OverlayKey.Up,
        WinForms.Keys.Down => OverlayKey.Down,
        WinForms.Keys.C => OverlayKey.C,
        WinForms.Keys.E => OverlayKey.E,
        WinForms.Keys.T => OverlayKey.T,
        WinForms.Keys.R => OverlayKey.R,
        WinForms.Keys.S => OverlayKey.S,
        WinForms.Keys.H => OverlayKey.H,
        _ => null,
    };
}
