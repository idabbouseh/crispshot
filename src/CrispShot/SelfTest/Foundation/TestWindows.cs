using System.Windows;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Platform;

namespace CrispShot.SelfTest.Foundation;

/// <summary>Helpers shared by the foundation self-tests.</summary>
internal static class TestWindows
{
    /// <summary>A borderless window filled with one colour, placed in physical pixels.</summary>
    public static Window ShowSolid(SelfTestContext ctx, RectI bounds, Color color, bool topmost = true)
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = topmost,
            AllowsTransparency = false,
            Background = new SolidColorBrush(color),
            Width = 10,
            Height = 10,
            Left = 0,
            Top = 0,
        };
        WindowUtil.SetBoundsPhysical(window, bounds, topmost);
        // No show animation: the window must be fully on screen when the test captures it.
        Features.Home.HomeNative.DisableTransitions(new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle());
        window.Show();
        WindowUtil.SetBoundsPhysical(window, bounds, topmost);
        ctx.DoEvents();
        // Give DWM a few frames to compose the window before it is captured.
        ctx.PumpFor(System.TimeSpan.FromMilliseconds(300));
        // The self-test is not the foreground app on CI (the runner's console is), so Windows may
        // leave a new window below that app's windows. Raise it until the screen shows it.
        var probe = new RectI(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2, 1, 1);
        bool onScreen = ctx.WaitUntil(() =>
        {
            if (Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), color)) return true;
            Raise(window);
            return false;
        }, System.TimeSpan.FromSeconds(3));
        if (!onScreen) ctx.Note("A test backdrop did not show on screen within 3 s.");
        return window;
    }

    /// <summary>Puts the window at the top of its band (topmost or not) without activating it.</summary>
    private static void Raise(Window window)
    {
        bool topmost = window.Topmost;
        window.Topmost = !topmost;
        window.Topmost = topmost;
    }

    /// <summary>A rectangle centred on the primary monitor's work area.</summary>
    public static RectI CentredRect(int width, int height)
    {
        var work = Monitors.Primary.WorkArea;
        return new RectI(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height);
    }

    public static bool Near(uint argb, Color c, int tolerance = 6) =>
        System.Math.Abs((int)((argb >> 16) & 0xFF) - c.R) <= tolerance &&
        System.Math.Abs((int)((argb >> 8) & 0xFF) - c.G) <= tolerance &&
        System.Math.Abs((int)(argb & 0xFF) - c.B) <= tolerance;
}
