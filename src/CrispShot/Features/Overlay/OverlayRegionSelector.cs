using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Selection;
using CrispShot.Native;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Overlay;

/// <summary>
/// The capture overlay as the app's <see cref="IRegionSelector"/>: enumerate windows, freeze the
/// virtual screen, then show <see cref="OverlayForm"/> modally and turn the outcome into a
/// <see cref="SelectionResult"/>. Freeze first, show second, so the overlay never captures itself.
/// </summary>
internal sealed class OverlayRegionSelector : IRegionSelector, IDisposable
{
    private readonly AppServices _services;
    private readonly OverlayRenderer _renderer = new OverlayRenderer();
    private bool _active;

    public OverlayRegionSelector(AppServices services) => _services = services;

    public bool IsActive => _active;

    /// <summary>Where the time to show the last overlay went (self-test report).</summary>
    internal OverlayTimings? LastTimings { get; private set; }

    public SelectionResult? Select(SelectionRequest request) => Select(request, null);

    /// <summary>The real flow; <paramref name="whenShown"/> lets a self-test drive the visible overlay.</summary>
    internal SelectionResult? Select(SelectionRequest request, Action<OverlayForm>? whenShown)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (_active) throw new InvalidOperationException("A selection is already in progress.");
        _active = true;
        var sw = Stopwatch.StartNew();
        IntPtr previous = User32.GetForegroundWindow();
        try
        {
            var settings = _services.Settings.Capture;
            var layout = new ScreenLayout(Monitors.All().Select(m => new ScreenMonitor(m.Bounds, m.Scale)).ToList());
            IReadOnlyList<WindowInfo> windows = settings.DetectWindows
                // Own windows too: a pinned image or an open editor can be click-selected.
                ? WindowFinder.TopLevelWindows(includeOwnWindows: true)
                : new WindowInfo[0];
            long enumMs = sw.ElapsedMilliseconds;
            var frozen = _services.Capture.CaptureScreen(layout.VirtualBounds);
            long freezeMs = sw.ElapsedMilliseconds - enumMs;

            var options = new SelectionOptions
            {
                AdjustBeforeCapture = settings.AdjustBeforeCapture,
                DetectWindows = settings.DetectWindows,
                AllowModeSwitch = request.AllowModeSwitch,
                AvailableModes = _services.Capture.AvailableModes.Select(ToOverlayMode).ToList(),
                InitialMode = ToOverlayMode(request.Mode),
            };
            var machine = new SelectionMachine(layout, windows.Select(w => w.Bounds).ToList(), options, Monitors.CursorPosition());

            var timings = new OverlayTimings { WindowCount = windows.Count, EnumerateMs = enumMs, FreezeMs = freezeMs };
            long mark = sw.ElapsedMilliseconds;
            using (var surface = new OverlaySurface(frozen, layout.VirtualBounds, fillInBackground: true))
            using (var form = new OverlayForm(machine, surface, _renderer, settings.ShowMagnifier, OverlayColors.FromTheme(), sw))
            {
                // Create the (cloaked, hidden) window while the dim pass runs on the thread pool.
                _ = form.Handle;
                timings.WindowMs = sw.ElapsedMilliseconds - mark;
                mark = sw.ElapsedMilliseconds;
                surface.WaitReady();
                timings.DimWaitMs = sw.ElapsedMilliseconds - mark;
                timings.ReadyMs = sw.ElapsedMilliseconds;
                form.WhenShown = whenShown;
                if (whenShown != null) form.IgnoreRealPointer = true;
                form.Shown += (_, _) =>
                {
                    timings.ShownMs = form.ShownAfterMs;
                    timings.ShownEnterMs = form.ShownEnterMs;
                    timings.PaintedMs = form.PaintedMs;
                    timings.ActivatedMs = form.ActivatedMs;
                    timings.PaintsBeforeShown = form.PaintsBeforeShown;
                    LastTimings = timings;
                    Log.Info("Overlay timings: " + timings + ".");
                };
                form.ShowDialog();
            }
            OverlayNative.Flush();
            return ToResult(machine, frozen, windows);
        }
        finally
        {
            _active = false;
            RestoreForeground(previous);
        }
    }

    /// <summary>
    /// Runs the overlay's code paths once without showing anything, so the first real use does
    /// not pay for JIT compilation, font creation or GDI+ start-up.
    /// </summary>
    public void WarmUp()
    {
        if (_active) return;
        var sw = Stopwatch.StartNew();
        var bounds = new RectI(-32000, -32000, 64, 48);
        var layout = new ScreenLayout(new[] { new ScreenMonitor(bounds, 1.0) });
        var frozen = new PixelBuffer(bounds.Width, bounds.Height);
        frozen.Fill(0xFF808080);
        var machine = new SelectionMachine(layout, new[] { new RectI(bounds.X + 4, bounds.Y + 4, 20, 20) },
            new SelectionOptions { AvailableModes = new[] { OverlayMode.Capture, OverlayMode.Edit } }, bounds.Center);
        machine.PointerMove(bounds.Center.Offset(3, 3));
        using (var surface = new OverlaySurface(frozen, bounds))
        {
            var state = OverlayState.From(machine, true, OverlayColors.FromTheme());
            _renderer.RenderToBuffer(state, surface);
            using var form = new OverlayForm(machine, surface, _renderer, true, state.Colors, sw);
            // Creating the handle runs the window setup without ever showing the form.
            _ = form.Handle;
        }
        WindowFinder.TopLevelWindows(includeOwnWindows: true);
        Log.Info("Overlay warmed up in " + sw.ElapsedMilliseconds + " ms.");
    }

    public void Dispose() => _renderer.Dispose();

    internal OverlayRenderer Renderer => _renderer;

    private SelectionResult? ToResult(SelectionMachine machine, PixelBuffer frozen, IReadOnlyList<WindowInfo> windows)
    {
        var bounds = machine.Layout.VirtualBounds;
        switch (machine.Outcome)
        {
            case SelectionOutcome.Commit:
                var window = machine.ResultWindow >= 0 && machine.ResultWindow < windows.Count ? windows[machine.ResultWindow] : null;
                Log.Info("Selected " + machine.Result.Width + "x" + machine.Result.Height + (window != null ? " (a window)" : "") +
                         " in mode " + machine.Mode + ".");
                return new SelectionResult(machine.Result, ToSelectionMode(machine.Mode), frozen, bounds, window);
            case SelectionOutcome.CopyColor:
                var p = machine.Cursor;
                string hex = OverlayText.Color(frozen.GetPixel(p.X - bounds.X, p.Y - bounds.Y));
                _services.Guard("Copying the colour", () =>
                {
                    ClipboardService.SetText(hex);
                    _services.Toasts.ShowMessage("Colour copied", hex + " is on the clipboard.", ToastKind.Success);
                });
                return null;
            default:
                return null;
        }
    }

    private static void RestoreForeground(IntPtr previous)
    {
        if (previous == IntPtr.Zero || !User32.IsWindow(previous)) return;
        // Recording and scrolling capture need the target app active again.
        if (!User32.SetForegroundWindow(previous)) Log.Info("Could not give the foreground back after the overlay.");
    }

    internal static OverlayMode ToOverlayMode(SelectionMode mode) => mode switch
    {
        SelectionMode.CaptureAndEdit => OverlayMode.Edit,
        SelectionMode.Ocr => OverlayMode.Text,
        SelectionMode.Record => OverlayMode.Record,
        SelectionMode.Scroll => OverlayMode.Scroll,
        _ => OverlayMode.Capture,
    };

    internal static SelectionMode ToSelectionMode(OverlayMode mode) => mode switch
    {
        OverlayMode.Edit => SelectionMode.CaptureAndEdit,
        OverlayMode.Text => SelectionMode.Ocr,
        OverlayMode.Record => SelectionMode.Record,
        OverlayMode.Scroll => SelectionMode.Scroll,
        _ => SelectionMode.Capture,
    };
}

/// <summary>The steps between the trigger and a visible overlay, in milliseconds.</summary>
internal sealed class OverlayTimings
{
    public int WindowCount { get; set; }
    public long EnumerateMs { get; set; }
    public long FreezeMs { get; set; }
    /// <summary>Creating the overlay window, overlapped with the dim pass.</summary>
    public long WindowMs { get; set; }
    /// <summary>Waiting for the dim pass after the window was created.</summary>
    public long DimWaitMs { get; set; }
    public long ReadyMs { get; set; }
    public long ShownMs { get; set; }
    public long ShownEnterMs { get; set; }
    public long PaintedMs { get; set; }
    public long ActivatedMs { get; set; }
    public int PaintsBeforeShown { get; set; }

    public override string ToString() =>
        "enumerate " + WindowCount + " windows " + EnumerateMs + " ms, freeze " + FreezeMs + " ms, create window " + WindowMs +
        " ms (dim pass alongside), wait for dim pass " + DimWaitMs + " ms, first paint and show " + (ShownMs - ReadyMs) +
        " ms [ShowDialog until Shown " + (ShownEnterMs - ReadyMs) + " ms with " + PaintsBeforeShown + " full paints, first paint " +
        (PaintedMs - ShownEnterMs) + " ms, uncloak " + (ShownMs - PaintedMs) + " ms; activation afterwards " + (ActivatedMs - ShownMs) +
        " ms], total " + ShownMs + " ms";
}
