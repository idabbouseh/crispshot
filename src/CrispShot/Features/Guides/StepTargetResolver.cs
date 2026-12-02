using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Automation;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Imaging;
using CrispShot.Features.Ocr;
using CrispShot.Platform;

namespace CrispShot.Features.Guides;

/// <summary>
/// Finds the name and kind of the control under a click (GUIDE-BUILDER section 4): UI Automation
/// first, then OCR of a small area of the step image around the click. Runs on a worker thread.
/// Names, window titles and recognised text are never logged.
/// </summary>
internal static class StepTargetResolver
{
    public static readonly TimeSpan AutomationTimeout = TimeSpan.FromMilliseconds(400);

    /// <summary>OCR looks at this much of the image around the click, in pixels.</summary>
    public static readonly SizeI OcrArea = new SizeI(360, 120);

    /// <summary>How far from the click a recognised word may be, in pixels.</summary>
    public const double OcrReach = 48;

    /// <summary>Fills in <paramref name="target"/>'s kind and name. <paramref name="image"/> is the
    /// step image and <paramref name="clickInImage"/> the click in its pixels (null when outside).</summary>
    public static void Resolve(ClickTarget target, PointI screenPoint, PixelBuffer? image, PointI? clickInImage)
    {
        var chosen = FromAutomation(screenPoint);
        if (chosen is { } c)
        {
            target.Kind = c.Kind;
            target.Name = c.Name;
            return;
        }
        if (image == null || clickInImage == null) return;
        string word = FromOcr(image, clickInImage.Value);
        if (word.Length == 0) return;
        target.Kind = TargetKind.Unknown;
        target.Name = word;
    }

    /// <summary>The first UI Automation call in a process loads and connects the client, which can
    /// take longer than <see cref="AutomationTimeout"/>; making it once when click capture starts
    /// keeps the first step's title from falling back to OCR.</summary>
    public static void WarmUp(PointI p) => Task.Run(() =>
    {
        try
        {
            AutomationElement.FromPoint(new System.Windows.Point(p.X, p.Y));
        }
        catch (Exception ex)
        {
            Log.Info("UI Automation warm-up failed (" + ex.GetType().Name + ").");
        }
    });

    private static (TargetKind Kind, string Name)? FromAutomation(PointI p)
    {
        // A dedicated task so a hung target app cannot hold the step beyond the timeout; the
        // abandoned call finishes (or fails) on its own.
        var task = Task.Run(() => Chain(p));
        try
        {
            if (!task.Wait(AutomationTimeout))
            {
                Log.Info("UI Automation did not answer within " + AutomationTimeout.TotalMilliseconds + " ms; trying OCR.");
                return null;
            }
            return ClickTargetChooser.Choose(task.Result);
        }
        catch (AggregateException ex)
        {
            Log.Info("UI Automation could not describe the click (" + ex.InnerException?.GetType().Name + ").");
            return null;
        }
    }

    private static List<UiaNode> Chain(PointI p)
    {
        var nodes = new List<UiaNode>();
        // The process is per-monitor DPI aware, so UI Automation takes physical pixels.
        var element = AutomationElement.FromPoint(new System.Windows.Point(p.X, p.Y));
        var walker = TreeWalker.ControlViewWalker;
        var root = AutomationElement.RootElement;
        try
        {
            while (element != null && nodes.Count < ClickTargetChooser.MaxDepth && !Automation.Compare(element, root))
            {
                var info = element.Current;
                nodes.Add(new UiaNode(info.ControlType?.ProgrammaticName ?? "", info.Name ?? ""));
                element = walker.GetParent(element);
            }
        }
        catch (ElementNotAvailableException)
        {
            // The control went away while walking up (the click closed it); use what was read.
        }
        return nodes;
    }

    private static string FromOcr(PixelBuffer image, PointI click)
    {
        if (WindowsOcr.UnavailableReason != null) return "";
        var area = new RectI(click.X - OcrArea.Width / 2, click.Y - OcrArea.Height / 2, OcrArea.Width, OcrArea.Height)
            .Intersect(new RectI(0, 0, image.Width, image.Height));
        if (area.Width < 8 || area.Height < 8) return "";
        try
        {
            var outcome = WindowsOcr.Recognize(image.Crop(area), null, upscale: true);
            return OcrNearest.Pick(outcome.Lines, click.X - area.X, click.Y - area.Y, OcrReach);
        }
        catch (OcrException ex)
        {
            Log.Info("OCR could not describe the click (" + ex.Kind + ").");
            return "";
        }
    }
}
