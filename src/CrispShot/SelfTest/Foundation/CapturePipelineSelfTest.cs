using System;
using System.IO;
using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.SelfTest.Foundation;

/// <summary>The after-capture pipeline (PLAN 5.3) with the real services: clipboard, save, busy guard.</summary>
internal sealed class CapturePipelineSelfTest : ISelfTest
{
    public string Name => "Foundation.CapturePipeline";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var capture = services.Settings.Capture;
        bool oldToast = capture.ShowToast;
        capture.ShowToast = false;
        try
        {
            var image = TestImages.Pattern(320, 200);
            var result = new CaptureResult(image, CaptureKind.Region, new RectI(0, 0, 320, 200));
            services.Capture.Complete(result);
            var fromClipboard = ClipboardService.GetImage();
            ctx.Check(fromClipboard != null && ImageOps.ImagesEqual(image, fromClipboard), "Complete copies the image to the clipboard");
            ctx.Require(ctx.WaitUntil(() => result.WhenSaved.IsCompleted, TimeSpan.FromSeconds(10)), "the save finishes");
            string? path = result.WhenSaved.Result;
            ctx.Require(path != null && File.Exists(path), "the capture is saved");
            ctx.Check(path!.StartsWith(Paths.ResolveCaptureFolder(capture), StringComparison.OrdinalIgnoreCase), "saved in the captures folder");
            ctx.Check(ImageOps.ImagesEqual(image, ImageCodec.Load(path)), "the saved PNG matches the capture");
            ctx.Note("Saved as " + Path.GetFileName(path));

            var second = new CaptureResult(image, CaptureKind.Region, new RectI(0, 0, 320, 200)) { Timestamp = result.Timestamp };
            var third = new CaptureResult(image, CaptureKind.Region, new RectI(0, 0, 320, 200)) { Timestamp = result.Timestamp };
            services.Capture.Complete(second);
            services.Capture.Complete(third);
            ctx.WaitUntil(() => second.WhenSaved.IsCompleted && third.WhenSaved.IsCompleted, TimeSpan.FromSeconds(10));
            var paths = new[] { path, second.WhenSaved.Result, third.WhenSaved.Result };
            ctx.Check(paths.All(p => p != null) && paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 3,
                "captures in the same second get distinct file names");

            using (services.Capture.EnterBusy("self-test"))
            {
                ctx.Check(services.Capture.IsBusy, "EnterBusy marks the coordinator busy");
            }
            ctx.Check(!services.Capture.IsBusy, "disposing the token releases it");
            ctx.Check(services.Capture.AvailableModes.Contains(SelectionMode.Capture), "Capture mode is always available");
            ctx.Note("Available modes: " + string.Join(", ", services.Capture.AvailableModes));
        }
        finally
        {
            capture.ShowToast = oldToast;
        }
    }
}
