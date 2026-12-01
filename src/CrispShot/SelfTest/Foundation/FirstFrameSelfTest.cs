using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Core.Settings;
using CrispShot.Native;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.SelfTest.Foundation;

/// <summary>
/// Regression test for windows that never present their first frame (white, or bare DWM backdrop,
/// until resized). Measured on the CI runner, 12 to 16 repetitions per variant:
/// <list type="bullet">
/// <item>Experiment 1: every placement (SetWindowPos before or after Show, WPF Left/Top, handle only,
/// in SourceInitialized) and every kind of preceding flyout failed at 17 to 58 %, except when a
/// flyout was left open between closing one window and showing the next (0/12).</item>
/// <item>Experiment 2: show right after a Close 6/12 white; HWND created before the Close 3/12; two
/// rendered frames in between 1/12; 500 ms in between 0/12; the closed HWND was never reused.</item>
/// <item>Experiment 3: DWM transitions disabled on both, the closing or the new window 1/16, 3/16,
/// 2/16 (no effect beyond noise); a 1 px resize right after the first frame 0/16.</item>
/// </list>
/// So: a window first shown within a few hundred ms of another window closing can get a render
/// target that never reaches the screen; ContentRendered still fires; InvalidateVisual and
/// SWP_FRAMECHANGED do not help; a resize always does. <see cref="FirstFrameGuard"/> detects it on
/// screen and resizes. This test reproduces the worst case and checks every window ends up correct.
/// </summary>
[SelfTestTimeout(600)]
internal sealed class FirstFrameSelfTest : ISelfTest
{
    private const int GuardedRepetitions = 24;
    private const int CandidateRepetitions = 12;
    private static readonly Color Backdrop = Color.FromRgb(0x9A, 0xB4, 0xC8);

    private enum Candidate { RenderModeToggle, RedrawWindow, CompositionBackgroundToggle }

    public string Name => "Foundation.WindowFirstFrame";

    public void Run(SelfTestContext ctx)
    {
        var area = TestWindows.CentredRect(1000, 560);
        var backdrop = TestWindows.ShowSolid(ctx, area, Backdrop, topmost: false);
        FirstFrameGuard.Stats.Reset();
        try
        {
            Guarded(ctx, area);
            GuardedFlyouts(ctx, area);
            Candidates(ctx, area);
        }
        finally
        {
            backdrop.Close();
            var pref = ctx.Services.Settings.General.Theme;
            ThemeManager.SetPreference(pref == ThemePreference.System ? (bool?)null : pref == ThemePreference.Dark);
            ctx.PumpFor(TimeSpan.FromMilliseconds(600));
            int open = Application.Current.Windows.OfType<Window>().Count(w => w.IsVisible && (w.Title == "Previous" || w.Title == "Target" || w.Title == "Flyout"));
            ctx.Check(open == 0, "the test leaves no window open");
        }
    }

    /// <summary>The worst case with the guard on: a FluentWindow shown right after another one closed.</summary>
    private static void Guarded(SelfTestContext ctx, RectI area)
    {
        int white = 0, slow = 0;
        var times = new long[GuardedRepetitions];
        for (int rep = 0; rep < GuardedRepetitions; rep++)
        {
            var target = CloseThenCreate(ctx, area);
            try
            {
                var sw = Stopwatch.StartNew();
                target.Show();
                var probe = Probe(target);
                bool ok = ctx.WaitUntil(() => Painted(probe), TimeSpan.FromSeconds(3));
                times[rep] = sw.ElapsedMilliseconds;
                if (times[rep] > 120) slow++;
                if (!ok) white++;
                else
                {
                    // A repaired window must stay correct.
                    ctx.PumpFor(TimeSpan.FromMilliseconds(500));
                    if (!Painted(probe)) white++;
                }
            }
            finally
            {
                target.Close();
            }
        }
        ctx.Note($"Guarded FluentWindows shown right after a close: {GuardedRepetitions - white}/{GuardedRepetitions} correct on screen; " +
                 $"time from Show to correct pixels: median {Median(times)} ms, worst {times.Max()} ms; {slow} took longer than 120 ms.");
        ctx.Note("Guard: " + FirstFrameGuard.Stats + ".");
        ctx.Check(white == 0, $"every guarded window is correct on screen ({white} of {GuardedRepetitions} were not)");
    }

    /// <summary>The flyout recipe (toasts, pins, bars) under the same worst case, judged by the guard's own check.</summary>
    private static void GuardedFlyouts(SelfTestContext ctx, RectI area)
    {
        int broken = 0;
        int before = FirstFrameGuard.Stats.Recovered;
        for (int rep = 0; rep < CandidateRepetitions; rep++)
        {
            var previous = NewWindow(area, "Previous");
            previous.Show();
            WaitPainted(ctx, previous, TimeSpan.FromSeconds(2));
            var root = new Border { Child = new TextBlock { Text = "Flyout window shown after a close" }, Width = 280 };
            root.SetResourceReference(FrameworkElement.StyleProperty, "FlyoutStyle");
            var flyout = new Window
            {
                Title = "Flyout", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                ShowActivated = false, Topmost = true, Background = Brushes.Transparent, SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.Manual, Content = root,
                Left = WindowUtil.ToDip(area.X + 600, Monitors.Primary.Scale), Top = WindowUtil.ToDip(area.Y + 60, Monitors.Primary.Scale),
            };
            ThemeManager.ApplyWindowChrome(flyout, isFlyout: true);
            previous.Close();
            ctx.DoEvents();
            try
            {
                flyout.Show();
                ctx.PumpFor(TimeSpan.FromMilliseconds(900));
                var verdict = FirstFrameGuard.Check(flyout, new WindowInteropHelper(flyout).Handle, out string detail);
                if (verdict == FirstFrameGuard.Verdict.Broken)
                {
                    broken++;
                    Log.Warn("Flyout not on screen after the guard: " + detail);
                }
            }
            finally
            {
                flyout.Close();
            }
        }
        ctx.Note($"Guarded flyouts shown right after a close: {CandidateRepetitions - broken}/{CandidateRepetitions} on screen by the guard's check; {FirstFrameGuard.Stats.Recovered - before} needed repair.");
        ctx.Check(broken == 0, $"every guarded flyout is on screen ({broken} were not)");
    }

    /// <summary>Data only: with the guard off, which cheaper nudges repair a white window.</summary>
    private static void Candidates(SelfTestContext ctx, RectI area)
    {
        foreach (Candidate c in Enum.GetValues(typeof(Candidate)))
        {
            int white = 0, repaired = 0;
            for (int rep = 0; rep < CandidateRepetitions; rep++)
            {
                var target = CloseThenCreate(ctx, area);
                FirstFrameGuard.Suppress(target);
                try
                {
                    target.Show();
                    var probe = Probe(target);
                    if (ctx.WaitUntil(() => Painted(probe), TimeSpan.FromSeconds(1))) continue;
                    white++;
                    Apply(target, c);
                    if (ctx.WaitUntil(() => Painted(probe), TimeSpan.FromMilliseconds(600))) repaired++;
                    else FirstFrameGuard.Recover(target, new WindowInteropHelper(target).Handle);
                    ctx.WaitUntil(() => Painted(probe), TimeSpan.FromMilliseconds(600));
                }
                finally
                {
                    target.Close();
                }
            }
            ctx.Note($"Without the guard, {c}: {white}/{CandidateRepetitions} came up white, {repaired} of those repaired by it.");
        }
    }

    private static void Apply(Window window, Candidate c)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var target = HwndSource.FromHwnd(hwnd)?.CompositionTarget;
        switch (c)
        {
            case Candidate.RenderModeToggle:
                if (target == null) return;
                var mode = target.RenderMode;
                target.RenderMode = mode == RenderMode.SoftwareOnly ? RenderMode.Default : RenderMode.SoftwareOnly;
                target.RenderMode = mode;
                break;
            case Candidate.RedrawWindow:
                User32.RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero, NativeConstants.RDW_INVALIDATE | NativeConstants.RDW_UPDATENOW | NativeConstants.RDW_ALLCHILDREN);
                break;
            case Candidate.CompositionBackgroundToggle:
                if (target == null) return;
                var bg = target.BackgroundColor;
                target.BackgroundColor = Color.FromArgb(255, 1, 2, 3);
                target.BackgroundColor = bg;
                break;
        }
    }

    /// <summary>Shows and paints a window, closes it, and returns a new window for the caller to
    /// show straight away: the worst case.</summary>
    private static Window CloseThenCreate(SelfTestContext ctx, RectI area)
    {
        var previous = NewWindow(area, "Previous");
        previous.Show();
        WaitPainted(ctx, previous, TimeSpan.FromSeconds(2));
        var target = NewWindow(area, "Target");
        previous.Close();
        ctx.DoEvents();
        return target;
    }

    private static Window NewWindow(RectI area, string title)
    {
        double scale = Monitors.Primary.Scale;
        return new FluentWindow
        {
            Title = title, Width = 420, Height = 240, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = WindowUtil.ToDip(area.X + 40, scale), Top = WindowUtil.ToDip(area.Y + 40, scale),
            Content = new TextBlock { Text = title, Margin = new Thickness(24) },
        };
    }

    private static RectI Probe(Window window)
    {
        var b = WindowUtil.GetBoundsPhysical(window);
        return new RectI(b.X + b.Width / 2, b.Y + 16, 1, 1);
    }

    private static bool Painted(RectI probe) =>
        TestWindows.Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), ThemeManager.GetColor("WindowBackgroundBrush"), 8);

    private static void WaitPainted(SelfTestContext ctx, Window window, TimeSpan timeout)
    {
        var probe = Probe(window);
        if (ctx.WaitUntil(() => Painted(probe), timeout)) return;
        FirstFrameGuard.Recover(window, new WindowInteropHelper(window).Handle);
        ctx.WaitUntil(() => Painted(probe), TimeSpan.FromSeconds(1));
    }

    private static long Median(long[] values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        return sorted[sorted.Length / 2];
    }
}
