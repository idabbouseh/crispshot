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

    /// <summary>One hash per row over the columns [x, x + width). Hashes are only comparable within
    /// one process (64- and 32-bit processes use different lane widths).</summary>
    public static ulong[] HashColumns(PixelBuffer frame, int x, int width) => HashColumns(frame, x, width, IntPtr.Size == 8);

    /// <summary>As above with the lane width chosen by the caller (tests cover both).</summary>
    internal static unsafe ulong[] HashColumns(PixelBuffer frame, int x, int width, bool wide)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (x < 0 || width <= 0 || x + width > frame.Width) throw new ArgumentOutOfRangeException(nameof(width));
        var hashes = new ulong[frame.Height];
        int stride = frame.Stride, height = frame.Height;
        fixed (byte* data = frame.Data)
        fixed (ulong* result = hashes)
        {
            for (int y = 0; y < height; y++)
            {
                uint* row = (uint*)(data + (long)y * stride) + x;
                result[y] = wide ? HashRow64(row, width) : HashRow32(row, width);
            }
        }
        return hashes;
    }

    // Four independent lanes keep the CPU's multipliers busy instead of waiting on one long
    // multiply chain, and 64-bit reads take two pixels at a time. Each step (lane ^ v) * odd is a
    // bijection in v, so changing any single pixel always changes the hash.
    private static unsafe ulong HashRow64(uint* p, int width)
    {
        const ulong mask = 0x00FFFFFF00FFFFFFUL;   // drop alpha
        ulong l0 = Seed, l1 = Seed ^ 1, l2 = Seed ^ 2, l3 = Seed ^ 3;
        ulong* q = (ulong*)p;
        int blocks = width / 8;
        for (int i = 0; i < blocks; i++, q += 4)
        {
            l0 = (l0 ^ (q[0] & mask)) * Prime;
            l1 = (l1 ^ (q[1] & mask)) * Prime;
            l2 = (l2 ^ (q[2] & mask)) * Prime;
            l3 = (l3 ^ (q[3] & mask)) * Prime;
        }
        uint* tail = (uint*)q;
        for (int i = blocks * 8; i < width; i++, tail++) l0 = (l0 ^ (*tail & 0xFFFFFFu)) * Prime;
        return Finish(l0, l1, l2, l3, width);
    }

    // The same with 32-bit lanes: 64-bit multiplies are several instructions in a 32-bit process.
    private static unsafe ulong HashRow32(uint* p, int width)
    {
        const uint prime32 = 0x01000193u;
        uint l0 = 0x811C9DC5u, l1 = 0x811C9DC5u ^ 1, l2 = 0x811C9DC5u ^ 2, l3 = 0x811C9DC5u ^ 3;
        int blocks = width / 4;
        for (int i = 0; i < blocks; i++, p += 4)
        {
            l0 = (l0 ^ (p[0] & 0xFFFFFFu)) * prime32;
            l1 = (l1 ^ (p[1] & 0xFFFFFFu)) * prime32;
            l2 = (l2 ^ (p[2] & 0xFFFFFFu)) * prime32;
            l3 = (l3 ^ (p[3] & 0xFFFFFFu)) * prime32;
        }
        for (int i = blocks * 4; i < width; i++, p++) l0 = (l0 ^ (*p & 0xFFFFFFu)) * prime32;
        return Finish(((ulong)l0 << 32) | l1, ((ulong)l2 << 32) | l3, 0, 0, width);
    }

    private static ulong Finish(ulong l0, ulong l1, ulong l2, ulong l3, int width)
    {
        ulong h = (l0 ^ (ulong)width) * Prime;
        h = (h ^ l1) * Prime;
        h = (h ^ l2) * Prime;
        h = (h ^ l3) * Prime;
        // MurmurHash3 finaliser: spreads every input bit over the whole hash.
        h ^= h >> 33;
        h *= 0xFF51AFD7ED558CCDUL;
        h ^= h >> 33;
        h *= 0xC4CEB9FE1A85EC53UL;
        h ^= h >> 33;
        return h;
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
