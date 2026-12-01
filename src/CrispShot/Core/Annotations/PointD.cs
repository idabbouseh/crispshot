using System;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Annotations;

/// <summary>A point in image-pixel coordinates (sub-pixel precision; (0,0) is the top-left corner
/// of the base image's top-left pixel).</summary>
public readonly struct PointD : IEquatable<PointD>
{
    public PointD(double x, double y)
    {
        X = x;
        Y = y;
    }

    public double X { get; }
    public double Y { get; }

    public double Length => Math.Sqrt(X * X + Y * Y);

    public PointD Offset(double dx, double dy) => new PointD(X + dx, Y + dy);

    public static double Distance(PointD a, PointD b) => (a - b).Length;

    public bool Equals(PointD other) => X.Equals(other.X) && Y.Equals(other.Y);
    public override bool Equals(object? obj) => obj is PointD other && Equals(other);
    public override int GetHashCode() => unchecked((X.GetHashCode() * 397) ^ Y.GetHashCode());
    public override string ToString() => X.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "," +
                                         Y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    public static bool operator ==(PointD a, PointD b) => a.Equals(b);
    public static bool operator !=(PointD a, PointD b) => !a.Equals(b);
    public static PointD operator +(PointD a, PointD b) => new PointD(a.X + b.X, a.Y + b.Y);
    public static PointD operator -(PointD a, PointD b) => new PointD(a.X - b.X, a.Y - b.Y);
    public static PointD operator *(PointD a, double f) => new PointD(a.X * f, a.Y * f);
}

/// <summary>A rectangle in image-pixel coordinates. Width and Height are never negative when
/// built with <see cref="FromPoints"/>.</summary>
public readonly struct RectD : IEquatable<RectD>
{
    public RectD(double x, double y, double width, double height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public PointD TopLeft => new PointD(X, Y);
    public PointD BottomRight => new PointD(Right, Bottom);
    public PointD Center => new PointD(X + Width / 2, Y + Height / 2);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public static RectD FromPoints(PointD a, PointD b) =>
        FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    public static RectD FromLTRB(double left, double top, double right, double bottom) =>
        new RectD(left, top, right - left, bottom - top);

    public static RectD FromRectI(RectI r) => new RectD(r.X, r.Y, r.Width, r.Height);

    public bool Contains(PointD p) => p.X >= X && p.Y >= Y && p.X <= Right && p.Y <= Bottom;

    public RectD Inflate(double d) => new RectD(X - d, Y - d, Math.Max(0, Width + 2 * d), Math.Max(0, Height + 2 * d));

    public RectD Offset(double dx, double dy) => new RectD(X + dx, Y + dy, Width, Height);

    public RectD Union(RectD r) => FromLTRB(Math.Min(X, r.X), Math.Min(Y, r.Y), Math.Max(Right, r.Right), Math.Max(Bottom, r.Bottom));

    /// <summary>The smallest integer rectangle that covers this one.</summary>
    public RectI ToOuterRectI() => RectI.FromLTRB((int)Math.Floor(X), (int)Math.Floor(Y), (int)Math.Ceiling(Right), (int)Math.Ceiling(Bottom));

    /// <summary>Rounds every edge to the nearest pixel boundary.</summary>
    public RectI ToRoundedRectI() => RectI.FromLTRB((int)Math.Round(X), (int)Math.Round(Y), (int)Math.Round(Right), (int)Math.Round(Bottom));

    public bool Equals(RectD other) => X.Equals(other.X) && Y.Equals(other.Y) && Width.Equals(other.Width) && Height.Equals(other.Height);
    public override bool Equals(object? obj) => obj is RectD other && Equals(other);
    public override int GetHashCode() => unchecked((((X.GetHashCode() * 397) ^ Y.GetHashCode()) * 397 ^ Width.GetHashCode()) * 397 ^ Height.GetHashCode());
    public override string ToString() => X + "," + Y + " " + Width + "x" + Height;

    public static bool operator ==(RectD a, RectD b) => a.Equals(b);
    public static bool operator !=(RectD a, RectD b) => !a.Equals(b);
}
