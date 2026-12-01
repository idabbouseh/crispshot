using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Core.Settings;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.SelfTest.Foundation;

/// <summary>
/// Regression check and experiment for windows that never present their first frame (they stay
/// white, or show only the DWM backdrop, until resized). Variants differ in what kind of flyout was
/// shown just before and in how the window is placed; they run interleaved, so anything that
/// accumulates in the process affects every variant alike. Failure rates per variant are noted.
/// </summary>
[SelfTestTimeout(900)]
internal sealed class FirstFrameSelfTest : ISelfTest
{
    private const int Repetitions = 12;
    private static readonly Color Backdrop = Color.FromRgb(0x9A, 0xB4, 0xC8);

    private enum Flyout { None, Plain, Full, BackdropOnly, ExtendOnly, TransparentTargetOnly, FullLeftOpen }
    private enum Placement { SetBoundsBeforeShow, SetBoundsAfterShow, WpfProperties, HandleOnlyBeforeShow, SetBoundsInSourceInitialized }

    public string Name => "Foundation.WindowFirstFrame";

    public void Run(SelfTestContext ctx)
    {
        var variants = new List<(Flyout F, Placement P)>();
        foreach (Flyout f in Enum.GetValues(typeof(Flyout))) variants.Add((f, Placement.SetBoundsBeforeShow));
        foreach (Placement p in Enum.GetValues(typeof(Placement)))
            if (p != Placement.SetBoundsBeforeShow) variants.Add((Flyout.Full, p));

        var area = TestWindows.CentredRect(1000, 560);
        var backdrop = TestWindows.ShowSolid(ctx, area, Backdrop, topmost: false);
        var white = variants.ToDictionary(v => v, _ => 0);
        var slowest = variants.ToDictionary(v => v, _ => 0L);
        var whiteByRep = new int[Repetitions];
        var openFlyouts = new List<Window>();
        int flyoutsShown = 0;
        try
        {
            for (int rep = 0; rep < Repetitions; rep++)
            {
                foreach (var v in variants)
                {
                    if (v.F != Flyout.None)
                    {
                        var flyout = ShowFlyout(ctx, area, v.F);
                        flyoutsShown++;
                        if (v.F == Flyout.FullLeftOpen) openFlyouts.Add(flyout);
                        else flyout.Close();
                    }
                    bool painted = ShowWindowAndWait(ctx, area, v.P, out long ms, out string? detail);
                    slowest[v] = Math.Max(slowest[v], ms);
                    if (!painted)
                    {
                        white[v]++;
                        whiteByRep[rep]++;
                        Log.Warn($"First-frame experiment: white window, flyout {v.F}, placement {v.P}, repetition {rep + 1}, {flyoutsShown} flyouts so far; {detail}.");
                    }
                    foreach (var w in openFlyouts) w.Close();
                    openFlyouts.Clear();
                }
            }
        }
        finally
        {
            foreach (var w in openFlyouts) w.Close();
            backdrop.Close();
            ctx.DoEvents();
        }

        int total = 0;
        foreach (var v in variants)
        {
            total += white[v];
            ctx.Note($"flyout {v.F}, placement {v.P}: {white[v]}/{Repetitions} white, slowest painted {slowest[v]} ms.");
        }
        ctx.Note("White windows per repetition (1.." + Repetitions + "): " + string.Join(" ", whiteByRep) + $"; {flyoutsShown} flyouts shown in total.");
        ctx.Check(total == 0, $"every window presents its first frame within 2 s ({total} of {variants.Count * Repetitions} stayed white)");
    }

    private static Window ShowFlyout(SelfTestContext ctx, RectI area, Flyout kind)
    {
        var root = new Border { Child = new TextBlock { Text = "Flyout " + kind }, Width = 240, Height = 80 };
        root.SetResourceReference(FrameworkElement.StyleProperty, "FlyoutStyle");
        var flyout = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            Topmost = true, Background = Brushes.Transparent, SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.Manual, Content = root,
            Left = WindowUtil.ToDip(area.X + 620, Monitors.Primary.Scale), Top = WindowUtil.ToDip(area.Y + 60, Monitors.Primary.Scale),
        };
        switch (kind)
        {
            case Flyout.Full:
            case Flyout.FullLeftOpen:
                ThemeManager.ApplyWindowChrome(flyout, isFlyout: true);
                break;
            case Flyout.BackdropOnly:
            case Flyout.ExtendOnly:
            case Flyout.TransparentTargetOnly:
                flyout.SourceInitialized += (_, _) =>
                {
                    var hwnd = new WindowInteropHelper(flyout).Handle;
                    if (kind == Flyout.BackdropOnly)
                        ThemeNative.TrySetAttribute(hwnd, ThemeNative.DWMWA_SYSTEMBACKDROP_TYPE, ThemeNative.DWMSBT_TRANSIENTWINDOW);
                    else if (kind == Flyout.ExtendOnly)
                    {
                        var margins = new ThemeNative.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                        ThemeNative.DwmExtendFrameIntoClientArea(hwnd, ref margins);
                    }
                    else if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is HwndTarget target)
                        target.BackgroundColor = Colors.Transparent;
                };
                break;
        }
        flyout.Show();
        ctx.PumpFor(TimeSpan.FromMilliseconds(120));
        return flyout;
    }

    private static bool ShowWindowAndWait(SelfTestContext ctx, RectI area, Placement placement, out long elapsedMs, out string? detail)
    {
        detail = null;
        var window = new FluentWindow
        {
            Title = "CrispShot first-frame test", Width = 420, Height = 240, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = new TextBlock { Text = "First frame", Margin = new Thickness(24) },
        };
        var requested = new RectI(area.X + 40, area.Y + 40, 420, 240);
        double scale = Monitors.Primary.Scale;
        switch (placement)
        {
            case Placement.SetBoundsBeforeShow:
                WindowUtil.SetBoundsPhysical(window, requested);
                break;
            case Placement.HandleOnlyBeforeShow:
                window.Left = WindowUtil.ToDip(requested.X, scale);
                window.Top = WindowUtil.ToDip(requested.Y, scale);
                WindowUtil.EnsureHandle(window);
                break;
            case Placement.SetBoundsInSourceInitialized:
                window.SourceInitialized += (_, _) => WindowUtil.SetBoundsPhysical(window, requested);
                break;
            default:
                window.Left = WindowUtil.ToDip(requested.X, scale);
                window.Top = WindowUtil.ToDip(requested.Y, scale);
                break;
        }
        bool contentRendered = false;
        window.ContentRendered += (_, _) => contentRendered = true;
        try
        {
            var sw = Stopwatch.StartNew();
            window.Show();
            if (placement == Placement.SetBoundsAfterShow) WindowUtil.SetBoundsPhysical(window, requested);
            var bounds = WindowUtil.GetBoundsPhysical(window);
            var probe = new RectI(bounds.X + bounds.Width / 2, bounds.Y + 16, 1, 1);
            bool Painted() => TestWindows.Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), ThemeManager.GetColor("WindowBackgroundBrush"), 8);
            bool ok = ctx.WaitUntil(Painted, TimeSpan.FromSeconds(2));
            elapsedMs = sw.ElapsedMilliseconds;
            if (ok) return true;

            uint pixel = ScreenCapturer.Capture(probe).GetPixel(0, 0);
            bool rendered = contentRendered;
            // Recover (a resize makes it paint) so nothing white lingers on screen.
            WindowUtil.SetBoundsPhysical(window, new RectI(bounds.X, bounds.Y, bounds.Width + 1, bounds.Height));
            WindowUtil.SetBoundsPhysical(window, bounds);
            bool recovered = ctx.WaitUntil(Painted, TimeSpan.FromSeconds(1));
            detail = $"pixel #{pixel & 0xFFFFFF:X6}, ContentRendered {rendered}, bounds {bounds}, painted after a resize: {recovered}";
            return false;
        }
        finally
        {
            window.Close();
            ctx.DoEvents();
        }
    }
}
