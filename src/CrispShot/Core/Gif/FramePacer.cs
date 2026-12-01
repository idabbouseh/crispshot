using System;

namespace CrispShot.Core.Gif;

/// <summary>
/// Frame timing for a recording, driven by a monotonic clock the caller passes in (a Stopwatch
/// on the capture thread, a fake in tests). Recording time excludes pauses. Frames are due on a
/// fixed grid; a late frame takes the true time it was grabbed and the grid slots it missed are
/// dropped, so the recording never drifts. A minimum gap of half an interval keeps a late frame
/// and the next one from landing almost on top of each other.
/// </summary>
public sealed class FramePacer
{
    private long _startTicks = -1;
    private long _pausedTotal;
    private long _pausedAt = -1;
    private long _nextDue;

    public FramePacer(int fps)
    {
        if (fps <= 0 || fps > 240) throw new ArgumentOutOfRangeException(nameof(fps));
        Fps = fps;
        IntervalTicks = TimeSpan.TicksPerSecond / fps;
    }

    public int Fps { get; }
    public long IntervalTicks { get; }
    public bool IsStarted => _startTicks >= 0;
    public bool IsPaused => _pausedAt >= 0;
    public int FramesTaken { get; private set; }
    /// <summary>Grid slots skipped because a frame came late.</summary>
    public long SlotsDropped { get; private set; }

    public void Start(long nowTicks)
    {
        _startTicks = nowTicks;
        _pausedTotal = 0;
        _pausedAt = -1;
        _nextDue = 0;
        FramesTaken = 0;
        SlotsDropped = 0;
    }

    public void Pause(long nowTicks)
    {
        if (!IsStarted || IsPaused) return;
        _pausedAt = nowTicks;
    }

    public void Resume(long nowTicks)
    {
        if (!IsPaused) return;
        _pausedTotal += Math.Max(0, nowTicks - _pausedAt);
        _pausedAt = -1;
    }

    /// <summary>Recording time (pauses excluded) at the given clock time.</summary>
    public TimeSpan RecordedAt(long nowTicks)
    {
        if (!IsStarted) return TimeSpan.Zero;
        long end = IsPaused ? _pausedAt : nowTicks;
        return TimeSpan.FromTicks(Math.Max(0, end - _startTicks - _pausedTotal));
    }

    /// <summary>How long to wait before the next frame is due; zero or less means grab now.
    /// While paused this is one interval (poll again later).</summary>
    public TimeSpan TimeUntilNext(long nowTicks)
    {
        if (IsPaused) return TimeSpan.FromTicks(IntervalTicks);
        return TimeSpan.FromTicks(_nextDue - RecordedAt(nowTicks).Ticks);
    }

    /// <summary>Records that a frame was grabbed at <paramref name="recorded"/> (the time taken
    /// just before grabbing) and schedules the next one.</summary>
    public void FrameTaken(TimeSpan recorded)
    {
        long t = recorded.Ticks;
        long slot = t / IntervalTicks;
        long expectedSlot = _nextDue / IntervalTicks;
        if (slot > expectedSlot) SlotsDropped += slot - expectedSlot;
        _nextDue = Math.Max((slot + 1) * IntervalTicks, t + IntervalTicks / 2);
        FramesTaken++;
    }
}
