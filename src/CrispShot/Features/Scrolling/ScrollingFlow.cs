using System;
using CrispShot.Core.Geometry;
using CrispShot.Core.Hotkeys;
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
        TemporaryHotkey? esc = null;
        try
        {
            var capture = new ScrollingCapture(region, services.Settings.Scrolling, driver, r => services.Capture.CaptureScreen(r, includeCursor: false));
            hud = new ScrollHud();
            var shownHud = hud;
            hud.StopRequested += capture.Stop;
            esc = RegisterEsc(services, () =>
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

    // Esc only while the capture runs; the HUD's Stop button is the fallback when it is taken.
    private static TemporaryHotkey? RegisterEsc(AppServices services, Action stop)
    {
        try
        {
            var esc = services.Hotkeys.RegisterTemporary("scrolling.stop", new HotkeyGesture(HotkeyModifiers.None, ScrollNative.VK_ESCAPE), stop);
            if (!esc.IsRegistered) Log.Warn("Esc could not be registered to stop the scrolling capture; the Stop button still works.");
            return esc;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not set up Esc for the scrolling capture.", ex);
            return null;
        }
    }
}
