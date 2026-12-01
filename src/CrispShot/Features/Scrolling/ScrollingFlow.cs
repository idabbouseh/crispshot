using System;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Scrolling;

/// <summary>
/// One scrolling capture from start to finish on the UI side: holds the coordinator busy, shows
/// the HUD, registers Esc, runs <see cref="ScrollingCapture"/> in the background and hands the
/// outcome to <c>finished</c> on the UI thread after cleaning up.
/// </summary>
internal static class ScrollingFlow
{
    public static ScrollingCapture Start(AppServices services, RectI region, IScrollDriver driver, Action<ScrollCaptureOutcome> finished)
    {
        if (services == null) throw new ArgumentNullException(nameof(services));
        if (finished == null) throw new ArgumentNullException(nameof(finished));
        var busy = services.Capture.EnterBusy("scrolling");
        ScrollHud? hud = null;
        EscapeHotkey? esc = null;
        try
        {
            var capture = new ScrollingCapture(region, services.Settings.Scrolling, driver, r => CaptureFrame(services, r));
            hud = new ScrollHud();
            var shownHud = hud;
            hud.StopRequested += capture.Stop;
            esc = EscapeHotkey.TryRegister(() =>
            {
                shownHud.SetFinishing();
                capture.Stop();
            });
            hud.SetEscAvailable(esc?.IsRegistered == true);
            capture.Progress += (frames, height) => services.Dispatcher.BeginInvoke(new Action(() => shownHud.SetProgress(frames, height)));
            hud.ShowNear(region);

            var registeredEsc = esc;
            capture.Start().ContinueWith(t => services.RunOnUi(() =>
            {
                registeredEsc?.Dispose();
                shownHud.Close();
                busy.Dispose();
                var outcome = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion
                    ? t.Result
                    : new ScrollCaptureOutcome(null, ScrollStopReason.Error, 0, 0, t.Exception?.GetBaseException().Message);
                finished(outcome);
            }));
            return capture;
        }
        catch
        {
            esc?.Dispose();
            hud?.Close();
            busy.Dispose();
            throw;
        }
    }

    // The cursor is parked over the page, so it is never drawn into frames, whatever the
    // IncludeCursor setting says (it would be stitched in over and over).
    private static PixelBuffer CaptureFrame(AppServices services, RectI rect)
    {
        if (!services.Settings.Capture.IncludeCursor) return services.Capture.CaptureScreen(rect);
        using (CaptureExclusion.HideFallbackWindows())
            return ScreenCapturer.Capture(rect, includeCursor: false);
    }
}
