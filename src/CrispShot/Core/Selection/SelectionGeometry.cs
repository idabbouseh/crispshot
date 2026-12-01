using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Selection;

/// <summary>Handles of an adjustable selection: hit-testing, drawing positions and resizing.</summary>
public static class SelectionHandles
{
    private static readonly HandleKind[] Order =
    {
        HandleKind.TopLeft, HandleKind.Top, HandleKind.TopRight, HandleKind.Right,
        HandleKind.BottomRight, HandleKind.Bottom, HandleKind.BottomLeft, HandleKind.Left,
    };

    /// <summary>The eight handles in drawing order.</summary>
    public static IReadOnlyList<HandleKind> All => Order;

    /// <summary>The square of a handle, <paramref name="size"/> pixels wide, centred on its corner or edge midpoint.</summary>
    public static RectI HandleRect(RectI selection, HandleKind handle, int size)
    {
        var c = Anchor(selection, handle);
        return new RectI(c.X - size / 2, c.Y - size / 2, size, size);
    }

    /// <summary>
    /// Which handle the point grabs. Corners win over edges, edges over the inside; a point within
    /// <paramref name="tolerance"/> pixels of an edge grabs that edge. Small selections keep a
    /// grabbable inside: edges never claim more than a third of the width or height.
    /// </summary>
    public static HandleKind HitTest(RectI selection, PointI p, int tolerance)
    {
        if (selection.IsEmpty) return HandleKind.None;
        int tx = Math.Max(1, Math.Min(tolerance, selection.Width / 3));
        int ty = Math.Max(1, Math.Min(tolerance, selection.Height / 3));
        // Outside the selection the full tolerance applies; inside it is limited as above.
        bool nearLeft = p.X >= selection.Left - tolerance && p.X < selection.Left + tx;
        bool nearRight = p.X >= selection.Right - tx && p.X < selection.Right + tolerance;
        bool nearTop = p.Y >= selection.Top - tolerance && p.Y < selection.Top + ty;
        bool nearBottom = p.Y >= selection.Bottom - ty && p.Y < selection.Bottom + tolerance;
        bool withinX = p.X >= selection.Left - tolerance && p.X < selection.Right + tolerance;
        bool withinY = p.Y >= selection.Top - tolerance && p.Y < selection.Bottom + tolerance;
        if (!withinX || !withinY) return HandleKind.None;

        if (nearTop && nearLeft) return HandleKind.TopLeft;
        if (nearTop && nearRight) return HandleKind.TopRight;
        if (nearBottom && nearLeft) return HandleKind.BottomLeft;
        if (nearBottom && nearRight) return HandleKind.BottomRight;
        if (nearTop) return HandleKind.Top;
        if (nearBottom) return HandleKind.Bottom;
        if (nearLeft) return HandleKind.Left;
        if (nearRight) return HandleKind.Right;
        return selection.Contains(p) ? HandleKind.Move : HandleKind.None;
    }

    /// <summary>
    /// The selection after dragging <paramref name="handle"/> by <paramref name="delta"/>:
    /// Move shifts it (kept inside <paramref name="bounds"/>), the others move their edges
    /// (clamped to the bounds). Dragging an edge past the opposite one flips the rectangle.
    /// Never smaller than 1 x 1.
    /// </summary>
    public static RectI Apply(RectI start, HandleKind handle, PointI delta, RectI bounds)
    {
        if (handle == HandleKind.None) return start;
        if (handle == HandleKind.Move)
        {
            int x = Math.Max(bounds.Left, Math.Min(bounds.Right - start.Width, start.X + delta.X));
            int y = Math.Max(bounds.Top, Math.Min(bounds.Bottom - start.Height, start.Y + delta.Y));
            return new RectI(x, y, start.Width, start.Height);
        }
        int l = start.Left, t = start.Top, r = start.Right, b = start.Bottom;
        if (handle == HandleKind.Left || handle == HandleKind.TopLeft || handle == HandleKind.BottomLeft) l += delta.X;
        if (handle == HandleKind.Right || handle == HandleKind.TopRight || handle == HandleKind.BottomRight) r += delta.X;
        if (handle == HandleKind.Top || handle == HandleKind.TopLeft || handle == HandleKind.TopRight) t += delta.Y;
        if (handle == HandleKind.Bottom || handle == HandleKind.BottomLeft || handle == HandleKind.BottomRight) b += delta.Y;
        l = Clamp(l, bounds.Left, bounds.Right);
        r = Clamp(r, bounds.Left, bounds.Right);
        t = Clamp(t, bounds.Top, bounds.Bottom);
        b = Clamp(b, bounds.Top, bounds.Bottom);
        int left = Math.Min(l, r), right = Math.Max(l, r), top = Math.Min(t, b), bottom = Math.Max(t, b);
        if (right == left)
        {
            if (right < bounds.Right) right++;
            else left--;
        }
        if (bottom == top)
        {
            if (bottom < bounds.Bottom) bottom++;
            else top--;
        }
        return RectI.FromLTRB(left, top, right, bottom);
    }

    private static PointI Anchor(RectI r, HandleKind h)
    {
        int cx = r.Left + r.Width / 2, cy = r.Top + r.Height / 2;
        switch (h)
        {
            case HandleKind.TopLeft: return new PointI(r.Left, r.Top);
            case HandleKind.Top: return new PointI(cx, r.Top);
            case HandleKind.TopRight: return new PointI(r.Right, r.Top);
            case HandleKind.Right: return new PointI(r.Right, cy);
            case HandleKind.BottomRight: return new PointI(r.Right, r.Bottom);
            case HandleKind.Bottom: return new PointI(cx, r.Bottom);
            case HandleKind.BottomLeft: return new PointI(r.Left, r.Bottom);
            case HandleKind.Left: return new PointI(r.Left, cy);
            default: return new PointI(cx, cy);
        }
    }

    private static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
}

/// <summary>Where the overlay's decorations go. All values are physical pixels.</summary>
public static class OverlayPlacement
{
    /// <summary>
    /// The size label: above the selection, left-aligned, <paramref name="gap"/> pixels away. When
    /// there is no room above on the monitor it goes inside the top-left corner; when the
    /// selection is too small for that too, below it. Always kept on the monitor.
    /// </summary>
    public static RectI SizeLabel(RectI selection, SizeI label, RectI monitor, int gap)
    {
        int x = selection.Left;
        int y = selection.Top - gap - label.Height;
        if (y < monitor.Top)
        {
            bool fitsInside = selection.Height >= label.Height + 2 * gap && selection.Width >= label.Width + 2 * gap;
            y = fitsInside || selection.Bottom + gap + label.Height > monitor.Bottom
                ? selection.Top + gap
                : selection.Bottom + gap;
            if (fitsInside) x = selection.Left + gap;
        }
        return KeepInside(new RectI(x, y, label.Width, label.Height), monitor);
    }

    /// <summary>
    /// The magnifier: below-right of the cursor by <paramref name="offset"/>; it flips to the left
    /// near the right edge of the monitor and above near the bottom edge.
    /// </summary>
    public static RectI Magnifier(PointI cursor, SizeI size, RectI monitor, int offset)
    {
        int x = cursor.X + offset;
        if (x + size.Width > monitor.Right) x = cursor.X - offset - size.Width;
        int y = cursor.Y + offset;
        if (y + size.Height > monitor.Bottom) y = cursor.Y - offset - size.Height;
        return KeepInside(new RectI(x, y, size.Width, size.Height), monitor);
    }

    /// <summary>The hint bar: bottom centre of the monitor; it moves to the top centre while the
    /// cursor (or <paramref name="avoid"/>, the magnifier) is over or near its usual place, so it
    /// never hides what is being selected or the magnifier.</summary>
    public static RectI HintBar(SizeI size, RectI monitor, int margin, PointI cursor, RectI avoid = default)
    {
        int x = monitor.Left + (monitor.Width - size.Width) / 2;
        var bottom = KeepInside(new RectI(x, monitor.Bottom - margin - size.Height, size.Width, size.Height), monitor);
        var zone = bottom.Inflate(margin, margin);
        if (!zone.Contains(cursor) && !zone.IntersectsWith(avoid)) return bottom;
        return KeepInside(new RectI(x, monitor.Top + margin, size.Width, size.Height), monitor);
    }

    /// <summary>The rectangle shifted to lie inside the area (pinned to its top-left when larger).</summary>
    public static RectI KeepInside(RectI r, RectI area)
    {
        int x = Math.Max(area.Left, Math.Min(area.Right - r.Width, r.X));
        int y = Math.Max(area.Top, Math.Min(area.Bottom - r.Height, r.Y));
        return new RectI(x, y, r.Width, r.Height);
    }
}

/// <summary>Rectangle arithmetic for partial repaints.</summary>
public static class DirtyRegion
{
    /// <summary>The parts of <paramref name="a"/> outside <paramref name="b"/> (up to four rectangles).</summary>
    public static List<RectI> Subtract(RectI a, RectI b)
    {
        var result = new List<RectI>(4);
        if (a.IsEmpty) return result;
        var i = a.Intersect(b);
        if (i.IsEmpty)
        {
            result.Add(a);
            return result;
        }
        if (i.Top > a.Top) result.Add(RectI.FromLTRB(a.Left, a.Top, a.Right, i.Top));
        if (i.Bottom < a.Bottom) result.Add(RectI.FromLTRB(a.Left, i.Bottom, a.Right, a.Bottom));
        if (i.Left > a.Left) result.Add(RectI.FromLTRB(a.Left, i.Top, i.Left, i.Bottom));
        if (i.Right < a.Right) result.Add(RectI.FromLTRB(i.Right, i.Top, a.Right, i.Bottom));
        return result;
    }

    /// <summary>The band of width <paramref name="thickness"/> on both sides of the rectangle's
    /// outline (where its border is drawn), as up to four rectangles.</summary>
    public static List<RectI> Frame(RectI r, int thickness)
    {
        var result = new List<RectI>(4);
        if (r.IsEmpty) return result;
        var outer = r.Inflate(thickness, thickness);
        var inner = r.Inflate(-thickness, -thickness);
        if (inner.IsEmpty)
        {
            result.Add(outer);
            return result;
        }
        return Subtract(outer, inner);
    }

    /// <summary>
    /// The area that changes when a bright rectangle (with its border) moves from
    /// <paramref name="before"/> to <paramref name="after"/>: both outlines plus whatever
    /// switched between dimmed and bright.
    /// </summary>
    public static List<RectI> ForHighlightChange(RectI before, RectI after, int borderThickness)
    {
        var result = new List<RectI>();
        if (before == after) return result;
        result.AddRange(Frame(before, borderThickness));
        result.AddRange(Frame(after, borderThickness));
        result.AddRange(Subtract(before, after));
        result.AddRange(Subtract(after, before));
        return result;
    }

    /// <summary>
    /// Merges rectangles that overlap or nearly touch, so a repaint covers a few compact areas
    /// instead of either many tiny ones or one huge bounding box. Two rectangles merge when their
    /// union is not much larger than the two together. Empty rectangles are dropped.
    /// </summary>
    public static List<RectI> Coalesce(IEnumerable<RectI> rects, double maxWaste = 1.5)
    {
        var list = new List<RectI>();
        foreach (var r in rects)
        {
            if (!r.IsEmpty) list.Add(r);
        }
        bool merged = true;
        while (merged)
        {
            merged = false;
            for (int i = 0; i < list.Count && !merged; i++)
            {
                for (int j = i + 1; j < list.Count; j++)
                {
                    var u = list[i].Union(list[j]);
                    if (u.Area <= (list[i].Area + list[j].Area) * maxWaste || list[i].IntersectsWith(list[j]) && u.Area <= (list[i].Area + list[j].Area) * 2)
                    {
                        list[i] = u;
                        list.RemoveAt(j);
                        merged = true;
                        break;
                    }
                }
            }
        }
        return list;
    }
}
