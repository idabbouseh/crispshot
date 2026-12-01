using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;

namespace CrispShot.Tests.Stitching;

/// <summary>A tall deterministic page plus a simulated viewport that scrolls over it.</summary>
internal sealed class SyntheticPage
{
    public SyntheticPage(int width, int height, int seed, int repeatFrom = -1, int repeatTo = -1, int repeatPeriod = 24, int maxBlankRun = 40)
    {
        Image = new PixelBuffer(width, height);
        var rng = new Random(seed);
        int y = 0;
        while (y < height)
        {
            bool blank = rng.Next(5) == 0;
            int lineHeight = blank ? rng.Next(4, maxBlankRun + 1) : rng.Next(6, 25);
            uint background = blank ? 0xFFFFFFFFu : 0xFF000000u | (uint)rng.Next(0x404040, 0xFFFFFF);
            int lineSeed = rng.Next();
            for (int r = 0; r < lineHeight && y < height; r++, y++)
            {
                for (int x = 0; x < width; x++)
                {
                    uint px = background;
                    // "Text": a pseudo-random dot pattern that differs per row inside the line.
                    if (!blank && Mix(lineSeed, x / 2, r) % 5 == 0) px = 0xFF000000u | (Mix(lineSeed, x, r) & 0x3F3F3F);
                    Image.SetPixel(x, y, px);
                }
            }
        }
        if (repeatFrom >= 0)
        {
            // Rows [repeatFrom, repeatTo) repeat a block of repeatPeriod distinct rows: identical
            // content that matches at several offsets.
            for (int r = repeatFrom; r < Math.Min(repeatTo, height); r++)
            {
                int k = (r - repeatFrom) % repeatPeriod;
                for (int x = 0; x < width; x++)
                    Image.SetPixel(x, r, Mix(seed, x / 3, k) % 4 == 0 ? 0xFF202020u : 0xFFF0F0F0u - (uint)(k * 0x010101));
            }
        }
    }

    public PixelBuffer Image { get; }
    public int Width => Image.Width;
    public int Height => Image.Height;

    public static uint Mix(int a, int b, int c)
    {
        unchecked
        {
            uint h = (uint)a * 0x9E3779B1u ^ (uint)b * 0x85EBCA77u ^ (uint)c * 0xC2B2AE3Du;
            h ^= h >> 15;
            h *= 0x2C1B3C6Du;
            h ^= h >> 12;
            return h;
        }
    }
}

/// <summary>What the simulated screen looks like around the page.</summary>
internal sealed class Viewport
{
    public int Height { get; set; } = 300;
    public int Header { get; set; }
    public int Footer { get; set; }
    /// <summary>Scroll bar columns at the right edge (0 = none).</summary>
    public int Scrollbar { get; set; }
    /// <summary>Half-height of a hover highlight around the middle row (0 = none).</summary>
    public int NoiseHalfHeight { get; set; }

    public int ContentHeight => Height - Header - Footer;

    public PixelBuffer Frame(SyntheticPage page, int pos)
    {
        int w = page.Width;
        var frame = new PixelBuffer(w, Height);
        for (int y = 0; y < Header; y++)
            for (int x = 0; x < w; x++) frame.SetPixel(x, y, 0xFF000000u | (SyntheticPage.Mix(7, x / 3, y) & 0x7F7FFF));
        for (int y = 0; y < Footer; y++)
            for (int x = 0; x < w; x++) frame.SetPixel(x, Height - Footer + y, 0xFF000000u | (SyntheticPage.Mix(11, x / 4, y) & 0xFF7F7F));
        page.Image.Crop(new RectI(0, pos, w, ContentHeight)).CopyTo(frame, new PointI(0, Header));
        if (Scrollbar > 0)
        {
            int track = ContentHeight;
            int thumb = Math.Max(10, track * ContentHeight / page.Height);
            int thumbTop = (int)((long)(track - thumb) * pos / Math.Max(1, page.Height - ContentHeight));
            for (int y = 0; y < track; y++)
                for (int x = w - Scrollbar; x < w; x++)
                    frame.SetPixel(x, Header + y, y >= thumbTop && y < thumbTop + thumb ? 0xFF606060u : 0xFFE8E8E8u);
        }
        if (NoiseHalfHeight > 0)
        {
            int mid = Height / 2;
            for (int y = mid - NoiseHalfHeight; y < mid + NoiseHalfHeight; y++)
                for (int x = 0; x < w - Scrollbar; x++) frame.SetPixel(x, y, frame.GetPixel(x, y) ^ 0x00303030u);
        }
        return frame;
    }

    /// <summary>The ideal result: header, the whole page, footer; without the scroll bar.</summary>
    public PixelBuffer Expected(SyntheticPage page)
    {
        int w = page.Width - Scrollbar;
        var result = new PixelBuffer(w, Header + page.Height + Footer);
        var top = Frame(page, 0);
        var bottom = Frame(page, page.Height - ContentHeight);
        if (Header > 0) top.Crop(new RectI(0, 0, w, Header)).CopyTo(result, new PointI(0, 0));
        page.Image.Crop(new RectI(0, 0, w, page.Height)).CopyTo(result, new PointI(0, Header));
        if (Footer > 0) bottom.Crop(new RectI(0, Height - Footer, w, Footer)).CopyTo(result, new PointI(0, Header + page.Height));
        return result;
    }

    /// <summary>Scroll positions for the given steps, clamped at the end of the page, followed by
    /// one more frame at the end (the "did not move" frame).</summary>
    public IEnumerable<int> Positions(SyntheticPage page, IEnumerable<int> steps)
    {
        int max = page.Height - ContentHeight;
        int pos = 0;
        yield return pos;
        foreach (int s in steps)
        {
            pos = Math.Min(max, pos + s);
            yield return pos;
            if (pos == max) break;
        }
        yield return pos;
    }
}
