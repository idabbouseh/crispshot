using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Annotations;

public enum HandleKind { None, Start, End, TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left }

/// <summary>A drag handle of a selected annotation, in image pixels.</summary>
public readonly struct Handle
{
    public Handle(HandleKind kind, PointD position)
    {
        Kind = kind;
        Position = position;
    }

    public HandleKind Kind { get; }
    public PointD Position { get; }
}

/// <summary>Where an annotation's resize handles are and what dragging one does.</summary>
public static class Handles
{
    private static readonly HandleKind[] BoxKinds =
    {
        HandleKind.TopLeft, HandleKind.Top, HandleKind.TopRight, HandleKind.Right,
        HandleKind.BottomRight, HandleKind.Bottom, HandleKind.BottomLeft, HandleKind.Left,
    };

    /// <summary>Lines and arrows: both ends. Boxes and pen strokes: eight handles on the bounding
    /// box. Text and step badges: none (they move; their size comes from the properties).</summary>
    public static IReadOnlyList<Handle> For(Annotation annotation)
    {
        switch (annotation)
        {
            case LineAnnotation line:
                return new[] { new Handle(HandleKind.Start, line.Start), new Handle(HandleKind.End, line.End) };
            case BoxAnnotation box:
                return ForRect(box.Rect);
            case PenAnnotation pen when pen.Points.Count > 1:
                return ForRect(pen.Bounds);
            default:
                return Array.Empty<Handle>();
        }
    }

    public static IReadOnlyList<Handle> ForRect(RectD r)
    {
        var list = new Handle[BoxKinds.Length];
        for (int i = 0; i < BoxKinds.Length; i++) list[i] = new Handle(BoxKinds[i], PositionOn(r, BoxKinds[i]));
        return list;
    }

    public static PointD PositionOn(RectD r, HandleKind kind) => kind switch
    {
        HandleKind.TopLeft => new PointD(r.Left, r.Top),
        HandleKind.Top => new PointD(r.Center.X, r.Top),
        HandleKind.TopRight => new PointD(r.Right, r.Top),
        HandleKind.Right => new PointD(r.Right, r.Center.Y),
        HandleKind.BottomRight => new PointD(r.Right, r.Bottom),
        HandleKind.Bottom => new PointD(r.Center.X, r.Bottom),
        HandleKind.BottomLeft => new PointD(r.Left, r.Bottom),
        HandleKind.Left => new PointD(r.Left, r.Center.Y),
        _ => r.Center,
    };

    /// <summary>The handle within <paramref name="radius"/> image pixels of the point, nearest first.</summary>
    public static HandleKind HitTest(Annotation annotation, PointD p, double radius) => HitTest(For(annotation), p, radius);

    public static HandleKind HitTest(IReadOnlyList<Handle> handles, PointD p, double radius)
    {
        var best = HandleKind.None;
        double bestDistance = double.MaxValue;
        foreach (var h in handles)
        {
            double d = Math.Max(Math.Abs(h.Position.X - p.X), Math.Abs(h.Position.Y - p.Y));
            if (d <= radius && d < bestDistance)
            {
                best = h.Kind;
                bestDistance = d;
            }
        }
        return best;
    }

    /// <summary>Moves one handle of <paramref name="annotation"/> (mutated in place: pass a clone)
    /// to <paramref name="to"/>. Box edges may cross over; the rectangle is normalised.</summary>
    public static void Drag(Annotation annotation, HandleKind handle, PointD to)
    {
        switch (annotation)
        {
            case LineAnnotation line:
                if (handle == HandleKind.Start) line.Start = to;
                else if (handle == HandleKind.End) line.End = to;
                break;
            case BoxAnnotation box:
                box.Rect = DragRect(box.Rect, handle, to);
                break;
            case PenAnnotation pen:
                var from = pen.Bounds;
                pen.MapPoints(from, DragRect(from, handle, to));
                break;
        }
    }

    /// <summary>The rectangle after moving one of its handles (normalised).</summary>
    public static RectD DragRect(RectD r, HandleKind handle, PointD to)
    {
        double l = r.Left, t = r.Top, rr = r.Right, b = r.Bottom;
        switch (handle)
        {
            case HandleKind.TopLeft: l = to.X; t = to.Y; break;
            case HandleKind.Top: t = to.Y; break;
            case HandleKind.TopRight: rr = to.X; t = to.Y; break;
            case HandleKind.Right: rr = to.X; break;
            case HandleKind.BottomRight: rr = to.X; b = to.Y; break;
            case HandleKind.Bottom: b = to.Y; break;
            case HandleKind.BottomLeft: l = to.X; b = to.Y; break;
            case HandleKind.Left: l = to.X; break;
        }
        return RectD.FromPoints(new PointD(l, t), new PointD(rr, b));
    }

    /// <summary>The crop rectangle after dragging one of its handles: snapped to whole pixels,
    /// kept inside the image and at least 1 x 1.</summary>
    public static RectI DragCrop(RectI crop, HandleKind handle, PointD to, SizeI image)
    {
        var r = DragRect(RectD.FromRectI(crop), handle, new PointD(Math.Round(to.X), Math.Round(to.Y))).ToRoundedRectI();
        r = r.Intersect(new RectI(0, 0, image.Width, image.Height));
        return r.IsEmpty ? crop : r;
    }
}
