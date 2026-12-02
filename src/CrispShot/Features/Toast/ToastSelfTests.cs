using System;
using System.IO;
using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Features.Overlay;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.SelfTest.Foundation;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Toast;

/// <summary>Toast cards in both themes (normal and hovered), placement, stacking, the close
/// timer and its hover pause, the drag-out file and the Recycle Bin delete.</summary>
[SelfTestTimeout(150)]
internal sealed class ToastSelfTest : ISelfTest
{
    public string Name => "Toast.Windows";

    public void Run(SelfTestContext ctx)
    {
        if (!(ctx.Services.Toasts is ToastService service))
        {
            ctx.Skip("The toast service is not active.");
            return;
        }
        var previous = ThemeManager.Preference;
        try
        {
            foreach (bool dark in new[] { true, false })
            {
                ThemeManager.SetPreference(dark);
                ctx.DoEvents();
                Snapshots(ctx, service, dark ? "dark" : "light");
                OnScreen(ctx, service, dark ? "dark" : "light");
            }
        }
        finally
        {
            ThemeManager.SetPreference(previous);
            foreach (var t in service.Open.ToList()) t.Close();
        }
        Timer(ctx, service);
        DragFile(ctx);
        Recycle(ctx);
    }

    private static CaptureResult SampleCapture(SelfTestContext ctx, bool saved)
    {
        var bounds = new RectI(0, 0, 1280, 720);
        var image = OverlayScenes.Desktop(bounds, new[] { new RectI(120, 80, 700, 480), new RectI(600, 260, 560, 380) });
        var primary = Monitors.Primary.Bounds;
        var capture = new CaptureResult(image, CaptureKind.Region, new RectI(primary.X + 40, primary.Y + 40, 1280, 720));
        if (saved)
        {
            string path = Path.Combine(ctx.WorkDir, "saved-capture.png");
            ImageCodec.SavePng(image, path);
            capture.SavedPath = path;
        }
        return capture;
    }

    private static void Snapshots(SelfTestContext ctx, ToastService service, string theme)
    {
        var monitor = Monitors.Primary;
        var capture = service.BuildCapture(SampleCapture(ctx, saved: true));
        service.Present(capture, monitor);
        ctx.PumpFor(TimeSpan.FromMilliseconds(400));
        ctx.SaveSnapshot("toast-capture-" + theme, capture.Card);
        var bounds = WindowUtil.GetBoundsPhysical(capture);
        ctx.Check(monitor.WorkArea.Contains(bounds), "the toast lies inside the work area (" + theme + ")");
        int margin = WindowUtil.ToPhysical(12, monitor.Scale);
        ctx.Check(Math.Abs(monitor.WorkArea.Right - margin - bounds.Right) <= 1 && Math.Abs(monitor.WorkArea.Bottom - margin - bounds.Bottom) <= 1,
            "the newest toast sits at the bottom-right of the work area");
        ctx.Check(!capture.ActionsVisible && capture.TimerRunning, "actions are hidden and the close timer runs before hover");
        capture.SetHover(true);
        ctx.DoEvents();
        ctx.Check(capture.ActionsVisible && !capture.TimerRunning, "hover shows the actions and pauses the close timer");
        ctx.SaveSnapshot("toast-capture-hover-" + theme, capture.Card);
        capture.SetHover(false);
        ctx.Check(capture.TimerRunning, "leaving the toast restarts the close timer");

        string file = Path.Combine(ctx.WorkDir, "Recording " + theme + ".mp4");
        File.WriteAllBytes(file, new byte[64]);
        var fileToast = service.BuildFile(file, null, "Recording saved");
        service.Present(fileToast, monitor);
        fileToast.SetHover(true);
        ctx.PumpFor(TimeSpan.FromMilliseconds(250));
        ctx.SaveSnapshot("toast-file-hover-" + theme, fileToast.Card);
        var stacked = WindowUtil.GetBoundsPhysical(capture);
        ctx.Check(stacked.Bottom < WindowUtil.GetBoundsPhysical(fileToast).Top, "older toasts move up above the newest");

        var info = service.BuildMessage("Colour copied", "#1A2B3C is on the clipboard.", ToastKind.Success);
        service.Present(info, monitor);
        var error = service.BuildMessage("Could not save the screenshot",
            "The captures folder is not writable. Choose another folder in Settings.", ToastKind.Error);
        service.Present(error, monitor);
        ctx.PumpFor(TimeSpan.FromMilliseconds(250));
        ctx.SaveSnapshot("toast-message-success-" + theme, info.Card);
        ctx.SaveSnapshot("toast-message-error-" + theme, error.Card);
        ctx.Check(service.Open.Count == ToastService.MaxOpen, "at most three toasts are open (" + service.Open.Count + ")");
        ctx.Check(!service.Open.Contains(capture), "the oldest toast closed when a fourth one came");
        foreach (var t in service.Open.ToList()) t.Close();
        ctx.DoEvents();
    }

    /// <summary>What users see: the toasts captured from the screen over a known backdrop.</summary>
    private static void OnScreen(SelfTestContext ctx, ToastService service, string theme)
    {
        var monitor = Monitors.Primary;
        var work = monitor.WorkArea;
        var backdropRect = RectI.FromLTRB(Math.Max(work.X, work.Right - 760), Math.Max(work.Y, work.Bottom - 760), work.Right, work.Bottom);
        var backdrop = TestWindows.ShowSolid(ctx, backdropRect, ScreenShots.Backdrop, topmost: false);
        try
        {
            var capture = service.BuildCapture(SampleCapture(ctx, saved: true));
            service.Present(capture, monitor);
            TestWindows.PlaceBehind(ctx, backdrop, capture);
            ScreenShots.Capture(ctx, "toast-screen-capture-" + theme, true, capture);
            capture.SetHover(true);
            ctx.DoEvents();
            ScreenShots.Capture(ctx, "toast-screen-capture-hover-" + theme, true, capture);

            // Excluded from capture: with the exclusion in place the screen shows the backdrop.
            var bounds = WindowUtil.GetBoundsPhysical(capture);
            ctx.PumpFor(TimeSpan.FromMilliseconds(100));
            uint hidden = ScreenCapturer.Capture(new RectI(bounds.X + bounds.Width / 2, bounds.Bottom - 3, 1, 1)).GetPixel(0, 0);
            if (Environment.OSVersion.Version.Build >= 19041)
                ctx.Check(ScreenShots.Near(hidden, ScreenShots.BackdropArgb, 8), "toasts do not appear in screen captures (" + ScreenShots.Hex(hidden) + ")");
            capture.SetHover(false);

            string file = Path.Combine(ctx.WorkDir, "Recording screen " + theme + ".mp4");
            File.WriteAllBytes(file, new byte[64]);
            var fileToast = service.BuildFile(file, null, "Recording saved");
            service.Present(fileToast, monitor);
            fileToast.SetHover(true);
            var message = service.BuildMessage("Could not save the screenshot",
                "The captures folder is not writable. Choose another folder in Settings.", ToastKind.Error);
            service.Present(message, monitor);
            ScreenShots.Capture(ctx, "toast-screen-stack-" + theme, true, capture, fileToast, message);
        }
        finally
        {
            foreach (var t in service.Open.ToList()) t.Close();
            backdrop.Close();
            ctx.DoEvents();
        }
    }

    private static void Timer(SelfTestContext ctx, ToastService service)
    {
        var settings = ctx.Services.Settings.Toast;
        int duration = settings.DurationSeconds;
        settings.DurationSeconds = 1;
        try
        {
            service.ShowMessage("Closes by itself", "This toast closes after one second.");
            ctx.Check(service.Open.Count == 1, "ShowMessage opens a toast");
            ctx.Check(ctx.WaitUntil(() => service.Open.Count == 0, TimeSpan.FromSeconds(4)), "the toast closes after its duration");

            service.ShowCapture(SampleCapture(ctx, saved: false));
            var toast = service.Open.Single();
            toast.SetHover(true);
            ctx.PumpFor(TimeSpan.FromSeconds(1.8));
            ctx.Check(toast.IsVisible, "a hovered toast stays open");
            toast.SetHover(false);
            ctx.Check(ctx.WaitUntil(() => service.Open.Count == 0, TimeSpan.FromSeconds(4)), "it closes once the pointer leaves");
        }
        finally
        {
            settings.DurationSeconds = duration;
            foreach (var t in service.Open.ToList()) t.Close();
        }
    }

    private static void DragFile(SelfTestContext ctx)
    {
        var capture = SampleCapture(ctx, saved: false);
        string temp = ToastService.FileForDrag(capture);
        ctx.Check(File.Exists(temp) && temp.StartsWith(Paths.TempDir, StringComparison.OrdinalIgnoreCase),
            "an unsaved capture is written to a temp PNG for dragging");
        if (File.Exists(temp))
        {
            var loaded = ImageCodec.Load(temp);
            ctx.Check(ImageOps.ImagesEqual(loaded, capture.Image), "the dragged file holds the capture");
            File.Delete(temp);
        }
        var saved = SampleCapture(ctx, saved: true);
        ctx.Check(ToastService.FileForDrag(saved) == saved.SavedPath, "a saved capture drags its saved file");
    }

    private static void Recycle(SelfTestContext ctx)
    {
        string file = Path.Combine(ctx.WorkDir, "delete-me.txt");
        File.WriteAllText(file, "test");
        try
        {
            RecycleBin.Recycle(file);
            ctx.Check(!File.Exists(file), "Delete moves the file to the Recycle Bin");
        }
        catch (IOException ex)
        {
            ctx.Check(false, "Delete failed: " + ex.Message);
        }
    }
}
