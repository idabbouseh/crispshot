using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.SelfTest.Foundation;

/// <summary>
/// Regression check and experiment for windows that never present their first frame (they stay
/// white, or show only the DWM backdrop, until resized). The first experiment showed every flyout
/// kind and placement failing at similar rates, except when another window was shown and left open
/// between closing one window and showing the next. These variants vary only what happens between
/// a Close and the next Show; they run interleaved so anything that accumulates affects all alike.
/// </summary>
[SelfTestTimeout(600)]
internal sealed class FirstFrameSelfTest : ISelfTest
{
    private const int Repetitions = 16;
    private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    private static readonly Color Backdrop = Color.FromRgb(0x9A, 0xB4, 0xC8);

    // Experiment 2 (12 repetitions): Immediate 6/12 white, CreateBeforeClose 3/12, TwoRenderedFrames
    // 1/12, Pump500 0/12, and the buffer window shown right after the close 4/12; the closed window's
    // HWND was never reused. So a window first shown within a few hundred ms of another window closing
    // can come up with a render target that never reaches the screen until it is resized (WPF still
    // raises ContentRendered; InvalidateVisual and SWP_FRAMECHANGED do not help). Experiment 3 tests
    // whether DWM's open/close transitions are the trigger, and a resize nudge as a safety net.
    private enum Gap { Immediate, NoTransitionsBoth, NoTransitionsClosing, NoTransitionsNew, NudgeAfterFirstRender }

    public string Name => "Foundation.WindowFirstFrame";

    public void Run(SelfTestContext ctx)
    {
        var area = TestWindows.CentredRect(1000, 560);
        var backdrop = TestWindows.ShowSolid(ctx, area, Backdrop, topmost: false);
        var gaps = (Gap[])Enum.GetValues(typeof(Gap));
        var white = gaps.ToDictionary(g => g, _ => 0);
        var reused = gaps.ToDictionary(g => g, _ => 0);
        var whiteReused = gaps.ToDictionary(g => g, _ => 0);
        var whiteByRep = new int[Repetitions];
        try
        {
            for (int rep = 0; rep < Repetitions; rep++)
            {
                foreach (var gap in gaps)
                {
                    var previous = NewWindow(area, "Previous", 0);
                    if (gap is Gap.NoTransitionsBoth or Gap.NoTransitionsClosing) DisableTransitions(previous);
                    previous.Show();
                    WaitPainted(ctx, previous, TimeSpan.FromSeconds(2), out _);
                    IntPtr previousHandle = new WindowInteropHelper(previous).Handle;

                    var target = NewWindow(area, "Target", 0);
                    if (gap is Gap.NoTransitionsBoth or Gap.NoTransitionsNew) DisableTransitions(target);
                    if (gap == Gap.NudgeAfterFirstRender) target.ContentRendered += (_, _) => Nudge(target);
                    previous.Close();
                    try
                    {
                        ctx.DoEvents();
                        target.Show();
                        bool same = new WindowInteropHelper(target).Handle == previousHandle;
                        if (same) reused[gap]++;
                        if (!WaitPainted(ctx, target, TimeSpan.FromSeconds(2), out string detail))
                        {
                            white[gap]++;
                            whiteByRep[rep]++;
                            if (same) whiteReused[gap]++;
                            Log.Warn($"First-frame experiment: white window after gap {gap}, repetition {rep + 1}, handle reused {same}; {detail}.");
                        }
                    }
                    finally
                    {
                        target.Close();
                        ctx.DoEvents();
                    }
                }
            }
        }
        finally
        {
            backdrop.Close();
            ctx.PumpFor(TimeSpan.FromMilliseconds(200));
        }

        int total = 0;
        foreach (var g in gaps)
        {
            total += white[g];
            ctx.Note($"gap {g}: {white[g]}/{Repetitions} white; the new window reused the closed window's HWND {reused[g]}/{Repetitions} times ({whiteReused[g]} of the white ones).");
        }
        ctx.Note($"White per repetition: {string.Join(" ", whiteByRep)}.");
        ctx.Check(total == 0, $"every window presents its first frame within 2 s ({total} of {gaps.Length * Repetitions} stayed white)");
    }

    private static Window NewWindow(RectI area, string title, int dx)
    {
        double scale = Monitors.Primary.Scale;
        return new FluentWindow
        {
            Title = title, Width = 420, Height = 240, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = WindowUtil.ToDip(area.X + 40 + dx, scale), Top = WindowUtil.ToDip(area.Y + 40, scale),
            Content = new TextBlock { Text = title, Margin = new Thickness(24) },
        };
    }

    private static void DisableTransitions(Window window) =>
        window.SourceInitialized += (_, _) =>
            ThemeNative.TrySetAttribute(new WindowInteropHelper(window).Handle, DWMWA_TRANSITIONS_FORCEDISABLED, 1);

    private static void Nudge(Window window)
    {
        var b = WindowUtil.GetBoundsPhysical(window);
        WindowUtil.SetBoundsPhysical(window, new RectI(b.X, b.Y, b.Width + 1, b.Height));
        WindowUtil.SetBoundsPhysical(window, b);
    }

    private static void WaitForRenderedFrames(SelfTestContext ctx, int count)
    {
        int frames = 0;
        EventHandler onRendering = (_, _) => frames++;
        CompositionTarget.Rendering += onRendering;
        try
        {
            ctx.WaitUntil(() => frames >= count, TimeSpan.FromMilliseconds(500));
        }
        finally
        {
            CompositionTarget.Rendering -= onRendering;
        }
    }

    /// <summary>Waits until the title bar shows the window background on screen. When it does not,
    /// records the pixel and recovers the window with a resize, so nothing white lingers.</summary>
    private static bool WaitPainted(SelfTestContext ctx, Window window, TimeSpan timeout, out string detail)
    {
        detail = "";
        var bounds = WindowUtil.GetBoundsPhysical(window);
        var probe = new RectI(bounds.X + bounds.Width / 2, bounds.Y + 16, 1, 1);
        bool Painted() => TestWindows.Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), ThemeManager.GetColor("WindowBackgroundBrush"), 8);
        if (ctx.WaitUntil(Painted, timeout)) return true;
        uint pixel = ScreenCapturer.Capture(probe).GetPixel(0, 0);
        WindowUtil.SetBoundsPhysical(window, new RectI(bounds.X, bounds.Y, bounds.Width + 1, bounds.Height));
        WindowUtil.SetBoundsPhysical(window, bounds);
        bool recovered = ctx.WaitUntil(Painted, TimeSpan.FromSeconds(1));
        detail = $"pixel #{pixel & 0xFFFFFF:X6}, bounds {bounds}, painted after a resize: {recovered}";
        return false;
    }
}
