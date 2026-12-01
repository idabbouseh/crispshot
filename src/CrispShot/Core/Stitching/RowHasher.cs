using System;
using CrispShot.Core.Imaging;

namespace CrispShot.Core.Stitching;

/// <summary>64-bit hashes of whole pixel rows, the unit the aligner compares. Alpha is ignored
/// (screen pixels are opaque, but GDI and WPF disagree about it).</summary>
public static class RowHasher
{
    private const ulong Seed = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    /// <summary>One hash per row over the columns [0, Width - ignoreRight). The ignored strip at the
    /// right edge is where a scroll bar sits; it moves differently from the content.</summary>
    public static ulong[] HashRows(PixelBuffer frame, int ignoreRight)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        int width = Math.Max(1, frame.Width - Math.Max(0, ignoreRight));
        return HashColumns(frame, 0, width);
    }

    /// <summary>One hash per row over the columns [x, x + width).</summary>
    public static unsafe ulong[] HashColumns(PixelBuffer frame, int x, int width)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (x < 0 || width <= 0 || x + width > frame.Width) throw new ArgumentOutOfRangeException(nameof(width));
        var hashes = new ulong[frame.Height];
        fixed (byte* data = frame.Data)
        {
            for (int y = 0; y < frame.Height; y++)
            {
                uint* p = (uint*)(data + (long)y * frame.Stride) + x;
                uint* end = p + width;
                ulong h = Seed;
                // Two pixels per step keeps the multiply chain short; the tail pixel is folded in after.
                for (; p + 1 < end; p += 2)
                {
                    h = (h ^ (p[0] & 0xFFFFFFu)) * Prime;
                    h = (h ^ (p[1] & 0xFFFFFFu)) * Prime;
                }
                if (p < end) h = (h ^ (p[0] & 0xFFFFFFu)) * Prime;
                hashes[y] = h ^ (h >> 29);
            }
        }
        return hashes;
    }

    /// <summary>True when two hash arrays are identical.</summary>
    public static bool SameRows(ulong[] a, ulong[] b)
    {
        if (a == null) throw new ArgumentNullException(nameof(a));
        if (b == null) throw new ArgumentNullException(nameof(b));
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i]) return false;
        return true;
    }
}
