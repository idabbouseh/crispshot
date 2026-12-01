using System;
using System.Windows;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Platform;
using CrispShot.SelfTest;

namespace CrispShot.Features.Ocr;

/// <summary>Self-test helper: what users see of a shown flyout, captured from the screen.</summary>
internal static class FlyoutScreenshots
{
    /// <summary>Waits until the window shows its first frame (a fresh WPF window is plain white
    /// until then, and every flyout has some dark pixels: text, or a dark card), then captures its
    /// bounds plus a 24 px margin and saves the snapshot. Returns the capture.</summary>
    public static PixelBuffer? CaptureShown(SelfTestContext ctx, Window window, string name)
    {
        var bounds = WindowUtil.GetBoundsPhysical(window);
        bool painted = ctx.WaitUntil(() => DarkShare(ScreenCapturer.Capture(bounds)) > 0.005, TimeSpan.FromSeconds(5));
        ctx.Check(painted, name + ": the window painted within 5 s");
        if (!painted) return null;
        ctx.PumpFor(TimeSpan.FromMilliseconds(100));
        var shot = ScreenCapturer.Capture(bounds.Inflate(24, 24).Intersect(Monitors.VirtualScreen));
        ctx.SaveSnapshot(name, shot);
        return shot;
    }

    private static double DarkShare(PixelBuffer image)
    {
        int dark = 0, n = 0;
        var d = image.Data;
        for (int i = 0; i < d.Length; i += 4 * 3, n++)
        {
            int luma = (d[i] * 11 + d[i + 1] * 59 + d[i + 2] * 30) / 100;
            if (luma < 160) dark++;
        }
        return n == 0 ? 0 : dark / (double)n;
    }

    /// <summary>A plain backdrop behind the area, so the screenshot does not show the desktop.</summary>
    public static Window ShowBackdrop(SelfTestContext ctx, RectI area, bool dark) =>
        SelfTest.Foundation.TestWindows.ShowSolid(ctx, area.Intersect(Monitors.Primary.WorkArea),
            dark ? System.Windows.Media.Color.FromRgb(0x3A, 0x4A, 0x5A) : System.Windows.Media.Color.FromRgb(0xC8, 0xD4, 0xE0), topmost: false);
}
