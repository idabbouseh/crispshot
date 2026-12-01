using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using CrispShot.Core.Geometry;
using CrispShot.Core.Gif;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;
using CrispShot.Features.Recording.MediaFoundation;
using CrispShot.Platform;

namespace CrispShot.Features.Recording;

/// <summary>Settings snapshot for one recording.</summary>
internal sealed class RecordingOptions
{
    public RecordingFormat Format { get; set; } = RecordingFormat.Mp4;
    public int Mp4Fps { get; set; } = 30;
    public int GifFps { get; set; } = 15;
    public bool CaptureCursor { get; set; } = true;
    public RecordingQuality Quality { get; set; } = RecordingQuality.Normal;
    public TimeSpan MaxDuration { get; set; } = TimeSpan.FromMinutes(30);
    /// <summary>Recording stops when a watched folder's drive has less free space than this.</summary>
    public long MinFreeBytes { get; set; } = 200L * 1024 * 1024;

    public static RecordingOptions From(RecordingSettings s) => new RecordingOptions
    {
        Format = s.Format,
        Mp4Fps = s.Mp4Fps,
        GifFps = s.GifFps,
        CaptureCursor = s.CaptureCursor,
        Quality = s.Quality,
        MaxDuration = TimeSpan.FromMinutes(Math.Max(1, s.MaxDurationMinutes)),
    };
}

/// <summary>How a recording ended. <see cref="FilePath"/> is the finished temp file (null when
/// discarded or failed).</summary>
internal sealed class RecordingOutcome
{
    public string? FilePath { get; set; }
    public RecordingFormat Format { get; set; }
    public SizeI Size { get; set; }
    public TimeSpan Duration { get; set; }
    public int FramesCaptured { get; set; }
    public int FramesWritten { get; set; }
    /// <summary>Frames dropped because the encoder was behind.</summary>
    public int FramesDropped { get; set; }
    /// <summary>Grid slots missed because a grab came late.</summary>
    public long SlotsMissed { get; set; }
    /// <summary>Recording times of the late grabs that skipped slots (first few), for diagnosis.</summary>
    public List<TimeSpan> SlotsMissedAt { get; } = new List<TimeSpan>();
    /// <summary>Recording times of the first few frames dropped because the encoder was behind.</summary>
    public List<TimeSpan> FramesDroppedAt { get; } = new List<TimeSpan>();
    public string Encoder { get; set; } = "";
    /// <summary>Things the user should be told (scaling, MP4 fallback), plain English.</summary>
    public string? Note { get; set; }
    /// <summary>Why the recording stopped by itself (length limit, disk space), else null.</summary>
    public string? AutoStopReason { get; set; }
    public bool Discarded { get; set; }
    public Exception? Error { get; set; }
    /// <summary>A small copy of the first frame for the toast.</summary>
    public PixelBuffer? Thumbnail { get; set; }
}

/// <summary>
/// One recording's worker threads. The encoder thread (MTA, where Media Foundation lives) opens
/// the output, then starts the capture thread (MTA) and drains a bounded frame queue into the
/// sink. The capture thread grabs frames on the pacer's grid and drops them when the queue is
/// full. <see cref="Finished"/> is raised on the encoder thread when everything is closed.
/// </summary>
internal sealed class RecordingSession
{
    // Frames buffered between capture and encoder: enough to ride out an encoder stall of a few
    // hundred milliseconds on a busy machine, within a fixed memory budget (3 frames at 4K).
    private const long QueueBudgetBytes = 96L * 1024 * 1024;
    private static readonly TimeSpan DiskCheckInterval = TimeSpan.FromSeconds(2);

    private readonly RectI _region;
    private readonly RecordingOptions _options;
    private readonly string[] _watchedFolders;
    private readonly object _gate = new object();
    private readonly Stopwatch _clock = new Stopwatch();
    private readonly ManualResetEventSlim _stop = new ManualResetEventSlim(false);
    private FramePacer? _pacer;
    private FrameQueue? _queue;
    private volatile bool _discard;
    private volatile string? _autoStopReason;
    private Exception? _captureError;
    private TimeSpan _end;
    private int _framesCaptured;
    private readonly List<TimeSpan> _missedAt = new List<TimeSpan>();
    private readonly List<TimeSpan> _droppedAt = new List<TimeSpan>();
    private PixelBuffer? _thumbnail;
    private int _started;

    public RecordingSession(RectI region, RecordingOptions options, params string[] watchedFolders)
    {
        _region = region;
        _options = options;
        _watchedFolders = watchedFolders;
        RecordingLayout.Plan(region, options.Format); // throws for areas that are too small
    }

    /// <summary>Raised once, on a background thread.</summary>
    public event Action<RecordingOutcome>? Finished;

    public bool IsPaused
    {
        get { lock (_gate) return _pacer?.IsPaused ?? false; }
    }

    /// <summary>True once the first frame has been grabbed.</summary>
    public bool IsCapturing
    {
        get { lock (_gate) return _pacer?.IsStarted ?? false; }
    }

    /// <summary>Recorded time so far, pauses excluded. Thread-safe.</summary>
    public TimeSpan Elapsed
    {
        get { lock (_gate) return _pacer?.RecordedAt(_clock.Elapsed.Ticks) ?? TimeSpan.Zero; }
    }

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0) throw new InvalidOperationException("Already started.");
        _clock.Start();
        var thread = new Thread(EncoderThread) { IsBackground = true, Name = "RecordingEncoder" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    public void Pause()
    {
        lock (_gate) _pacer?.Pause(_clock.Elapsed.Ticks);
    }

    public void Resume()
    {
        lock (_gate) _pacer?.Resume(_clock.Elapsed.Ticks);
    }

    /// <summary>Ends the recording. Returns immediately; <see cref="Finished"/> follows.</summary>
    public void Stop(bool discard)
    {
        if (discard) _discard = true;
        _stop.Set();
    }

    private void EncoderThread()
    {
        var outcome = new RecordingOutcome();
        IFrameSink? sink = null;
        string? path = null;
        Thread? capture = null;
        try
        {
            sink = OpenSink(outcome, out path, out var plan, out int fps);
            outcome.Format = sink.Format;
            outcome.Size = sink.Size;
            outcome.Encoder = sink.Description;
            Log.Info("Recording " + _region + " as " + sink.Description + (plan.IsScaled ? " (scaled)" : "") + ".");

            int frameBytes = plan.Output.Width * plan.Output.Height * 4;
            var queue = new FrameQueue((int)Math.Max(3, Math.Min(8, QueueBudgetBytes / frameBytes)), frameBytes);
            lock (_gate)
            {
                _queue = queue;
                _pacer = new FramePacer(fps);
            }
            if (!_stop.IsSet)
            {
                capture = new Thread(() => CaptureThread(plan, queue)) { IsBackground = true, Name = "RecordingCapture", Priority = ThreadPriority.AboveNormal };
                capture.SetApartmentState(ApartmentState.MTA);
                capture.Start();
            }
            else queue.Complete();

            while (true)
            {
                if (!queue.TryTake(out var frame, TimeSpan.FromMilliseconds(200)))
                {
                    if (queue.IsDrained) break;
                    continue;
                }
                try
                {
                    if (outcome.Error == null && !_discard) sink.WriteFrame(frame.Data, frame.Timestamp);
                }
                catch (Exception ex)
                {
                    // Keep draining so the capture thread never blocks; stop it and report.
                    outcome.Error = ex;
                    _stop.Set();
                }
                finally
                {
                    queue.Return(frame.Data);
                }
            }
            capture?.Join();

            outcome.FramesCaptured = _framesCaptured;
            outcome.FramesDropped = queue.Dropped;
            lock (_gate)
            {
                outcome.SlotsMissed = _pacer?.SlotsDropped ?? 0;
                outcome.SlotsMissedAt.AddRange(_missedAt);
                outcome.FramesDroppedAt.AddRange(_droppedAt);
            }
            outcome.Duration = _end;
            outcome.AutoStopReason = _autoStopReason;
            outcome.Error ??= _captureError;
            outcome.Discarded = _discard;
            outcome.Thumbnail = _thumbnail;

            if (!_discard && outcome.Error == null)
            {
                if (_framesCaptured == 0) throw new InvalidOperationException("The recording stopped before the first frame was captured.");
                sink.Finish(_end);
                outcome.FramesWritten = sink.FramesWritten;
                sink.Dispose();
                sink = null;
                outcome.FilePath = path;
            }
        }
        catch (Exception ex)
        {
            outcome.Error ??= ex;
            _stop.Set();
            capture?.Join();
        }
        finally
        {
            try
            {
                sink?.Dispose();
            }
            catch (Exception ex)
            {
                Log.Warn("Closing the recording output failed.", ex);
            }
            if (outcome.FilePath == null && path != null) TryDelete(path);
        }
        if (outcome.Error != null) Log.Error("Recording failed.", outcome.Error);
        else Log.Info("Recording finished: " + outcome.FramesCaptured + " frames captured, " + outcome.FramesWritten + " written, "
            + outcome.FramesDropped + " dropped (encoder behind), " + outcome.SlotsMissed + " slots missed, " + outcome.Duration + (_discard ? ", discarded" : "") + ".");
        Finished?.Invoke(outcome);
    }

    /// <summary>MP4 at the planned size, then at 1080p, then GIF; each failure is logged and the
    /// fallback is explained in the outcome's note.</summary>
    private IFrameSink OpenSink(RecordingOutcome outcome, out string path, out CapturePlan plan, out int fps)
    {
        if (_options.Format == RecordingFormat.Mp4)
        {
            plan = RecordingLayout.PlanMp4(_region, RecordingLayout.Mp4Max);
            fps = _options.Mp4Fps;
            path = Paths.NewTempFile(".mp4");
            Exception? failure = null;
            try
            {
                var sink = Mp4Writer.Create(path, plan.Output, fps, Mp4Writer.BitrateFor(plan.Output, fps, _options.Quality));
                outcome.Note = plan.Note;
                return sink;
            }
            catch (Exception ex) when (IsMediaFoundationUnavailable(ex))
            {
                failure = ex;
                Log.Warn("MP4 writer for " + plan.Output.Width + "x" + plan.Output.Height + " failed: " + ex.Message);
            }
            var smaller = RecordingLayout.PlanMp4(_region, RecordingLayout.Mp4Fallback);
            if (smaller.Output != plan.Output && failure is MediaFoundationException)
            {
                try
                {
                    var sink = Mp4Writer.Create(path, smaller.Output, fps, Mp4Writer.BitrateFor(smaller.Output, fps, _options.Quality));
                    plan = smaller;
                    outcome.Note = plan.Note;
                    return sink;
                }
                catch (Exception ex) when (IsMediaFoundationUnavailable(ex))
                {
                    failure = ex;
                    Log.Warn("MP4 writer for " + smaller.Output.Width + "x" + smaller.Output.Height + " failed: " + ex.Message);
                }
            }
            TryDelete(path);
            plan = RecordingLayout.PlanGif(_region);
            fps = _options.GifFps;
            path = Paths.NewTempFile(".gif");
            string reason = failure is DllNotFoundException || failure is EntryPointNotFoundException
                ? "Media Foundation is not installed on this PC"
                : failure!.Message.TrimEnd('.');
            outcome.Note = "MP4 recording is not available (" + reason + "), so this was recorded as a GIF."
                + (plan.Note != null ? " " + plan.Note : "");
            return new GifFrameSink(path, plan.Output);
        }
        plan = RecordingLayout.PlanGif(_region);
        fps = _options.GifFps;
        path = Paths.NewTempFile(".gif");
        outcome.Note = plan.Note;
        return new GifFrameSink(path, plan.Output);
    }

    private static bool IsMediaFoundationUnavailable(Exception ex) =>
        ex is MediaFoundationException || ex is DllNotFoundException || ex is EntryPointNotFoundException
        || ex is COMException || ex is InvalidCastException;

    private void CaptureThread(CapturePlan plan, FrameQueue queue)
    {
        bool timerRaised = false;
        FrameGrabber? grabber = null;
        try
        {
            timerRaised = RecordingNative.timeBeginPeriod(1) == 0;
            grabber = new FrameGrabber(plan.Source, plan.Output, _options.CaptureCursor);
            var pacer = _pacer!;
            lock (_gate) pacer.Start(_clock.Elapsed.Ticks);
            var nextDiskCheck = TimeSpan.Zero;
            while (!_stop.IsSet)
            {
                TimeSpan wait, now;
                bool paused;
                lock (_gate)
                {
                    long ticks = _clock.Elapsed.Ticks;
                    paused = pacer.IsPaused;
                    wait = pacer.TimeUntilNext(ticks);
                    now = pacer.RecordedAt(ticks);
                }
                if (now >= _options.MaxDuration)
                {
                    _autoStopReason = "The recording reached the maximum length of " + FormatMinutes(_options.MaxDuration) + ".";
                    break;
                }
                if (paused || wait > TimeSpan.Zero)
                {
                    _stop.Wait(paused ? TimeSpan.FromMilliseconds(20) : wait);
                    continue;
                }

                var buffer = queue.TryRent();
                if (buffer != null)
                {
                    try
                    {
                        grabber.Grab(buffer);
                    }
                    catch
                    {
                        queue.Return(buffer);
                        throw;
                    }
                    if (_thumbnail == null) _thumbnail = MakeThumbnail(buffer, plan.Output);
                    queue.Publish(buffer, now);
                    _framesCaptured++;
                }
                else if (_droppedAt.Count < 8) _droppedAt.Add(now);
                lock (_gate)
                {
                    long missedBefore = pacer.SlotsDropped;
                    pacer.FrameTaken(now);
                    if (pacer.SlotsDropped > missedBefore && _missedAt.Count < 8) _missedAt.Add(now);
                }

                if (now >= nextDiskCheck)
                {
                    nextDiskCheck = now + DiskCheckInterval;
                    string? low = FindLowDisk();
                    if (low != null)
                    {
                        _autoStopReason = "The recording stopped because " + low + " has less than " + _options.MinFreeBytes / (1024 * 1024) + " MB free.";
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _captureError = ex;
        }
        finally
        {
            lock (_gate) _end = _pacer?.RecordedAt(_clock.Elapsed.Ticks) ?? TimeSpan.Zero;
            queue.Complete();
            grabber?.Dispose();
            if (timerRaised) RecordingNative.timeEndPeriod(1);
        }
    }

    private string? FindLowDisk()
    {
        foreach (var folder in _watchedFolders)
        {
            try
            {
                string existing = folder;
                while (!Directory.Exists(existing))
                {
                    string? parent = Path.GetDirectoryName(existing);
                    if (string.IsNullOrEmpty(parent)) break;
                    existing = parent!;
                }
                if (RecordingNative.GetDiskFreeSpaceEx(existing, out ulong free, out _, out _) && free < (ulong)_options.MinFreeBytes)
                    return "the drive of " + existing;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException)
            {
                // A folder that cannot be checked does not stop the recording.
            }
        }
        return null;
    }

    private static PixelBuffer MakeThumbnail(byte[] frame, SizeI size)
    {
        var full = new PixelBuffer(size.Width, size.Height, (byte[])frame.Clone());
        ImageOps.MakeOpaque(full);
        var small = ImageOps.FitWithin(size, 520, 320);
        return small == size ? full : ImageOps.ScaleBilinear(full, small.Width, small.Height);
    }

    private static string FormatMinutes(TimeSpan t) => t.TotalMinutes == 1 ? "1 minute" : (int)t.TotalMinutes + " minutes";

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Log.Warn("Could not delete the temporary recording file.", ex);
        }
    }
}
