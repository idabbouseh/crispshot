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
        window.Show();
        WindowUtil.SetBoundsPhysical(window, bounds, topmost);
        ctx.DoEvents();
        // Give DWM a few frames to compose the window before it is captured.
        ctx.PumpFor(System.TimeSpan.FromMilliseconds(300));
        return window;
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
