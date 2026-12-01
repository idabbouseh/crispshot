using System;
using System.Collections.Generic;
using System.Linq;

namespace CrispShot.Core.Gif;

/// <summary>
/// The 256-entry global palette of a recording: index 0 is reserved for "unchanged" (transparent),
/// then the most frequent colours of the first frame (screen content is dominated by a few flat
/// UI colours, which then stay exact), then a 4 × 4 × 4 colour cube so new content still finds a
/// close colour. Maps 24-bit colours to indices through a lazily filled 16 MB table, so steady-state
/// mapping is one array read per pixel and memory stays fixed however long the recording runs.
/// </summary>
public sealed class GifPalette
{
    public const int Size = 256;
    public const byte TransparentIndex = 0;
    public const int CubeLevels = 4;
    public const int MaxFrequentColors = Size - 1 - CubeLevels * CubeLevels * CubeLevels;

    // Above this many distinct colours the first frame is photo-like; counting more costs time
    // and memory without improving a 191-colour pick.
    private const int MaxDistinctTracked = 1 << 16;

    private readonly int[] _rgb = new int[Size];
    private readonly int _count;
    private readonly Dictionary<int, byte> _exact = new Dictionary<int, byte>();
    // 24-bit RGB -> index; 0 = not computed yet (index 0 is never a colour mapping).
    private byte[]? _map;
    // 6-bit-per-channel buckets for colours that are not in the palette.
    private byte[]? _coarse;

    private GifPalette(IReadOnlyList<int> colors)
    {
        _rgb[0] = 0;
        int n = 1;
        foreach (int c in colors)
        {
            if (n >= Size) break;
            int rgb = c & 0xFFFFFF;
            if (_exact.ContainsKey(rgb)) continue;
            _rgb[n] = rgb;
            _exact[rgb] = (byte)n;
            n++;
        }
        _count = n;
        for (int i = n; i < Size; i++) _rgb[i] = 0;
    }

    /// <summary>Number of meaningful entries including the reserved index 0.</summary>
    public int Count => _count;

    /// <summary>0x00RRGGBB of an entry.</summary>
    public int this[int index] => _rgb[index];

    /// <summary>Builds the palette from a BGRA frame (top-down, stride = width * 4).</summary>
    public static GifPalette FromFrame(byte[] bgra, int pixelCount)
    {
        if (bgra == null) throw new ArgumentNullException(nameof(bgra));
        if (pixelCount < 0 || pixelCount * 4 > bgra.Length) throw new ArgumentOutOfRangeException(nameof(pixelCount));
        var counts = new Dictionary<int, int>();
        int last = -1, lastCount = 0;
        for (int i = 0, p = 0; i < pixelCount; i++, p += 4)
        {
            int rgb = bgra[p] | bgra[p + 1] << 8 | bgra[p + 2] << 16;
            // Runs of one colour are the norm on screens; count a run with one dictionary access.
            if (rgb == last)
            {
                lastCount++;
                continue;
            }
            Flush(counts, last, lastCount);
            last = rgb;
            lastCount = 1;
        }
        Flush(counts, last, lastCount);
        var frequent = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Take(MaxFrequentColors).Select(kv => kv.Key);
        return new GifPalette(frequent.Concat(Cube()).ToList());
    }

    /// <summary>A palette of exactly these colours (0x00RRGGBB) plus the cube; for tests.</summary>
    public static GifPalette FromColors(IEnumerable<int> colors) =>
        new GifPalette(colors.Take(MaxFrequentColors).Concat(Cube()).ToList());

    private static void Flush(Dictionary<int, int> counts, int rgb, int n)
    {
        if (n == 0) return;
        if (counts.TryGetValue(rgb, out int c)) counts[rgb] = c + n;
        else if (counts.Count < MaxDistinctTracked) counts[rgb] = n;
    }

    private static IEnumerable<int> Cube()
    {
        for (int r = 0; r < CubeLevels; r++)
            for (int g = 0; g < CubeLevels; g++)
                for (int b = 0; b < CubeLevels; b++)
                    yield return Level(r) << 16 | Level(g) << 8 | Level(b);
    }

    private static int Level(int i) => i * 255 / (CubeLevels - 1);

    /// <summary>The palette index (1..255) for a 0x??RRGGBB colour; the alpha byte is ignored.</summary>
    public byte Map(int rgb)
    {
        rgb &= 0xFFFFFF;
        var map = _map ??= new byte[1 << 24];
        byte index = map[rgb];
        if (index != 0) return index;
        index = _exact.TryGetValue(rgb, out byte exact) ? exact : MapCoarse(rgb);
        map[rgb] = index;
        return index;
    }

    private byte MapCoarse(int rgb)
    {
        int key = (rgb >> 18 & 0x3F) << 12 | (rgb >> 10 & 0x3F) << 6 | (rgb >> 2 & 0x3F);
        var coarse = _coarse ??= new byte[1 << 18];
        byte index = coarse[key];
        if (index != 0) return index;
        // Search from the bucket centre so every colour in the bucket gets the same answer.
        int r = (rgb >> 16 & 0xFC) | 2, g = (rgb >> 8 & 0xFC) | 2, b = (rgb & 0xFC) | 2;
        index = Nearest(r, g, b);
        coarse[key] = index;
        return index;
    }

    /// <summary>The closest entry (never index 0), weighted roughly by perceived brightness.</summary>
    public byte Nearest(int r, int g, int b)
    {
        int best = 1, bestDistance = int.MaxValue;
        for (int i = 1; i < _count; i++)
        {
            int c = _rgb[i];
            int dr = (c >> 16 & 0xFF) - r, dg = (c >> 8 & 0xFF) - g, db = (c & 0xFF) - b;
            int d = 3 * dr * dr + 4 * dg * dg + 2 * db * db;
            if (d < bestDistance)
            {
                bestDistance = d;
                best = i;
                if (d == 0) break;
            }
        }
        return (byte)best;
    }

    /// <summary>The colour table as GIF stores it: 256 × (R, G, B).</summary>
    public byte[] ToColorTable()
    {
        var table = new byte[Size * 3];
        for (int i = 0; i < Size; i++)
        {
            table[i * 3] = (byte)(_rgb[i] >> 16);
            table[i * 3 + 1] = (byte)(_rgb[i] >> 8);
            table[i * 3 + 2] = (byte)_rgb[i];
        }
        return table;
    }
}
