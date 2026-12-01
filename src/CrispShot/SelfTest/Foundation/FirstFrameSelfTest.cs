using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Core.Settings;
using CrispShot.Shell;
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
/// screen and forces a fresh present. Experiment 4 (guard off): RedrawWindow repaired 5/5 white
/// windows, a composition-background toggle 2/2, a RenderMode toggle 0/5. This test reproduces the
/// worst case for FluentWindows and flyouts, runs a control group that must need no repair, and opens
/// the editor, which must not be resized.
/// </summary>
[SelfTestTimeout(600)]
internal sealed class FirstFrameSelfTest : ISelfTest
{
    private const int Repetitions = 24;
    private const int ControlRepetitions = 12;
    private const int CandidateRepetitions = 12;
    private static readonly Color Backdrop = Color.FromRgb(0x9A, 0xB4, 0xC8);

    public string Name => "Foundation.WindowFirstFrame";

    public void Run(SelfTestContext ctx)
    {
        var area = TestWindows.CentredRect(1000, 560);
        var backdrop = TestWindows.ShowSolid(ctx, area, Backdrop, topmost: false);
        FirstFrameGuard.Stats.Reset();
        try
        {
            GuardedWindows(ctx, area);
            GuardedFlyouts(ctx, area);
            ThinWindows(ctx, area);
            ControlGroup(ctx, area);
            Editor(ctx);
            ctx.Note("Guard totals: " + FirstFrameGuard.Stats + ".");
        }
        finally
        {
            backdrop.Close();
            var pref = ctx.Services.Settings.General.Theme;
            ThemeManager.SetPreference(pref == ThemePreference.System ? (bool?)null : pref == ThemePreference.Dark);
            ctx.PumpFor(TimeSpan.FromMilliseconds(600));
            int open = Application.Current.Windows.OfType<Window>().Count(w => w.IsVisible && (w.Title == "Previous" || w.Title == "Target" || w.Title == "Flyout" || w.Title == "Thin"));
            ctx.Check(open == 0, "the test leaves no window open");
        }
    }

    /// <summary>The worst case: a FluentWindow shown right after another one closed.</summary>
    private static void GuardedWindows(SelfTestContext ctx, RectI area)
    {
        int unpainted = 0, slow = 0;
        int repairedBefore = FirstFrameGuard.Stats.Repaired, resizesBefore = FirstFrameGuard.Stats.Resizes;
        var times = new long[Repetitions];
        for (int rep = 0; rep < Repetitions; rep++)
        {
            var target = CloseThenCreate(ctx, area, 0);
            try
            {
                var sw = Stopwatch.StartNew();
                target.Show();
                var probe = Probe(target);
                bool ok = ctx.WaitUntil(() => Painted(probe), TimeSpan.FromSeconds(3));
                times[rep] = sw.ElapsedMilliseconds;
                if (times[rep] > 120) slow++;
                ctx.PumpFor(TimeSpan.FromMilliseconds(400));
                // A repaired window must stay correct.
                if (!ok || !Painted(probe)) unpainted++;
            }
            finally
            {
                target.Close();
            }
        }
        ctx.Note($"FluentWindows shown right after a close: {unpainted}/{Repetitions} unpainted at the end; " +
                 $"{FirstFrameGuard.Stats.Repaired - repairedBefore} repaired by the guard, {FirstFrameGuard.Stats.Resizes - resizesBefore} resizes; " +
                 $"Show to correct pixels: median {Median(times)} ms, worst {times.Max()} ms, {slow} over 120 ms.");
        ctx.Check(unpainted == 0, $"every FluentWindow shown right after a close ends up on screen ({unpainted} of {Repetitions} did not)");
    }

    /// <summary>The flyout recipe (toasts, pins, bars) under the same worst case.</summary>
    private static void GuardedFlyouts(SelfTestContext ctx, RectI area)
    {
        int unpainted = 0;
        int repairedBefore = FirstFrameGuard.Stats.Repaired, resizesBefore = FirstFrameGuard.Stats.Resizes;
        var times = new long[Repetitions];
        for (int rep = 0; rep < Repetitions; rep++)
        {
            var previous = NewWindow(area, "Previous", 0);
            previous.Show();
            WaitPainted(ctx, previous, TimeSpan.FromSeconds(2));
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = "Flyout shown right after a close", Style = (Style)Application.Current.FindResource("BodyStrongTextStyle") });
            content.Children.Add(new TextBlock { Text = "Second line of text in the flyout.", Margin = new Thickness(0, 4, 0, 8) });
            content.Children.Add(new Button { Content = "Copy", Style = (Style)Application.Current.FindResource("AccentButtonStyle"), HorizontalAlignment = HorizontalAlignment.Left });
            var root = new Border { Child = content, Width = 300 };
            root.SetResourceReference(FrameworkElement.StyleProperty, "FlyoutStyle");
            var flyout = new Window
            {
                Title = "Flyout", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                ShowActivated = false, Topmost = true, Background = Brushes.Transparent, SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.Manual, Content = root,
                Left = WindowUtil.ToDip(area.X + 560, Monitors.Primary.Scale), Top = WindowUtil.ToDip(area.Y + 60, Monitors.Primary.Scale),
            };
            ThemeManager.ApplyWindowChrome(flyout, isFlyout: true);
            previous.Close();
            ctx.DoEvents();
            try
            {
                var sw = Stopwatch.StartNew();
                flyout.Show();
                var hwnd = new WindowInteropHelper(flyout).Handle;
                ctx.WaitUntil(() => FirstFrameGuard.Check(flyout, hwnd, out _) == FirstFrameGuard.Verdict.Painted, TimeSpan.FromSeconds(3));
                times[rep] = sw.ElapsedMilliseconds;
                ctx.PumpFor(TimeSpan.FromMilliseconds(400));
                if (FirstFrameGuard.Check(flyout, hwnd, out string detail) != FirstFrameGuard.Verdict.Painted)
                {
                    unpainted++;
                    Log.Warn("Flyout not on screen after the guard: " + detail);
                }
            }
            finally
            {
                flyout.Close();
            }
        }
        ctx.Note($"Flyouts shown right after a close: {unpainted}/{Repetitions} unpainted at the end; " +
                 $"{FirstFrameGuard.Stats.Repaired - repairedBefore} repaired by the guard, {FirstFrameGuard.Stats.Resizes - resizesBefore} resizes; " +
                 $"Show to correct: median {Median(times)} ms, worst {times.Max()} ms.");
        ctx.Check(unpainted == 0, $"every flyout shown right after a close ends up on screen ({unpainted} of {Repetitions} did not)");
    }

    /// <summary>Windows too small for the guard's grid (like the recording frame edges), shown right
    /// after a close: the guard redraws them blindly; each must show its colour on screen.</summary>
    private static void ThinWindows(SelfTestContext ctx, RectI area)
    {
        var sizes = new[] { (3, 200), (200, 3), (6, 6), (24, 24) };
        var colour = Color.FromRgb(0xE0, 0x30, 0x90);
        int shown = 0, unpainted = 0;
        long worst = 0;
        int blindBefore = FirstFrameGuard.Stats.SmallBlindRedraws;
        for (int rep = 0; rep < CandidateRepetitions; rep++)
        {
            var previous = NewWindow(area, "Previous", 0);
            previous.Show();
            WaitPainted(ctx, previous, TimeSpan.FromSeconds(2));
            var windows = new System.Collections.Generic.List<Window>();
            var bounds = new System.Collections.Generic.List<RectI>();
            int x = area.X + 80;
            foreach (var (w, h) in sizes)
            {
                var win = new Window
                {
                    Title = "Thin", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                    ShowActivated = false, Topmost = true, Background = new SolidColorBrush(colour),
                };
                var r = new RectI(x, area.Y + 340, w, h);
                WindowUtil.SetBoundsPhysical(win, r, topmost: true);
                windows.Add(win);
                bounds.Add(r);
                x += 240;
            }
            previous.Close();
            ctx.DoEvents();
            try
            {
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < windows.Count; i++)
                {
                    windows[i].Show();
                    WindowUtil.SetBoundsPhysical(windows[i], bounds[i], topmost: true);
                }
                foreach (var b in bounds)
                {
                    var probe = new RectI(b.X + b.Width / 2, b.Y + b.Height / 2, 1, 1);
                    bool ok = ctx.WaitUntil(() => TestWindows.Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), colour, 8), TimeSpan.FromSeconds(2));
                    worst = Math.Max(worst, sw.ElapsedMilliseconds);
                    shown++;
                    if (!ok) unpainted++;
                }
            }
            finally
            {
                foreach (var win in windows) win.Close();
                ctx.DoEvents();
            }
        }
        ctx.Note($"Thin and tiny windows shown right after a close: {unpainted}/{shown} unpainted; {FirstFrameGuard.Stats.SmallBlindRedraws - blindBefore} blind redraws; worst {worst} ms from Show until all of a group were correct.");
        ctx.Check(unpainted == 0, $"every thin or tiny window shown right after a close ends up on screen ({unpainted} of {shown} did not)");
    }

    /// <summary>Windows shown 500 ms after a close never hit the fault: the guard must leave them alone.</summary>
    private static void ControlGroup(SelfTestContext ctx, RectI area)
    {
        int repairedBefore = FirstFrameGuard.Stats.Repaired, resizesBefore = FirstFrameGuard.Stats.Resizes;
        int unpaintedBefore = FirstFrameGuard.Stats.Unpainted;
        for (int rep = 0; rep < ControlRepetitions; rep++)
        {
            var target = CloseThenCreate(ctx, area, 500);
            try
            {
                target.Show();
                var probe = Probe(target);
                ctx.WaitUntil(() => Painted(probe), TimeSpan.FromSeconds(2));
                ctx.PumpFor(TimeSpan.FromMilliseconds(300));
            }
            finally
            {
                target.Close();
            }
        }
        int repaired = FirstFrameGuard.Stats.Repaired - repairedBefore, resizes = FirstFrameGuard.Stats.Resizes - resizesBefore;
        ctx.Note($"Control group (500 ms after a close): {ControlRepetitions} windows, guard found {FirstFrameGuard.Stats.Unpainted - unpaintedBefore} unpainted, {repaired} repairs, {resizes} resizes.");
        ctx.Check(repaired == 0 && resizes == 0, "the guard leaves normally painted windows alone (no repair, no resize)");
    }

    /// <summary>A real feature window with image content: the guard must not resize it.</summary>
    private static void Editor(SelfTestContext ctx)
    {
        var before = Application.Current.Windows.OfType<Window>().ToList();
        int resizesBefore = FirstFrameGuard.Stats.Resizes;
        var image = TestImages.Pattern(900, 560);
        ctx.Services.Editor.Open(new CaptureResult(image, CaptureKind.Region, new RectI(0, 0, 900, 560)));
        ctx.PumpFor(TimeSpan.FromMilliseconds(1200));
        var opened = Application.Current.Windows.OfType<Window>().Where(w => !before.Contains(w)).ToList();
        int resizes = FirstFrameGuard.Stats.Resizes - resizesBefore;
        ctx.Note($"Editor opened normally: {opened.Count} window(s), {resizes} resizes by the guard.");
        foreach (var w in opened) w.Close();
        ctx.DoEvents();
        if (opened.Count == 0) ctx.Note("No editor window opened (editor fallback in use?); the editor check did not run.");
        ctx.Check(resizes == 0, "the guard does not resize the editor window");
    }

    /// <summary>Shows and paints a window, closes it, waits the gap, and returns a new window for the
    /// caller to show.</summary>
    private static Window CloseThenCreate(SelfTestContext ctx, RectI area, int gapMs)
    {
        // The gap applies to the previous window too, which follows the last test window's close.
        if (gapMs > 0) ctx.PumpFor(TimeSpan.FromMilliseconds(gapMs));
        var previous = NewWindow(area, "Previous", 0);
        previous.Show();
        WaitPainted(ctx, previous, TimeSpan.FromSeconds(2));
        var target = NewWindow(area, "Target", 0);
        previous.Close();
        if (gapMs > 0) ctx.PumpFor(TimeSpan.FromMilliseconds(gapMs));
        else ctx.DoEvents();
        return target;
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

    private static RectI Probe(Window window)
    {
        var b = WindowUtil.GetBoundsPhysical(window);
        return new RectI(b.X + b.Width / 2, b.Y + 16, 1, 1);
    }

    private static bool Painted(RectI probe) =>
        TestWindows.Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), ThemeManager.GetColor("WindowBackgroundBrush"), 8);

    /// <summary>The "previous" windows only need to be on screen before they close.</summary>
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
