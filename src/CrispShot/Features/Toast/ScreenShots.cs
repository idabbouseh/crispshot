using System;
using System.Windows;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Native;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.Themes;

namespace CrispShot.Features.Toast;

/// <summary>
/// Self-test helper: captures flyout windows (toasts, pins) from the screen, so snapshots show
/// what users see (frame, corners, background outside the rounded border) rather than a
/// rendered visual. Toasts are excluded from capture, so the exclusion is lifted meanwhile.
/// </summary>
internal static class ScreenShots
{
    /// <summary>The colour of the backdrop window placed behind flyouts in screen snapshots.</summary>
    public static readonly System.Windows.Media.Color Backdrop = System.Windows.Media.Color.FromRgb(0x5B, 0x7F, 0xA6);

    public static uint BackdropArgb => 0xFF000000 | (uint)Backdrop.R << 16 | (uint)Backdrop.G << 8 | Backdrop.B;

    public static string Hex(uint argb) => "#" + (argb & 0xFFFFFF).ToString("X6");

    public static bool Near(uint a, uint b, int tolerance) =>
        Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF)) <= tolerance &&
        Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF)) <= tolerance &&
        Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) <= tolerance;

    /// <summary>
    /// Waits until the windows' card background is on screen, then captures the union of their
    /// bounds plus 24 px and saves it. When <paramref name="excluded"/> is set the windows'
    /// capture exclusion is lifted for the shot and restored after.
    /// </summary>
    public static PixelBuffer Capture(SelfTestContext ctx, string name, bool excluded, params Window[] windows)
    {
        var union = RectI.Empty;
        foreach (var w in windows) union = union.Union(WindowUtil.GetBoundsPhysical(w));
        if (excluded)
        {
            foreach (var w in windows) SetExcluded(w, false);
        }
        try
        {
            var surface = ThemeManager.GetColor("SurfaceBrush");
            uint surfaceArgb = 0xFF000000 | (uint)surface.R << 16 | (uint)surface.G << 8 | surface.B;
            var last = WindowUtil.GetBoundsPhysical(windows[windows.Length - 1]);
            // Inside the card just above its bottom border: the flyout background.
            var probe = new RectI(last.X + last.Width / 2, last.Bottom - 3, 1, 1);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool painted = ctx.WaitUntil(() => Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), surfaceArgb, 24), TimeSpan.FromSeconds(5));
            uint seen = ScreenCapturer.Capture(probe).GetPixel(0, 0);
            ctx.Note(name + ": card background " + Hex(seen) + (painted ? " after " + sw.ElapsedMilliseconds + " ms" : " (expected about " + Hex(surfaceArgb) + " within 5 s; a DWM backdrop tints it)") + ".");
            ctx.Check((seen & 0xFFFFFF) != 0, name + ": the card background is not black");
            ctx.PumpFor(TimeSpan.FromMilliseconds(200));

            var area = union.Inflate(24, 24).Intersect(Monitors.VirtualScreen);
            var shot = ScreenCapturer.Capture(area);
            ctx.SaveSnapshot(name, shot);
            var first = WindowUtil.GetBoundsPhysical(windows[0]);
            int ox = first.X - area.X, oy = first.Y - area.Y;
            if (oy >= 8)
                ctx.Check(Near(shot.GetPixel(ox + first.Width / 2, oy - 8), BackdropArgb, 8), name + ": the backdrop shows just outside the card");
            ctx.Note(name + ": bounds " + first + ", top-left corner pixel " + Hex(shot.GetPixel(ox, oy)) +
                     " (backdrop " + Hex(BackdropArgb) + " there means rounded corners).");
            return shot;
        }
        finally
        {
            if (excluded)
            {
                foreach (var w in windows) SetExcluded(w, true);
            }
        }
    }

    /// <summary>Sets or lifts WDA_EXCLUDEFROMCAPTURE. Returns false when Windows refused.</summary>
    public static bool SetExcluded(Window window, bool excluded) =>
        User32.SetWindowDisplayAffinity(WindowUtil.EnsureHandle(window), excluded ? NativeConstants.WDA_EXCLUDEFROMCAPTURE : NativeConstants.WDA_NONE);
}
