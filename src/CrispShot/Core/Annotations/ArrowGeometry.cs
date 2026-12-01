using System;

namespace CrispShot.Core.Annotations;

/// <summary>The arrowhead of an arrow: a filled triangle whose tip is the arrow's end point, plus
/// where the shaft stops so its round cap stays hidden inside the head.</summary>
public readonly struct ArrowHead
{
    public ArrowHead(PointD tip, PointD left, PointD right, PointD shaftEnd, double length, double halfWidth)
    {
        Tip = tip;
        Left = left;
        Right = right;
        ShaftEnd = shaftEnd;
        Length = length;
        HalfWidth = halfWidth;
    }

    public PointD Tip { get; }
    /// <summary>Base corner on the left of the direction of travel (screen coordinates, y down).</summary>
    public PointD Left { get; }
    public PointD Right { get; }
    /// <summary>Where the shaft line ends (inside the head).</summary>
    public PointD ShaftEnd { get; }
    public double Length { get; }
    public double HalfWidth { get; }
    public PointD BaseCenter => new PointD((Left.X + Right.X) / 2, (Left.Y + Right.Y) / 2);
}

public static class ArrowGeometry
{
    /// <summary>Head length relative to the stroke width, and its minimum.</summary>
    public const double LengthFactor = 4.0;
    public const double MinLength = 12.0;
    /// <summary>Half the head's base width relative to its length (about a 62 degree tip).</summary>
    public const double WidthRatio = 0.6;
    /// <summary>The head never takes more than this share of the arrow's length.</summary>
    public const double MaxShare = 0.6;

    public static ArrowHead Compute(PointD start, PointD end, double strokeWidth)
    {
        var d = end - start;
        double len = d.Length;
        var dir = len > 1e-9 ? d * (1 / len) : new PointD(1, 0);
        double headLen = Math.Max(MinLength, strokeWidth * LengthFactor);
        if (len > 0 && headLen > len * MaxShare) headLen = len * MaxShare;
        double halfWidth = Math.Max(headLen * WidthRatio, strokeWidth * 0.75);
        var baseCenter = end - dir * headLen;
        // Perpendicular (rotate dir by -90 degrees in y-down coordinates = left of travel).
        var normal = new PointD(dir.Y, -dir.X);
        var left = baseCenter + normal * halfWidth;
        var right = baseCenter - normal * halfWidth;
        // Stop the shaft a little inside the head: past the base so no gap shows, but far enough
        // from the tip that the round cap (radius strokeWidth / 2) cannot poke out of the sides.
        double inset = Math.Min(headLen * 0.5, Math.Max(0, headLen - strokeWidth));
        var shaftEnd = len > 1e-9 ? end - dir * (headLen - inset * 0.5) : end;
        return new ArrowHead(end, left, right, shaftEnd, headLen, halfWidth);
    }
}
