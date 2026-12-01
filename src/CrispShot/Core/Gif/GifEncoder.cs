using System;
using System.IO;
using System.Text;

namespace CrispShot.Core.Gif;

/// <summary>
/// Streaming animated-GIF encoder for screen recordings (PLAN 5.6). Frames are BGRA, top-down,
/// stride = width * 4, with timestamps from the start of the recording. Each frame is written
/// once the next one arrives (its delay is the gap between their timestamps), so memory is
/// bounded by about three frames whatever the length. Unchanged frames are merged into the
/// previous frame's delay; changed frames store only the bounding box of the change, with
/// unchanged pixels transparent. Delays use rounded absolute times, so they never drift.
/// The alpha byte is ignored. Not thread-safe: one encoder thread.
/// </summary>
public sealed class GifEncoder : IDisposable
{
    /// <summary>Most browsers turn delays below 2 cs into 10 cs, so 2 cs is the shortest frame.</summary>
    public const int MinDelayCs = 2;
    public const int MaxDelayCs = 65535;

    private readonly Stream _out;
    private readonly bool _leaveOpen;
    private readonly int _width;
    private readonly int _height;
    private readonly GifLzwEncoder _lzw = new GifLzwEncoder();
    private readonly MemoryStream _pending = new MemoryStream();
    private readonly byte[] _previous;
    private readonly byte[] _indices;
    private GifPalette? _palette;
    private long _pendingCs = -1;
    private int _pendingDelayOffset;
    private bool _finished;
    private bool _disposed;

    public GifEncoder(Stream output, int width, int height, bool leaveOpen = false)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        if (width <= 0 || height <= 0 || width > 65535 || height > 65535)
            throw new ArgumentOutOfRangeException(nameof(width), "GIF frames must be 1 to 65535 pixels on each side.");
        _out = output;
        _leaveOpen = leaveOpen;
        _width = width;
        _height = height;
        _previous = new byte[checked(width * height * 4)];
        _indices = new byte[width * height];
    }

    public int Width => _width;
    public int Height => _height;

    /// <summary>Frames written or pending (merged duplicates not counted).</summary>
    public int FrameCount { get; private set; }

    /// <summary>Frames that were identical to the previous one and only extended its delay.</summary>
    public int MergedFrames { get; private set; }

    /// <summary>Set after the first frame: the palette built from it.</summary>
    public GifPalette? Palette => _palette;

    /// <summary>Adds a frame shown from <paramref name="timestamp"/> on. Timestamps must not go
    /// backwards. The buffer is copied; the caller may reuse it.</summary>
    public void AddFrame(byte[] bgra, TimeSpan timestamp)
    {
        if (bgra == null) throw new ArgumentNullException(nameof(bgra));
        if (bgra.Length < _previous.Length) throw new ArgumentException("The frame is smaller than width * height * 4.", nameof(bgra));
        if (_finished) throw new InvalidOperationException("The GIF is already finished.");
        long cs = ToCs(timestamp);

        if (_palette == null)
        {
            _palette = GifPalette.FromFrame(bgra, _width * _height);
            WriteHeader();
            EncodeFrame(bgra, 0, 0, _width, _height, transparent: false);
            Buffer.BlockCopy(bgra, 0, _previous, 0, _previous.Length);
            _pendingCs = Math.Max(0, cs);
            FrameCount = 1;
            return;
        }

        if (!FindChange(bgra, out int left, out int top, out int right, out int bottom))
        {
            MergedFrames++;
            return;
        }
        // A frame that comes too soon after the previous one is shown slightly later; the next
        // frame's absolute time pulls the timeline back, so the total stays true.
        cs = Math.Max(cs, _pendingCs + MinDelayCs);
        FlushPending(cs - _pendingCs);
        EncodeFrame(bgra, left, top, right - left, bottom - top, transparent: true);
        CopyRect(bgra, left, top, right, bottom);
        _pendingCs = cs;
        FrameCount++;
    }

    /// <summary>Writes the last frame (shown until <paramref name="end"/>) and the trailer.</summary>
    public void Finish(TimeSpan end)
    {
        if (_finished) return;
        if (_palette == null) AddFrame(new byte[_previous.Length], TimeSpan.Zero);
        long endCs = Math.Max(ToCs(end), _pendingCs + MinDelayCs);
        FlushPending(endCs - _pendingCs);
        _out.WriteByte(0x3B);
        _out.Flush();
        _finished = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pending.Dispose();
        if (!_leaveOpen) _out.Dispose();
    }

    private static long ToCs(TimeSpan t) => (long)Math.Round(t.Ticks / 100000.0, MidpointRounding.AwayFromZero);

    private void WriteHeader()
    {
        var header = new byte[13];
        Encoding.ASCII.GetBytes("GIF89a", 0, 6, header, 0);
        PutUInt16(header, 6, _width);
        PutUInt16(header, 8, _height);
        header[10] = 0xF7; // global colour table, 8 bits colour resolution, 256 entries
        _out.Write(header, 0, header.Length);
        var table = _palette!.ToColorTable();
        _out.Write(table, 0, table.Length);
        // NETSCAPE2.0 application extension: loop forever (count 0).
        var loop = new byte[] { 0x21, 0xFF, 0x0B, (byte)'N', (byte)'E', (byte)'T', (byte)'S', (byte)'C', (byte)'A', (byte)'P', (byte)'E',
            (byte)'2', (byte)'.', (byte)'0', 0x03, 0x01, 0x00, 0x00, 0x00 };
        _out.Write(loop, 0, loop.Length);
    }

    private void FlushPending(long delayCs)
    {
        if (_pending.Length == 0) return;
        var data = _pending.GetBuffer();
        long remaining = Math.Max(MinDelayCs, delayCs);
        int first = (int)Math.Min(remaining, MaxDelayCs);
        PutUInt16(data, _pendingDelayOffset, first);
        _out.Write(data, 0, (int)_pending.Length);
        remaining -= first;
        // A delay longer than GIF can store continues on 1 × 1 transparent frames.
        while (remaining > 0)
        {
            int part = (int)Math.Min(Math.Max(remaining, MinDelayCs), MaxDelayCs);
            _pending.SetLength(0);
            WriteControl(part, transparent: true);
            _indices[0] = GifPalette.TransparentIndex;
            WriteImage(0, 0, 1, 1);
            _out.Write(_pending.GetBuffer(), 0, (int)_pending.Length);
            remaining -= part;
        }
        _pending.SetLength(0);
    }

    private unsafe void EncodeFrame(byte[] bgra, int left, int top, int width, int height, bool transparent)
    {
        var palette = _palette!;
        fixed (byte* src = bgra, prev = _previous, dst = _indices)
        {
            int n = 0;
            int lastRgb = -1;
            byte lastIndex = 0;
            for (int y = top; y < top + height; y++)
            {
                int* s = (int*)(src + (y * _width + left) * 4);
                int* p = (int*)(prev + (y * _width + left) * 4);
                for (int x = 0; x < width; x++)
                {
                    int rgb = s[x] & 0xFFFFFF;
                    if (transparent && rgb == (p[x] & 0xFFFFFF))
                    {
                        dst[n++] = GifPalette.TransparentIndex;
                        continue;
                    }
                    if (rgb != lastRgb)
                    {
                        lastRgb = rgb;
                        lastIndex = palette.Map(rgb);
                    }
                    dst[n++] = lastIndex;
                }
            }
        }
        _pending.SetLength(0);
        WriteControl(0, transparent);
        WriteImage(left, top, width, height);
    }

    private void WriteControl(int delayCs, bool transparent)
    {
        // Disposal 1 (leave in place): the next frame draws only its changes on top.
        _pending.WriteByte(0x21);
        _pending.WriteByte(0xF9);
        _pending.WriteByte(0x04);
        _pending.WriteByte((byte)(1 << 2 | (transparent ? 1 : 0)));
        _pendingDelayOffset = (int)_pending.Position;
        _pending.WriteByte((byte)delayCs);
        _pending.WriteByte((byte)(delayCs >> 8));
        _pending.WriteByte(GifPalette.TransparentIndex);
        _pending.WriteByte(0x00);
    }

    private void WriteImage(int left, int top, int width, int height)
    {
        var descriptor = new byte[10];
        descriptor[0] = 0x2C;
        PutUInt16(descriptor, 1, left);
        PutUInt16(descriptor, 3, top);
        PutUInt16(descriptor, 5, width);
        PutUInt16(descriptor, 7, height);
        _pending.Write(descriptor, 0, descriptor.Length);
        _lzw.Encode(_indices, width * height, _pending);
    }

    /// <summary>The bounding box (right and bottom exclusive) of pixels whose RGB differs from
    /// the previous frame.</summary>
    private unsafe bool FindChange(byte[] bgra, out int left, out int top, out int right, out int bottom)
    {
        left = top = right = bottom = 0;
        int w = _width, h = _height;
        fixed (byte* src = bgra, prev = _previous)
        {
            int* s = (int*)src;
            int* p = (int*)prev;
            int first = -1, last = -1;
            for (int y = 0; y < h && first < 0; y++)
                if (!RowEqual(s + y * w, p + y * w, w)) first = y;
            if (first < 0) return false;
            for (int y = h - 1; y >= first && last < 0; y--)
                if (!RowEqual(s + y * w, p + y * w, w)) last = y;

            int minX = w, maxX = -1;
            for (int y = first; y <= last; y++)
            {
                int* sr = s + y * w;
                int* pr = p + y * w;
                for (int x = 0; x < minX; x++)
                {
                    if (((sr[x] ^ pr[x]) & 0xFFFFFF) != 0)
                    {
                        minX = x;
                        break;
                    }
                }
                for (int x = w - 1; x > maxX; x--)
                {
                    if (((sr[x] ^ pr[x]) & 0xFFFFFF) != 0)
                    {
                        maxX = x;
                        break;
                    }
                }
            }
            left = minX;
            top = first;
            right = maxX + 1;
            bottom = last + 1;
            return true;
        }
    }

    private static unsafe bool RowEqual(int* a, int* b, int n)
    {
        for (int x = 0; x < n; x++)
            if (((a[x] ^ b[x]) & 0xFFFFFF) != 0) return false;
        return true;
    }

    private void CopyRect(byte[] bgra, int left, int top, int right, int bottom)
    {
        int rowBytes = (right - left) * 4;
        for (int y = top; y < bottom; y++)
        {
            int offset = (y * _width + left) * 4;
            Buffer.BlockCopy(bgra, offset, _previous, offset, rowBytes);
        }
    }

    private static void PutUInt16(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
    }
}
