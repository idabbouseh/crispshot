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
/// target that never reaches the screen. WPF still raises ContentRendered and keeps rendering, but
/// the window stays white (or shows only its DWM backdrop) until it is resized; InvalidateVisual and
/// SWP_FRAMECHANGED do not help, a resize always does.
/// </para>
/// <para>
/// So after the first frame this compares the window's pixels on screen with what WPF rendered
/// (a coarse grid, cells covered by other windows skipped) and, when the screen shows something
/// else, resizes the window by one pixel and back, then checks again. Attached automatically to every
/// FluentWindow, every window passed to ThemeManager.ApplyWindowChrome and every window placed or
/// configured through WindowUtil.
/// </para>
/// </summary>
public static class FirstFrameGuard
{
    private const int Grid = 12;
    private const int Supersample = 4;
    private const int MaxRecoveries = 4;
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
        window.ContentRendered += state.OnContentRendered;
        window.Closed += state.OnClosed;
        // Attached after the first frame: check now.
        if (window.IsVisible && window.IsLoaded) state.Start();
    }

    /// <summary>Self-test only: leave this window alone (to observe the fault without the guard).</summary>
    internal static void Suppress(Window window)
    {
        if (window == null || States.TryGetValue(window, out _)) return;
        States.Add(window, new State(window) { Suppressed = true });
    }

    internal enum Verdict { Painted, Broken, Unknown }

    internal sealed class GuardStats
    {
        public int Windows;
        public int Checks;
        public int Broken;
        public int Recovered;
        public int GaveUp;
        public int Unverifiable;
        public long WorstRecoveryMs;
        public readonly List<string> Events = new List<string>();

        public void Reset()
        {
            Windows = Checks = Broken = Recovered = GaveUp = Unverifiable = 0;
            WorstRecoveryMs = 0;
            Events.Clear();
        }

        public override string ToString() =>
            $"{Windows} windows guarded, {Checks} checks, {Broken} found unpainted, {Recovered} recovered, {GaveUp} gave up, " +
            $"{Unverifiable} could not be verified; slowest recovery {WorstRecoveryMs} ms after the first frame";
    }

    private sealed class State
    {
        private readonly WeakReference<Window> _window;
        private readonly Stopwatch _since = new Stopwatch();
        private DispatcherTimer? _timer;
        private bool _started;
        private bool _closed;
        private int _recoveries;
        private int _unknowns;
        private bool _confirmed;
        private uint _liftedAffinity;

        public State(Window window) => _window = new WeakReference<Window>(window);

        public bool Suppressed { get; set; }

        public void OnContentRendered(object? sender, EventArgs e) => Start();

        public void OnClosed(object? sender, EventArgs e)
        {
            _closed = true;
            _timer?.Stop();
            RestoreAffinity();
        }

        public void Start()
        {
            if (_started || Suppressed || _closed) return;
            _started = true;
            Stats.Windows++;
            _since.Start();
            // DWM composes the first present within a frame or two; look shortly after, so a broken
            // window is wrong on screen for about 100 ms at most.
            Schedule(30);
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
                RestoreAffinity();
                Log.Warn("First-frame check failed.", ex);
            }
        }

        private void Step(Window window)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            // A window excluded from capture is invisible to a screen read; lift the exclusion for the
            // two frames the check needs, then put it back.
            if (_liftedAffinity == 0 && User32.GetWindowDisplayAffinity(hwnd, out uint affinity) && affinity != NativeConstants.WDA_NONE)
            {
                if (User32.SetWindowDisplayAffinity(hwnd, NativeConstants.WDA_NONE))
                {
                    _liftedAffinity = affinity;
                    Schedule(40);
                    return;
                }
            }

            Stats.Checks++;
            var verdict = Check(window, hwnd, out string detail);
            RestoreAffinity();
            switch (verdict)
            {
                case Verdict.Painted:
                    if (_recoveries > 0)
                    {
                        Stats.Recovered++;
                        long ms = _since.ElapsedMilliseconds;
                        Stats.WorstRecoveryMs = Math.Max(Stats.WorstRecoveryMs, ms);
                        Log.Info($"First frame recovered after {_recoveries} resize(s), {ms} ms after the first frame.");
                        if (Stats.Events.Count < 50) Stats.Events.Add($"recovered after {_recoveries} resize(s) at {ms} ms");
                        _recoveries = 0;
                    }
                    // One late confirmation catches a window that broke after its first present.
                    if (!_confirmed)
                    {
                        _confirmed = true;
                        Schedule(400);
                    }
                    return;
                case Verdict.Broken:
                    if (_recoveries == 0) Stats.Broken++;
                    if (_recoveries >= MaxRecoveries)
                    {
                        Stats.GaveUp++;
                        Log.Warn("First frame still not on screen after " + _recoveries + " resizes (" + detail + ").");
                        return;
                    }
                    _recoveries++;
                    _confirmed = false;
                    Log.Info("First frame not on screen (" + detail + "); resizing to recover.");
                    Recover(window, hwnd);
                    Schedule(50);
                    return;
                default:
                    if (++_unknowns <= 10) Schedule(150);
                    else Stats.Unverifiable++;
                    return;
            }
        }

        private void RestoreAffinity()
        {
            if (_liftedAffinity == 0) return;
            if (_window.TryGetTarget(out var w))
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd != IntPtr.Zero) User32.SetWindowDisplayAffinity(hwnd, _liftedAffinity);
            }
            _liftedAffinity = 0;
        }
    }

    /// <summary>The cheapest recovery that always worked in the measurements: a 1 px resize and back,
    /// which makes WPF recreate the window's render target. SizeToContent is kept.</summary>
    internal static void Recover(Window window, IntPtr hwnd)
    {
        if (!User32.GetWindowRect(hwnd, out RECT r)) return;
        var keep = window.SizeToContent;
        const uint flags = NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE;
        User32.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, r.Right - r.Left + 1, r.Bottom - r.Top, flags);
        User32.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, r.Right - r.Left, r.Bottom - r.Top, flags);
        if (window.SizeToContent != keep) window.SizeToContent = keep;
    }

    /// <summary>
    /// Compares a coarse grid of the window as WPF rendered it with the screen. Opaque cells must
    /// match closely (median difference); where the window is translucent (flyouts over a backdrop)
    /// a screen that is flat while the rendering is not means the content never arrived.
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
        var screen = ScreenCapturer.Capture(client.Intersect(Monitors.VirtualScreen));

        var opaqueDiffs = new List<int>();
        var screenLuma = new List<double>();
        var expectedLuma = new List<double>();
        for (int gy = 0; gy < Grid; gy++)
        {
            for (int gx = 0; gx < Grid; gx++)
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
                screenLuma.Add(Luma(sr, sg, sb));
                expectedLuma.Add(Luma(er, eg, eb));
                if (ea >= 250)
                    opaqueDiffs.Add((int)Math.Round(Math.Max(Math.Abs(sb - eb), Math.Max(Math.Abs(sg - eg), Math.Abs(sr - er)))));
            }
        }
        if (screenLuma.Count < 4) return Verdict.Unknown;

        if (opaqueDiffs.Count >= 4)
        {
            opaqueDiffs.Sort();
            int median = opaqueDiffs[opaqueDiffs.Count / 2];
            detail = $"median difference {median} over {opaqueDiffs.Count} opaque cells";
            return median > 6 ? Verdict.Broken : Verdict.Painted;
        }
        double sStd = StdDev(screenLuma), eStd = StdDev(expectedLuma);
        detail = $"screen variation {sStd:0.0}, rendered variation {eStd:0.0} over {screenLuma.Count} cells";
        if (sStd < 1.5 && eStd > 4) return Verdict.Broken;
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
