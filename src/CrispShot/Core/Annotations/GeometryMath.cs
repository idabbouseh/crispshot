using System;
using System.Collections.Generic;

namespace CrispShot.Core.Annotations;

/// <summary>Distance and containment helpers used by hit-testing.</summary>
public static class GeometryMath
{
    public static double DistanceToSegment(PointD p, PointD a, PointD b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        if (len2 <= 1e-12) return PointD.Distance(p, a);
        double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2;
        t = t < 0 ? 0 : t > 1 ? 1 : t;
        return PointD.Distance(p, new PointD(a.X + t * dx, a.Y + t * dy));
    }

    public static double DistanceToPolyline(PointD p, IReadOnlyList<PointD> points)
    {
        if (points.Count == 0) return double.PositiveInfinity;
        if (points.Count == 1) return PointD.Distance(p, points[0]);
        double best = double.PositiveInfinity;
        for (int i = 1; i < points.Count; i++) best = Math.Min(best, DistanceToSegment(p, points[i - 1], points[i]));
        return best;
    }

    /// <summary>Distance from the point to the rectangle's outline (0 on the edge).</summary>
    public static double DistanceToRectOutline(PointD p, RectD r)
    {
        bool inside = r.Contains(p);
        if (inside) return Math.Min(Math.Min(p.X - r.Left, r.Right - p.X), Math.Min(p.Y - r.Top, r.Bottom - p.Y));
        double dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
        double dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Normalised ellipse equation value: below 1 inside, 1 on the outline, above 1 outside.</summary>
    public static double EllipseValue(PointD p, RectD r)
    {
        double rx = Math.Max(r.Width / 2, 1e-6), ry = Math.Max(r.Height / 2, 1e-6);
        double nx = (p.X - r.Center.X) / rx, ny = (p.Y - r.Center.Y) / ry;
        return nx * nx + ny * ny;
    }

    /// <summary>Approximate distance from the point to the ellipse outline inscribed in the rectangle.</summary>
    public static double DistanceToEllipseOutline(PointD p, RectD r)
    {
        double rx = Math.Max(r.Width / 2, 1e-6), ry = Math.Max(r.Height / 2, 1e-6);
        var c = r.Center;
        double dx = p.X - c.X, dy = p.Y - c.Y;
        if (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9) return Math.Min(rx, ry);
        // The point on the ellipse along the ray from the centre; good enough near the outline,
        // which is the only place the answer matters for hit-testing.
        double angle = Math.Atan2(dy / ry, dx / rx);
        var onEllipse = new PointD(c.X + rx * Math.Cos(angle), c.Y + ry * Math.Sin(angle));
        return PointD.Distance(p, onEllipse);
    }

    public static bool PointInTriangle(PointD p, PointD a, PointD b, PointD c)
    {
        double d1 = Cross(p, a, b), d2 = Cross(p, b, c), d3 = Cross(p, c, a);
        bool hasNeg = d1 < 0 || d2 < 0 || d3 < 0;
        bool hasPos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(hasNeg && hasPos);
    }

    public static RectD BoundsOf(IReadOnlyList<PointD> points)
    {
        if (points.Count == 0) return default;
        double l = points[0].X, t = points[0].Y, r = l, b = t;
        for (int i = 1; i < points.Count; i++)
        {
            var p = points[i];
            if (p.X < l) l = p.X;
            if (p.X > r) r = p.X;
            if (p.Y < t) t = p.Y;
            if (p.Y > b) b = p.Y;
        }
        return RectD.FromLTRB(l, t, r, b);
    }

    private static double Cross(PointD p, PointD a, PointD b) => (p.X - b.X) * (a.Y - b.Y) - (a.X - b.X) * (p.Y - b.Y);
}
