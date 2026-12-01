using System;
using System.Collections.Generic;
using CrispShot.Core.Imaging;

namespace CrispShot.Core.Stitching;

/// <summary>
/// A growing stack of BGRA rows of one width, kept in fixed-size chunks so appending never
/// re-copies what is already there. <see cref="ToPixelBuffer"/> makes the single final copy.
/// </summary>
public sealed class RowBuffer
{
    private const int ChunkRows = 256;
    private readonly List<byte[]> _chunks = new List<byte[]>();
    private readonly int _rowBytes;

    public RowBuffer(int width)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        Width = width;
        _rowBytes = width * 4;
    }

    public int Width { get; }
    public int Height { get; private set; }

    /// <summary>Appends rows [firstRow, firstRow + count) of the frame.</summary>
    public void Append(PixelBuffer frame, int firstRow, int count)
    {
        CheckFrame(frame, firstRow, count);
        for (int i = 0; i < count; i++)
        {
            int index = Height;
            if (index / ChunkRows >= _chunks.Count) _chunks.Add(new byte[ChunkRows * _rowBytes]);
            Buffer.BlockCopy(frame.Data, (firstRow + i) * _rowBytes, _chunks[index / ChunkRows], (index % ChunkRows) * _rowBytes, _rowBytes);
            Height++;
        }
    }

    /// <summary>Replaces stored row <paramref name="index"/> with row <paramref name="frameRow"/> of the frame.</summary>
    public void SetRow(int index, PixelBuffer frame, int frameRow)
    {
        if ((uint)index >= (uint)Height) throw new ArgumentOutOfRangeException(nameof(index));
        CheckFrame(frame, frameRow, 1);
        Buffer.BlockCopy(frame.Data, frameRow * _rowBytes, _chunks[index / ChunkRows], (index % ChunkRows) * _rowBytes, _rowBytes);
    }

    /// <summary>Copies one stored row (all <see cref="Width"/> pixels) into <paramref name="target"/>.</summary>
    public void CopyRow(int index, byte[] target, int targetOffset, int pixels)
    {
        if ((uint)index >= (uint)Height) throw new ArgumentOutOfRangeException(nameof(index));
        Buffer.BlockCopy(_chunks[index / ChunkRows], (index % ChunkRows) * _rowBytes, target, targetOffset, Math.Min(pixels, Width) * 4);
    }

    /// <summary>The stored rows followed by <paramref name="tailCount"/> rows of <paramref name="tail"/>
    /// starting at <paramref name="tailFirstRow"/>, keeping the left <paramref name="width"/> columns.</summary>
    public PixelBuffer ToPixelBuffer(int width, PixelBuffer? tail = null, int tailFirstRow = 0, int tailCount = 0)
    {
        if (width <= 0 || width > Width) throw new ArgumentOutOfRangeException(nameof(width));
        if (tail == null) tailCount = 0;
        else CheckFrame(tail, tailFirstRow, tailCount);
        int height = Height + tailCount;
        if (height <= 0) throw new InvalidOperationException("The buffer is empty.");
        var result = new PixelBuffer(width, height);
        int outRow = width * 4;
        for (int y = 0; y < Height; y++) CopyRow(y, result.Data, y * outRow, width);
        for (int i = 0; i < tailCount; i++)
            Buffer.BlockCopy(tail!.Data, (tailFirstRow + i) * _rowBytes, result.Data, (Height + i) * outRow, outRow);
        return result;
    }

    private void CheckFrame(PixelBuffer frame, int firstRow, int count)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (frame.Width != Width) throw new ArgumentException("Row width differs from the buffer width.", nameof(frame));
        if (firstRow < 0 || count < 0 || firstRow + count > frame.Height) throw new ArgumentOutOfRangeException(nameof(count));
    }
}
