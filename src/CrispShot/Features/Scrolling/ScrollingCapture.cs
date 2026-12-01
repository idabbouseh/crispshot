using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;
using CrispShot.Core.Stitching;
using CrispShot.Platform;

namespace CrispShot.Features.Scrolling;

internal enum ScrollStopReason
{
    /// <summary>The page stopped moving: the normal end.</summary>
    EndOfPage,
    /// <summary>The first scroll did not move anything.</summary>
    NothingMoved,
    Stopped,
    MaxFrames,
    MaxHeight,
    AlignmentFailed,
    Error,
}

internal sealed class ScrollCaptureOutcome
{
    public ScrollCaptureOutcome(PixelBuffer? image, ScrollStopReason reason, int frames, long elapsedMs, string? error)
    {
        Image = image;
        Reason = reason;
        Frames = frames;
        ElapsedMs = elapsedMs;
        Error = error;
    }

    public PixelBuffer? Image { get; }
    public ScrollStopReason Reason { get; }
    public int Frames { get; }
    public long ElapsedMs { get; }
    public string? Error { get; }
    /// <summary>Frames, units and steps per scroll, bands, crop and time, for logs and test notes.</summary>
    public string Detail { get; set; } = "";
    /// <summary>Columns cropped at the right edge as a scroll bar.</summary>
    public int CroppedColumns { get; set; }

    /// <summary>True when the capture ended before the bottom of the page for a reason the user
    /// should hear about.</summary>
    public bool StoppedEarly => Reason == ScrollStopReason.AlignmentFailed || Reason == ScrollStopReason.MaxFrames ||
                                Reason == ScrollStopReason.MaxHeight || Reason == ScrollStopReason.Error ||
                                Reason == ScrollStopReason.NothingMoved;

    public string Explanation => Reason switch
    {
        ScrollStopReason.NothingMoved => "The page did not scroll. Try \"Scroll with: Page down\" in settings. Windows that run as administrator ignore scrolling from other apps.",
        ScrollStopReason.MaxFrames => "It reached the maximum number of frames. You can raise it in settings.",
        ScrollStopReason.MaxHeight => "It reached the maximum height. You can raise it in settings.",
        ScrollStopReason.AlignmentFailed => "The page changed in a way that could not be stitched. What was captured so far was kept.",
        ScrollStopReason.Error => "Something went wrong while scrolling. What was captured so far was kept.",
        ScrollStopReason.Stopped => "Stopped.",
        _ => "Reached the end of the page.",
    };
}

/// <summary>
/// The capture, scroll, settle, align loop of PLAN 5.7 on a background thread. Frames come from
/// the capture function, the page is moved by the driver, and the stitcher builds the result.
/// <see cref="Progress"/> is raised on the capture thread.
/// </summary>
internal sealed class ScrollingCapture
{
    private const int PollMs = 25;
    private readonly RectI _region;
    private readonly ScrollingSettings _settings;
    private readonly IScrollDriver _driver;
    private readonly Func<RectI, PixelBuffer> _capture;
    private readonly StitchOptions _options;
    private readonly System.Collections.Generic.List<int> _units = new System.Collections.Generic.List<int>();
    private volatile bool _stop;

    public ScrollingCapture(RectI region, ScrollingSettings settings, IScrollDriver driver, Func<RectI, PixelBuffer> capture)
    {
        if (region.IsEmpty) throw new ArgumentException("The region is empty.", nameof(region));
        _region = region;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _driver = driver ?? throw new ArgumentNullException(nameof(driver));
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        // Scroll bars get wider with the display scale (about 17 px at 100%, 34 px at 200%).
        double scale = Monitors.FromRect(region).Scale;
        _options = new StitchOptions { MaxHeightPx = settings.MaxHeightPx, ScrollbarStripPx = Math.Max(24, (int)Math.Ceiling(20 * scale)) };
    }

    /// <summary>Frames stitched so far and the current height in pixels.</summary>
    public event Action<int, int>? Progress;

    public bool StopRequested => _stop;

    public void Stop() => _stop = true;

    public Task<ScrollCaptureOutcome> Start() =>
        Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private ScrollCaptureOutcome Run()
    {
        var sw = Stopwatch.StartNew();
        var stitcher = new ScrollStitcher(_options);
        var reason = ScrollStopReason.EndOfPage;
        string? error = null;
        int settle = Math.Max(100, _settings.SettleTimeoutMs);
        try
        {
            _driver.Begin();
            // Let the parked cursor's hover effects settle before the first frame.
            var frame = WaitStill(_capture(_region), settle);
            stitcher.Add(frame);
            var hashes = Hash(frame);
            Progress?.Invoke(1, stitcher.Height);
            var planner = new ScrollStepPlanner(_driver.InitialUnits);
            int pendingUnits = 0;
            bool retried = false;
            while (true)
            {
                if (_stop) { reason = ScrollStopReason.Stopped; break; }
                if (stitcher.FramesUsed >= _settings.MaxFrames) { reason = ScrollStopReason.MaxFrames; break; }
                // After an unmoved step, try once more with one unit more: repeated content can look
                // unmoved when the step is a multiple of its period, and slow apps can miss a step.
                int units = _driver.Adaptive ? planner.Units + (retried ? 1 : 0) : _driver.InitialUnits;
                _driver.Scroll(units);
                pendingUnits += units;
                _units.Add(units);
                var next = WaitForMove(hashes, settle);
                if (_stop) { reason = ScrollStopReason.Stopped; break; }
                StitchStep step = default;
                if (next != null)
                {
                    int expected = planner.PixelsPerUnit > 0 ? (int)Math.Round(planner.PixelsPerUnit * pendingUnits) : 0;
                    step = stitcher.Add(next.Value.Frame, _driver.Adaptive ? expected : 0);
                    hashes = next.Value.Hashes;
                }
                if (next == null || step.Status == StitchStatus.NoMovement)
                {
                    if (!retried)
                    {
                        retried = true;
                        continue;
                    }
                    reason = stitcher.FramesUsed == 1 ? ScrollStopReason.NothingMoved : ScrollStopReason.EndOfPage;
                    break;
                }
                if (step.Status == StitchStatus.AlignmentFailed)
                {
                    Log.Warn("Scrolling capture: frame " + (stitcher.FramesUsed + 1) + " did not align (" + step.Alignment + ").");
                    reason = ScrollStopReason.AlignmentFailed;
                    break;
                }
                if (_driver.Adaptive) planner.Observe(pendingUnits, step.Alignment, stitcher.FrameHeight - stitcher.Bands.Top - stitcher.Bands.Bottom);
                pendingUnits = 0;
                retried = false;
                Progress?.Invoke(stitcher.FramesUsed, stitcher.Height);
                if (step.Status == StitchStatus.HeightLimit) { reason = ScrollStopReason.MaxHeight; break; }
            }
        }
        catch (Exception ex)
        {
            reason = ScrollStopReason.Error;
            error = ex.Message;
            Log.Error("Scrolling capture failed after " + stitcher.FramesUsed + " frame(s).", ex);
        }
        finally
        {
            try
            {
                _driver.End();
            }
            catch (Exception ex)
            {
                Log.Warn("Ending the scroll driver failed.", ex);
            }
        }

        PixelBuffer? image = null;
        try
        {
            if (stitcher.FramesUsed > 0) image = stitcher.Compose();
        }
        catch (Exception ex)
        {
            Log.Error("Composing the scrolling capture failed.", ex);
            reason = ScrollStopReason.Error;
            error ??= ex.Message;
        }
        string detail = stitcher.FramesUsed + " frame(s), units [" + string.Join(",", _units) + "], steps [" + string.Join(",", stitcher.Steps) +
                        "] px, bands " + stitcher.Bands + ", cropped " + stitcher.CroppedColumns + " px, " +
                        (image != null ? image.Width + "x" + image.Height : "no image") + ", " + sw.ElapsedMilliseconds + " ms";
        Log.Info("Scrolling capture: " + reason + ", " + detail + ".");
        return new ScrollCaptureOutcome(image, reason, stitcher.FramesUsed, sw.ElapsedMilliseconds, error)
        {
            Detail = detail,
            CroppedColumns = stitcher.CroppedColumns,
        };
    }

    private ulong[] Hash(PixelBuffer frame) => RowHasher.HashRows(frame, Math.Min(_options.ScrollbarStripPx, frame.Width / 4));

    // Waits until two successive captures agree, or the timeout; returns the latest capture.
    private PixelBuffer WaitStill(PixelBuffer frame, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        var hashes = Hash(frame);
        while (sw.ElapsedMilliseconds < timeoutMs && !_stop)
        {
            Thread.Sleep(PollMs);
            var next = _capture(_region);
            var nextHashes = Hash(next);
            if (RowHasher.SameRows(hashes, nextHashes)) return next;
            frame = next;
            hashes = nextHashes;
        }
        return frame;
    }

    // After a scroll: first wait for the page to start moving (slow apps react late), then for it
    // to stop. Null when nothing changed within the timeout.
    private (PixelBuffer Frame, ulong[] Hashes)? WaitForMove(ulong[] before, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (!_stop)
        {
            Thread.Sleep(PollMs);
            var frame = _capture(_region);
            var hashes = Hash(frame);
            if (!RowHasher.SameRows(before, hashes))
            {
                var still = WaitStill(frame, timeoutMs);
                return (still, Hash(still));
            }
            if (sw.ElapsedMilliseconds >= timeoutMs) return null;
        }
        return null;
    }
}
