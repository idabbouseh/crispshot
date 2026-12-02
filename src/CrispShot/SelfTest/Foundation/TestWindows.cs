using System.Linq;
using System.Windows;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Platform;

namespace CrispShot.SelfTest.Foundation;

/// <summary>Helpers shared by the foundation self-tests.</summary>
internal static class TestWindows
{
    private const uint PlaceFlags = Native.NativeConstants.SWP_NOMOVE | Native.NativeConstants.SWP_NOSIZE | Native.NativeConstants.SWP_NOACTIVATE;
    private static readonly System.IntPtr HwndTop = System.IntPtr.Zero;

    /// <summary>
    /// A borderless window filled with one colour, placed in physical pixels. Its place in the
    /// z-order is set directly, never through activation (on CI another app owns the foreground):
    /// with <paramref name="subject"/>, directly beneath that window (and topmost when it is);
    /// otherwise at the top of the topmost band, or of the normal band when
    /// <paramref name="topmost"/> is false (call <see cref="PlaceBehind"/> once the subject exists).
    /// A window that does not show on screen is a failure: the desktop could not be controlled.
    /// It is shown activated as usual: on a desktop whose windows were minimised (CI), a window
    /// shown without activation can stay off the screen.
    /// </summary>
    public static Window ShowSolid(SelfTestContext ctx, RectI bounds, Color color, bool topmost = true, Window? subject = null)
    {
        if (subject != null) topmost = subject.Topmost;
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
        if (subject != null) PlaceBehind(ctx, window, subject);
        else
        {
            Native.User32.SetWindowPos(Handle(window), topmost ? Native.NativeConstants.HWND_TOPMOST : HwndTop, 0, 0, 0, 0, PlaceFlags);
            Confirm(ctx, window, bounds, color, new PointI(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
        }
        return window;
    }

    /// <summary>Puts <paramref name="backdrop"/> directly beneath <paramref name="subject"/> in the
    /// z-order (in the topmost band when the subject is topmost) and confirms that a part of it
    /// outside the subject shows on screen.</summary>
    public static void PlaceBehind(SelfTestContext ctx, Window backdrop, Window subject)
    {
        System.IntPtr target = Handle(subject);
        bool topmost = (Native.User32.GetWindowLong(target, Native.NativeConstants.GWL_EXSTYLE) & Native.NativeConstants.WS_EX_TOPMOST) != 0;
        if (backdrop.Topmost != topmost) backdrop.Topmost = topmost;
        Native.User32.SetWindowPos(Handle(backdrop), target, 0, 0, 0, 0, PlaceFlags);
        var bounds = WindowUtil.GetBoundsPhysical(backdrop);
        var covered = WindowUtil.GetBoundsPhysical(subject);
        var probe = new[]
        {
            new PointI(bounds.X + 3, bounds.Y + 3), new PointI(bounds.Right - 4, bounds.Y + 3),
            new PointI(bounds.X + 3, bounds.Bottom - 4), new PointI(bounds.Right - 4, bounds.Bottom - 4),
        }.FirstOrDefault(p => !covered.Contains(p));
        var color = backdrop.Background is SolidColorBrush b ? b.Color : Colors.Transparent;
        Confirm(ctx, backdrop, bounds, color, probe);
    }

    private static void Confirm(SelfTestContext ctx, Window window, RectI bounds, Color color, PointI probe)
    {
        ctx.DoEvents();
        bool onScreen = ctx.WaitUntil(() => Near(ScreenCapturer.Capture(new RectI(probe.X, probe.Y, 1, 1)).GetPixel(0, 0), color), System.TimeSpan.FromSeconds(3));
        ctx.Check(onScreen, "the desktop could not be controlled: the test window at " + bounds + " does not show on screen");
    }

    private static System.IntPtr Handle(Window w) => new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle();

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
