using System;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Ocr;

/// <summary>Places a small window (result window, progress HUD) next to a screen region, in
/// physical pixels, preferring a spot that does not cover the region.</summary>
public static class AnchoredPlacement
{
    /// <summary>
    /// Below the region, else above, else to the right, else to the left, each aligned with the
    /// region's edge and kept inside <paramref name="workArea"/>. When nothing fits outside (a
    /// full-screen region), the window goes inside the region at its bottom centre.
    /// </summary>
    public static RectI Place(RectI anchor, SizeI size, RectI workArea, int gap)
    {
        int w = Math.Min(size.Width, workArea.Width), h = Math.Min(size.Height, workArea.Height);
        int x = Clamp(anchor.X, workArea.Left, workArea.Right - w);
        int y = Clamp(anchor.Y, workArea.Top, workArea.Bottom - h);
        if (anchor.Bottom + gap + h <= workArea.Bottom) return new RectI(x, anchor.Bottom + gap, w, h);
        if (anchor.Top - gap - h >= workArea.Top) return new RectI(x, anchor.Top - gap - h, w, h);
        if (anchor.Right + gap + w <= workArea.Right) return new RectI(anchor.Right + gap, y, w, h);
        if (anchor.Left - gap - w >= workArea.Left) return new RectI(anchor.Left - gap - w, y, w, h);
        var inside = anchor.Intersect(workArea);
        if (inside.IsEmpty) inside = workArea;
        return new RectI(
            Clamp(inside.X + (inside.Width - w) / 2, workArea.Left, workArea.Right - w),
            Clamp(inside.Bottom - gap - h, workArea.Top, workArea.Bottom - h), w, h);
    }

    private static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? Math.Max(min, max) : v);
}
