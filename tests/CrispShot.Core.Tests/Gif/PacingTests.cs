using System;
using System.Threading;
using CrispShot.Core.Gif;
using Xunit;

namespace CrispShot.Tests.Gif;

public class FramePacerTests
{
    private static long Ms(double ms) => (long)(ms * TimeSpan.TicksPerMillisecond);

    [Fact]
    public void Frames_are_due_on_the_grid()
    {
        var p = new FramePacer(10);
        p.Start(Ms(1000));
        Assert.True(p.TimeUntilNext(Ms(1000)) <= TimeSpan.Zero);
        p.FrameTaken(p.RecordedAt(Ms(1000)));
        Assert.Equal(TimeSpan.FromMilliseconds(100), p.TimeUntilNext(Ms(1000)));
        Assert.Equal(TimeSpan.FromMilliseconds(40), p.TimeUntilNext(Ms(1060)));
        p.FrameTaken(p.RecordedAt(Ms(1102)));
        Assert.Equal(TimeSpan.FromMilliseconds(98), p.TimeUntilNext(Ms(1102)));
        Assert.Equal(0, p.SlotsDropped);
    }

    [Fact]
    public void Late_frames_drop_slots_instead_of_drifting()
    {
        var p = new FramePacer(10);
        p.Start(0);
        p.FrameTaken(p.RecordedAt(0));
        // The grab for slot 1 happens at 350 ms: slots 1 and 2 are lost, the next is due at 400.
        p.FrameTaken(p.RecordedAt(Ms(350)));
        Assert.Equal(2, p.SlotsDropped);
        Assert.Equal(TimeSpan.FromMilliseconds(50), p.TimeUntilNext(Ms(350)));
    }

    [Fact]
    public void Late_frame_keeps_half_an_interval_before_the_next()
    {
        var p = new FramePacer(10);
        p.Start(0);
        p.FrameTaken(p.RecordedAt(Ms(190)));
        Assert.Equal(TimeSpan.FromMilliseconds(50), p.TimeUntilNext(Ms(190)));
    }

    [Fact]
    public void Pause_excludes_paused_time()
    {
        var p = new FramePacer(30);
        p.Start(0);
        p.Pause(Ms(1000));
        Assert.True(p.IsPaused);
        Assert.Equal(TimeSpan.FromSeconds(1), p.RecordedAt(Ms(5000)));
        p.Resume(Ms(6000));
        Assert.Equal(TimeSpan.FromMilliseconds(1500), p.RecordedAt(Ms(6500)));
        p.Pause(Ms(7000));
        p.Resume(Ms(7500));
        Assert.Equal(TimeSpan.FromMilliseconds(2500), p.RecordedAt(Ms(8000)));
    }

    [Fact]
    public void Rejects_bad_rates()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FramePacer(0));
    }
}

public class FrameQueueTests
{
    [Fact]
    public void Producer_drops_instead_of_waiting_when_full()
    {
        var q = new FrameQueue(2, 16);
        var a = q.TryRent()!;
        var b = q.TryRent()!;
        Assert.Null(q.TryRent());
        Assert.Equal(1, q.Dropped);
        q.Publish(a, TimeSpan.FromMilliseconds(1));
        q.Publish(b, TimeSpan.FromMilliseconds(2));
        Assert.True(q.TryTake(out var f1, TimeSpan.Zero));
        Assert.Same(a, f1.Data);
        q.Return(f1.Data);
        Assert.NotNull(q.TryRent());
    }

    [Fact]
    public void Frames_arrive_in_order_across_threads_and_complete_drains()
    {
        var q = new FrameQueue(3, 8);
        int taken = 0;
        long last = -1;
        bool ordered = true;
        var consumer = new Thread(() =>
        {
            while (true)
            {
                if (q.TryTake(out var f, TimeSpan.FromMilliseconds(50)))
                {
                    ordered &= f.Timestamp.Ticks > last;
                    last = f.Timestamp.Ticks;
                    taken++;
                    q.Return(f.Data);
                }
                else if (q.IsDrained) break;
            }
        });
        consumer.Start();
        int published = 0;
        for (int i = 0; i < 500; i++)
        {
            var buf = q.TryRent();
            if (buf == null)
            {
                Thread.Yield();
                continue;
            }
            q.Publish(buf, TimeSpan.FromTicks(i + 1));
            published++;
        }
        q.Complete();
        Assert.True(consumer.Join(TimeSpan.FromSeconds(10)));
        Assert.True(ordered);
        Assert.Equal(published, taken);
        Assert.Equal(500, published + q.Dropped);
        Assert.Null(q.TryRent());
    }

    [Fact]
    public void Take_times_out_when_empty()
    {
        var q = new FrameQueue(1, 4);
        Assert.False(q.TryTake(out _, TimeSpan.FromMilliseconds(20)));
        Assert.False(q.IsDrained);
    }
}
