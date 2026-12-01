using System;
using System.Collections.Generic;
using System.Threading;

namespace CrispShot.Core.Gif;

/// <summary>A frame travelling from the capture thread to the encoder thread.</summary>
public readonly struct QueuedFrame
{
    public QueuedFrame(byte[] data, TimeSpan timestamp)
    {
        Data = data;
        Timestamp = timestamp;
    }

    public byte[] Data { get; }
    public TimeSpan Timestamp { get; }
}

/// <summary>
/// A fixed pool of frame buffers between a producer (capture) and a consumer (encoder). The
/// producer never waits: when every buffer is in use it gets null and drops the frame, which the
/// encoders turn into a longer delay of the previous frame, so timing stays true and memory is
/// bounded by <c>capacity</c> buffers.
/// </summary>
public sealed class FrameQueue
{
    private readonly object _gate = new object();
    private readonly Stack<byte[]> _free = new Stack<byte[]>();
    private readonly Queue<QueuedFrame> _ready = new Queue<QueuedFrame>();
    private bool _completed;

    public FrameQueue(int capacity, int frameBytes)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (frameBytes < 1) throw new ArgumentOutOfRangeException(nameof(frameBytes));
        FrameBytes = frameBytes;
        Capacity = capacity;
        for (int i = 0; i < capacity; i++) _free.Push(new byte[frameBytes]);
    }

    public int Capacity { get; }
    public int FrameBytes { get; }
    /// <summary>Frames the producer had to drop because the consumer was behind.</summary>
    public int Dropped { get; private set; }
    public int Published { get; private set; }

    public int PendingCount
    {
        get { lock (_gate) return _ready.Count; }
    }

    /// <summary>A free buffer, or null (and the drop is counted) when all are in use or the
    /// queue is completed. Never blocks.</summary>
    public byte[]? TryRent()
    {
        lock (_gate)
        {
            if (_completed) return null;
            if (_free.Count > 0) return _free.Pop();
            Dropped++;
            return null;
        }
    }

    public void Publish(byte[] buffer, TimeSpan timestamp)
    {
        if (buffer == null || buffer.Length != FrameBytes) throw new ArgumentException("Not a buffer of this queue.", nameof(buffer));
        lock (_gate)
        {
            if (_completed)
            {
                _free.Push(buffer);
                return;
            }
            _ready.Enqueue(new QueuedFrame(buffer, timestamp));
            Published++;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Gives back a rented buffer that was not published.</summary>
    public void Return(byte[] buffer)
    {
        if (buffer == null || buffer.Length != FrameBytes) throw new ArgumentException("Not a buffer of this queue.", nameof(buffer));
        lock (_gate) _free.Push(buffer);
    }

    /// <summary>Waits for the next frame. False when the queue is completed and drained, or on
    /// timeout (check <see cref="IsDrained"/> to tell them apart). Return the buffer after use.</summary>
    public bool TryTake(out QueuedFrame frame, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        lock (_gate)
        {
            while (_ready.Count == 0)
            {
                if (_completed) break;
                var left = deadline - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) break;
                Monitor.Wait(_gate, left);
            }
            if (_ready.Count > 0)
            {
                frame = _ready.Dequeue();
                return true;
            }
            frame = default;
            return false;
        }
    }

    /// <summary>No more frames will be published; waiting consumers wake up.</summary>
    public void Complete()
    {
        lock (_gate)
        {
            _completed = true;
            Monitor.PulseAll(_gate);
        }
    }

    public bool IsDrained
    {
        get { lock (_gate) return _completed && _ready.Count == 0; }
    }
}
