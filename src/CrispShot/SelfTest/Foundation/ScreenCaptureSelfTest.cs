using System;
using System.Linq;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Platform;

namespace CrispShot.SelfTest.Foundation;

/// <summary>Monitors, virtual-screen capture, and pixel-exact placement of a window in physical pixels.</summary>
internal sealed class ScreenCaptureSelfTest : ISelfTest
{
    public string Name => "Foundation.ScreenCapture";

    public void Run(SelfTestContext ctx)
    {
        var monitors = Monitors.All();
        ctx.Note(monitors.Count + " monitor(s); virtual screen " + Monitors.VirtualScreen + ".");
        foreach (var m in monitors) ctx.Note("Monitor " + m);
        ctx.Check(monitors.Count(m => m.IsPrimary) == 1, "exactly one primary monitor");
        ctx.Check(monitors.All(m => m.Dpi >= 96 && !m.Bounds.IsEmpty && m.Bounds.Contains(m.WorkArea)), "monitor bounds, work area and DPI are sane");
        ctx.Check(monitors.All(m => Monitors.VirtualScreen.Contains(m.Bounds)), "virtual screen contains every monitor");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var full = ScreenCapturer.CaptureVirtualScreen();
        ctx.Note("Virtual screen captured in " + sw.ElapsedMilliseconds + " ms.");
        ctx.Check(full.Size == Monitors.VirtualScreen.Size, "virtual-screen capture has the virtual-screen size");
        bool opaque = true;
        for (int i = 3; i < full.Data.Length; i += 4 * 997) opaque &= full.Data[i] == 255;
        ctx.Check(opaque, "captured pixels are opaque");

        var color = Color.FromRgb(0xE0, 0x10, 0xC0);
        var rect = TestWindows.CentredRect(301, 203);
        var window = TestWindows.ShowSolid(ctx, rect, color);
        try
        {
            var placed = WindowUtil.GetBoundsPhysical(window);
            ctx.Note("Requested window bounds " + rect + ", actual " + placed + ", scale " + WindowUtil.GetScale(window) + ".");
            ctx.Check(placed == rect, "window placed at exact physical-pixel bounds");

            var shot = ScreenCapturer.Capture(rect);
            ctx.SaveSnapshot("foundation-capture-window", shot);
            int matching = 0;
            for (int y = 0; y < shot.Height; y++)
                for (int x = 0; x < shot.Width; x++)
                    if (TestWindows.Near(shot.GetPixel(x, y), color)) matching++;
            double ratio = matching / (double)(shot.Width * shot.Height);
            ctx.Note("Test-window colour fills " + (ratio * 100).ToString("0.0") + "% of the captured rectangle.");
            ctx.Check(ratio > 0.98, "capture of the window rectangle shows the window colour (DPI-correct coordinates)");

            var withCursor = ScreenCapturer.Capture(rect, includeCursor: true);
            ctx.Check(withCursor.Size == rect.Size, "capture with cursor has the requested size");
        }
        finally
        {
            window.Close();
        }

        var negative = monitors.FirstOrDefault(m => m.Bounds.X < 0 || m.Bounds.Y < 0);
        if (negative != null)
        {
            var part = ScreenCapturer.Capture(new RectI(negative.Bounds.X, negative.Bounds.Y, 64, 64));
            ctx.Check(part.Width == 64, "capture at negative coordinates works");
        }
        else ctx.Note("No monitor at negative coordinates; that path was not exercised.");
    }
}
