using System;
using System.Collections.Generic;
using System.Windows;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Features.Overlay;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.SelfTest.Foundation;
using CrispShot.Features.Toast;
using CrispShot.Themes;

namespace CrispShot.Features.Pin;

/// <summary>The pin window in both themes: pixel-exact 1:1 display, zoom around the pointer,
/// copy, the context menu, and closing.</summary>
[SelfTestTimeout(120)]
internal sealed class PinSelfTest : ISelfTest
{
    public string Name => "Pin.Window";

    public void Run(SelfTestContext ctx)
    {
        if (!(ctx.Services.Pins is PinService service))
        {
            ctx.Skip("The pin service is not active.");
            return;
        }
        var image = OverlayScenes.Desktop(new RectI(0, 0, 320, 200), new[] { new RectI(20, 20, 200, 140), new RectI(150, 60, 150, 120) });
        // A one-pixel checker in a corner makes any resampling visible.
        for (int y = 170; y < 196; y++)
            for (int x = 280; x < 316; x++)
                image.SetPixel(x, y, ((x + y) & 1) == 0 ? 0xFF000000 : 0xFFFFFFFF);

        var previous = ThemeManager.Preference;
        var backdrops = new List<Window>();
        bool first = true;
        try
        {
            foreach (bool dark in new[] { true, false })
            {
                ThemeManager.SetPreference(dark);
                ctx.DoEvents();
                string theme = dark ? "dark" : "light";
                var work = Monitors.Primary.WorkArea;
                var at = new PointI(work.X + 120, work.Y + 120);
                var backdrop = TestWindows.ShowSolid(ctx, new RectI(work.X + 40, work.Y + 40, image.Width + 160, image.Height + 160),
                    ScreenShots.Backdrop, topmost: false);
                backdrops.Add(backdrop);
                var pin = service.PinWindow(image, at);
                TestWindows.PlaceBehind(ctx, backdrop, pin);
                ScreenShots.Capture(ctx, "pin-screen-" + theme, false, pin);
                ctx.Check(pin.ImageBounds == new RectI(at.X, at.Y, image.Width, image.Height),
                    "the image sits where it was pinned at its pixel size (" + pin.ImageBounds + ")");
                var onScreen = ctx.Services.Capture.CaptureScreen(pin.ImageBounds);
                int differing = onScreen.Width == image.Width && onScreen.Height == image.Height
                    ? ImageOps.CountDifferentPixels(onScreen, image, 2) : -1;
                ctx.Check(differing == 0, "the pin shows the image 1:1 on screen (" + differing + " pixels differ, " + theme + ")");
                ctx.SaveSnapshot("pin-" + theme, pin.Card);

                var menu = pin.ContextMenu;
                try
                {
                    menu.PlacementTarget = pin;
                    menu.IsOpen = true;
                    ctx.PumpFor(TimeSpan.FromMilliseconds(250));
                    ctx.SaveSnapshot("pin-menu-" + theme, menu);
                }
                finally
                {
                    menu.IsOpen = false;
                }

                pin.ZoomAt(1.25, pin.ImageBounds.Center);
                ctx.DoEvents();
                ctx.Check(Math.Abs(pin.Zoom - 1.25) < 1e-6 && pin.ImageBounds.Width == 400, "the wheel zooms by 25% (" + pin.ImageBounds.Width + ")");
                pin.ZoomAt(0.5, pin.ImageBounds.Center);
                ctx.Check(Math.Abs(pin.Zoom - 1) < 1e-6, "zooming out snaps to 100% on the way");
                ctx.SaveSnapshot("pin-zoom-chip-" + theme, pin.Card);

                if (first)
                {
                    pin.CopyToClipboard();
                    var copied = ClipboardService.GetImage();
                    ctx.Check(copied != null && ImageOps.ImagesEqual(copied, image), "Ctrl+C copies the pinned image");
                    first = false;
                }
                pin.Close();
                backdrop.Close();
                backdrops.Remove(backdrop);
                ctx.DoEvents();
                ctx.Check(service.Open.Count == 0, "closing removes the pin");
            }
        }
        finally
        {
            ThemeManager.SetPreference(previous);
            service.CloseAll();
            foreach (var b in backdrops) b.Close();
        }
    }
}
