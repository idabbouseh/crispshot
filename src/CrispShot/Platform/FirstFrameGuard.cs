using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Native;

namespace CrispShot.Platform;

/// <summary>
/// Makes sure a WPF window's first frame reaches the screen.
/// <para>
/// Measured on Windows Server 2025 with software rendering (self-test Foundation.WindowFirstFrame):
/// a window first shown within a few hundred ms of another window closing sometimes gets a render
/// target that never reaches the screen. WPF still raises ContentRendered, but the window stays a
/// uniform block of white (or of its bare DWM backdrop) until something forces a fresh present.
/// RedrawWindow repaired every case measured; a 1 px resize also does, but not on SizeToContent
/// windows and it is visible, so it is the last resort.
/// </para>
/// <para>
/// Detection never compares content pixel by pixel (image content would trip it). A window counts
/// as unpainted only when its visible part on screen is a flat block while WPF's rendering of it is
/// not flat, or is flat in a clearly different colour. Windows excluded from capture cannot be read
/// back, and windows too small for the grid (thin frame edges) cannot be judged, so both get the
/// harmless RedrawWindow at both look times without a check. Attached automatically to every
/// FluentWindow, every window passed to ThemeManager.ApplyWindowChrome and every window placed or
/// configured through WindowUtil.
/// </para>
/// </summary>
public static class FirstFrameGuard
{
    private const int Grid = 14;
    private const int Supersample = 4;
    // Below this client width or height the inner grid cells are too small to judge.
    private const int MinJudgedSize = Grid * 3;
    // Looks are timed from the moment the window became visible: the first when a normal window has
    // presented (measured 17 to 61 ms after Show), a re-look one frame later before acting, and a late
    // look in case the first was too early to judge.
    private const int FirstLookMs = 60;
    private const int ReLookMs = 25;
    private const int AfterRecoveryMs = 30;
    private const int LateLookMs = 200;
    private static readonly ConditionalWeakTable<Window, State> States = new ConditionalWeakTable<Window, State>();

    /// <summary>Counts for the self-test report.</summary>
    internal static readonly GuardStats Stats = new GuardStats();

    /// <summary>Checks this window after it is shown (idempotent; safe before or after Show).</summary>
    public static void Attach(Window window)
    {
        if (window == null) return;
        if (States.TryGetValue(window, out _)) return;
        var state = new State(window);
        States.Add(window, state);
        // Every time the window becomes visible (first Show, or Show again after Hide: toasts and the
        // recording bar are reused). ContentRendered is not used: a window without Content never raises it.
        window.IsVisibleChanged += state.OnIsVisibleChanged;
        window.Closed += state.OnClosed;
        if (window.IsVisible) state.Begin();
    }

    /// <summary>Self-test only: leave this window alone (to observe the fault without the guard).</summary>
    internal static void Suppress(Window window)
    {
        if (window == null || States.TryGetValue(window, out _)) return;
        States.Add(window, new State(window) { Suppressed = true });
    }

    internal enum Verdict { Painted, Unpainted, Unknown }

    internal enum Recovery { Redraw, CompositionBackground, Resize }

    internal sealed class GuardStats
    {
        public int Windows;
        public int Checks;
        public int Unpainted;
        public int Repaired;
        public int Redraws;
        public int BackgroundToggles;
        public int Resizes;
        public int GaveUp;
        public int Unverifiable;
        public int BlindRedraws;
        public int SmallBlindRedraws;
        public long WorstRepairMs;

        public void Reset()
        {
            Windows = Checks = Unpainted = Repaired = Redraws = BackgroundToggles = Resizes = GaveUp = Unverifiable = BlindRedraws = SmallBlindRedraws = 0;
            WorstRepairMs = 0;
        }

        public override string ToString() =>
            $"{Windows} windows guarded, {Checks} checks, {Unpainted} found unpainted, {Repaired} repaired " +
            $"({Redraws} RedrawWindow, {BackgroundToggles} background toggles, {Resizes} resizes), {GaveUp} gave up, " +
            $"{Unverifiable} could not be read back, {BlindRedraws} blind redraws for windows excluded from capture, {SmallBlindRedraws} for windows too small to judge; " +
            $"slowest repair {WorstRepairMs} ms after the window became visible";
    }

    private sealed class State
    {
        private readonly WeakReference<Window> _window;
        private readonly Stopwatch _since = new Stopwatch();
        private DispatcherTimer? _timer;
        private bool _started;
        private bool _closed;
        private bool _pendingConfirm;     // saw "unpainted" once; look again one frame later before acting
        private int _recoveries;          // recoveries applied since the last painted verdict
        private bool _lateLookDone;
        private int _unknowns;

        public State(Window window) => _window = new WeakReference<Window>(window);

        public bool Suppressed { get; set; }

        public void OnIsVisibleChanged(object? sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true) Begin();
            else
            {
                // Hidden: stop; the next Show starts a fresh round of looks.
                _timer?.Stop();
                _started = false;
            }
        }

        public void OnClosed(object? sender, EventArgs e)
        {
            _closed = true;
            _timer?.Stop();
        }

        /// <summary>The window has just become visible: look at it from now on.</summary>
        public void Begin()
        {
            if (_started || Suppressed || _closed) return;
            _started = true;
            _pendingConfirm = false;
            _recoveries = 0;
            _lateLookDone = false;
            _unknowns = 0;
            Stats.Windows++;
            _since.Restart();
            Schedule(FirstLookMs);
        }

        private void Schedule(int ms)
        {
            if (!_window.TryGetTarget(out var w) || _closed) return;
            _timer ??= new DispatcherTimer(DispatcherPriority.Normal, w.Dispatcher);
            _timer.Stop();
            _timer.Interval = TimeSpan.FromMilliseconds(ms);
            _timer.Tick -= OnTick;
            _timer.Tick += OnTick;
            _timer.Start();
        }

        private void OnTick(object? sender, EventArgs e)
        {
            _timer?.Stop();
            if (_closed || !_window.TryGetTarget(out var window)) return;
            try
            {
                Step(window);
            }
            catch (Exception ex)
            {
                Log.Warn("First-frame check failed.", ex);
            }
        }

        private void Step(Window window)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            // Excluded from capture (the screen cannot be read back) or too small for the grid (thin
            // frame edges): apply the harmless redraw at both look times instead of judging.
            bool excluded = User32.GetWindowDisplayAffinity(hwnd, out uint affinity) && affinity != NativeConstants.WDA_NONE;
            bool tooSmall = User32.GetClientRect(hwnd, out RECT cr) && (cr.Right - cr.Left < MinJudgedSize || cr.Bottom - cr.Top < MinJudgedSize);
            if (excluded || tooSmall)
            {
                Apply(window, hwnd, Recovery.Redraw, count: false);
                if (excluded) Stats.BlindRedraws++;
                else Stats.SmallBlindRedraws++;
                if (!_lateLookDone)
                {
                    _lateLookDone = true;
                    Schedule(LateLookMs);
                }
                return;
            }

            Stats.Checks++;
            var verdict = Check(window, hwnd, out string detail);
            switch (verdict)
            {
                case Verdict.Painted:
                    _pendingConfirm = false;
                    if (_recoveries > 0)
                    {
                        Stats.Repaired++;
                        long ms = _since.ElapsedMilliseconds;
                        Stats.WorstRepairMs = Math.Max(Stats.WorstRepairMs, ms);
                        Log.Info($"First frame repaired with {_recoveries} step(s), {ms} ms after the window became visible.");
                        _recoveries = 0;
                    }
                    if (!_lateLookDone)
                    {
                        _lateLookDone = true;
                        Schedule(LateLookMs);
                    }
                    return;
                case Verdict.Unpainted:
                    if (_recoveries == 0 && !_pendingConfirm)
                    {
                        // Possibly just too early: look once more a frame later before acting.
                        _pendingConfirm = true;
                        Schedule(ReLookMs);
                        return;
                    }
                    if (_recoveries == 0) Stats.Unpainted++;
                    var next = NextRecovery(window);
                    if (next == null)
                    {
                        Stats.GaveUp++;
                        Log.Warn("First frame still not on screen after " + _recoveries + " step(s) (" + detail + ").");
                        return;
                    }
                    _recoveries++;
                    Log.Info("First frame not on screen (" + detail + "); trying " + next + ".");
                    Apply(window, hwnd, next.Value, count: true);
                    Schedule(AfterRecoveryMs);
                    return;
                default:
                    if (++_unknowns <= 8) Schedule(150);
                    else Stats.Unverifiable++;
                    return;
            }
        }

        private Recovery? NextRecovery(Window window) => _recoveries switch
        {
            0 => Recovery.Redraw,
            1 => Recovery.CompositionBackground,
            2 => Recovery.Redraw,
            3 when window.SizeToContent == SizeToContent.Manual => Recovery.Resize,
            _ => null,
        };
    }

    /// <summary>Forces a fresh present: RedrawWindow (repaired every measured case, invisible), then
    /// a composition-background toggle, then, only for windows that do not size to content, a 1 px
    /// resize and back.</summary>
    internal static void Apply(Window window, IntPtr hwnd, Recovery recovery, bool count)
    {
        switch (recovery)
        {
            case Recovery.Redraw:
                if (count) Stats.Redraws++;
                User32.RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero,
                    NativeConstants.RDW_INVALIDATE | NativeConstants.RDW_UPDATENOW | NativeConstants.RDW_ALLCHILDREN);
                break;
            case Recovery.CompositionBackground:
                if (count) Stats.BackgroundToggles++;
                if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is HwndTarget target)
                {
                    var bg = target.BackgroundColor;
                    target.BackgroundColor = bg == Colors.Black ? Colors.White : Colors.Black;
                    target.BackgroundColor = bg;
                }
                break;
            case Recovery.Resize:
                if (window.SizeToContent != SizeToContent.Manual) return;
                if (count) Stats.Resizes++;
                Recover(window, hwnd);
                break;
        }
    }

    /// <summary>A 1 px resize and back (makes WPF recreate the render target). Last resort; the
    /// self-tests also use it to clean up after deliberately unguarded windows.</summary>
    internal static void Recover(Window window, IntPtr hwnd)
    {
        if (!User32.GetWindowRect(hwnd, out RECT r)) return;
        const uint flags = NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE;
        User32.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, r.Right - r.Left + 1, r.Bottom - r.Top, flags);
        User32.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, r.Right - r.Left, r.Bottom - r.Top, flags);
    }

    /// <summary>
    /// Unpainted means: the visible, uncovered part of the window on screen is a flat block (cells
    /// near-identical) while WPF's rendering of the same cells is not flat, or is flat in a clearly
    /// different colour. Anything with detail on screen counts as painted, so image content can never
    /// trigger a repair.
    /// </summary>
    internal static Verdict Check(Window window, IntPtr hwnd, out string detail)
    {
        detail = "";
        if (!User32.IsWindowVisible(hwnd) || User32.IsIconic(hwnd)) return Verdict.Unknown;
        if (VisualTreeHelper.GetChildrenCount(window) == 0 || !(VisualTreeHelper.GetChild(window, 0) is FrameworkElement root)) return Verdict.Unknown;
        if (root.ActualWidth < 8 || root.ActualHeight < 8) return Verdict.Unknown;
        if (!User32.GetClientRect(hwnd, out RECT cr)) return Verdict.Unknown;
        var origin = new POINT();
        if (!User32.ClientToScreen(hwnd, ref origin)) return Verdict.Unknown;
        var client = new RectI(origin.X, origin.Y, cr.Right - cr.Left, cr.Bottom - cr.Top);
        var visible = client.Intersect(Monitors.VirtualScreen);
        if (visible.Width < Grid || visible.Height < Grid) return Verdict.Unknown;

        // Windows above this one in z-order (click-through ones too) hide parts of it.
        var above = new List<RectI>();
        for (var h = User32.GetWindow(hwnd, NativeConstants.GW_HWNDPREV); h != IntPtr.Zero; h = User32.GetWindow(h, NativeConstants.GW_HWNDPREV))
        {
            if (!User32.IsWindowVisible(h) || User32.IsIconic(h)) continue;
            if (Dwmapi.DwmGetWindowAttribute(h, NativeConstants.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            var r = WindowFinder.GetBounds(h);
            if (r.IntersectsWith(visible)) above.Add(r);
        }

        var expected = RenderExpected(root);
        var screen = ScreenCapturer.Capture(visible);

        var sL = new List<double>();
        var eL = new List<double>();
        double sMinR = 255, sMaxR = 0, sMinG = 255, sMaxG = 0, sMinB = 255, sMaxB = 0;
        double sumR = 0, sumG = 0, sumB = 0, oR = 0, oG = 0, oB = 0;
        int opaque = 0;
        // The outer ring of cells is left out: DWM draws the window border and corners there.
        for (int gy = 1; gy < Grid - 1; gy++)
        {
            for (int gx = 1; gx < Grid - 1; gx++)
            {
                int x0 = client.X + gx * client.Width / Grid, x1 = client.X + (gx + 1) * client.Width / Grid;
                int y0 = client.Y + gy * client.Height / Grid, y1 = client.Y + (gy + 1) * client.Height / Grid;
                var cell = RectI.FromLTRB(x0, y0, x1, y1).Intersect(visible);
                if (cell.Width < 1 || cell.Height < 1) continue;
                bool covered = false;
                foreach (var r in above) covered |= r.IntersectsWith(cell);
                if (covered) continue;

                Average(screen, cell.Offset(-visible.X, -visible.Y), out double sb, out double sg, out double sr);
                ExpectedCell(expected, gx, gy, out double eb, out double eg, out double er, out double ea);
                sL.Add(Luma(sr, sg, sb));
                eL.Add(Luma(er, eg, eb));
                sMinR = Math.Min(sMinR, sr); sMaxR = Math.Max(sMaxR, sr);
                sMinG = Math.Min(sMinG, sg); sMaxG = Math.Max(sMaxG, sg);
                sMinB = Math.Min(sMinB, sb); sMaxB = Math.Max(sMaxB, sb);
                sumR += sr; sumG += sg; sumB += sb;
                if (ea >= 250)
                {
                    opaque++;
                    oR += er; oG += eg; oB += eb;
                }
            }
        }
        int n = sL.Count;
        if (n < 6) return Verdict.Unknown;

        double sStd = StdDev(sL), eStd = StdDev(eL);
        double range = Math.Max(sMaxR - sMinR, Math.Max(sMaxG - sMinG, sMaxB - sMinB));
        bool flat = sStd < 0.8 && range < 4;
        detail = $"screen variation {sStd:0.0} (range {range:0}), rendered variation {eStd:0.0}, {n} cells";
        if (!flat) return Verdict.Painted;
        if (eStd > 2.5) return Verdict.Unpainted;
        // Both flat: unpainted only if the colours clearly differ (white instead of the window colour).
        if (opaque * 2 >= n)
        {
            double d = Math.Max(Math.Abs(sumR / n - oR / opaque), Math.Max(Math.Abs(sumG / n - oG / opaque), Math.Abs(sumB / n - oB / opaque)));
            detail += $", flat colour off by {d:0}";
            if (d > 8) return Verdict.Unpainted;
        }
        return Verdict.Painted;
    }

    private static PixelBuffer RenderExpected(FrameworkElement root)
    {
        int size = Grid * Supersample;
        var brush = new VisualBrush(root)
        {
            Stretch = Stretch.Fill,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, root.ActualWidth, root.ActualHeight),
        };
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawRectangle(brush, null, new Rect(0, 0, size, size));
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var buffer = new PixelBuffer(size, size);
        rtb.CopyPixels(buffer.Data, buffer.Stride, 0);
        return buffer;
    }

    private static void ExpectedCell(PixelBuffer e, int gx, int gy, out double b, out double g, out double r, out double a)
    {
        b = g = r = a = 0;
        for (int y = gy * Supersample; y < (gy + 1) * Supersample; y++)
            for (int x = gx * Supersample; x < (gx + 1) * Supersample; x++)
            {
                int i = (y * e.Width + x) * 4;
                b += e.Data[i]; g += e.Data[i + 1]; r += e.Data[i + 2]; a += e.Data[i + 3];
            }
        double n = Supersample * Supersample;
        b /= n; g /= n; r /= n; a /= n;
    }

    private static void Average(PixelBuffer img, RectI cell, out double b, out double g, out double r)
    {
        b = g = r = 0;
        long n = 0;
        int stepX = Math.Max(1, cell.Width / 16), stepY = Math.Max(1, cell.Height / 16);
        for (int y = cell.Y; y < cell.Bottom; y += stepY)
            for (int x = cell.X; x < cell.Right; x += stepX)
            {
                int i = (y * img.Width + x) * 4;
                b += img.Data[i]; g += img.Data[i + 1]; r += img.Data[i + 2];
                n++;
            }
        if (n == 0) return;
        b /= n; g /= n; r /= n;
    }

    private static double Luma(double r, double g, double b) => 0.299 * r + 0.587 * g + 0.114 * b;

    private static double StdDev(List<double> values)
    {
        double mean = 0;
        foreach (var v in values) mean += v;
        mean /= values.Count;
        double sum = 0;
        foreach (var v in values) sum += (v - mean) * (v - mean);
        return Math.Sqrt(sum / values.Count);
    }
}
