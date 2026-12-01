using System;

namespace CrispShot.Core.Geometry;

/// <summary>An integer rectangle. Right and Bottom are exclusive (Right = X + Width).</summary>
public readonly struct RectI : IEquatable<RectI>
{
    public RectI(int x, int y, int width, int height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    public RectI(PointI location, SizeI size) : this(location.X, location.Y, size.Width, size.Height) { }

    public int X { get; }
    public int Y { get; }
    public int Width { get; }
    public int Height { get; }

    public int Left => X;
    public int Top => Y;
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public PointI Location => new PointI(X, Y);
    public SizeI Size => new SizeI(Width, Height);
    public PointI Center => new PointI(X + Width / 2, Y + Height / 2);
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public long Area => IsEmpty ? 0 : (long)Width * Height;

    public static RectI Empty => default;

    public static RectI FromLTRB(int left, int top, int right, int bottom) =>
        new RectI(left, top, right - left, bottom - top);

    /// <summary>The rectangle spanned by two corner points in any order, normalised so Width and
    /// Height are never negative (a drag from (10,10) to (20,20) gives 10 x 10).</summary>
    public static RectI FromPoints(PointI a, PointI b)
    {
        int left = Math.Min(a.X, b.X);
        int top = Math.Min(a.Y, b.Y);
        int right = Math.Max(a.X, b.X);
        int bottom = Math.Max(a.Y, b.Y);
        return FromLTRB(left, top, right, bottom);
    }

    public bool Contains(PointI p) => Contains(p.X, p.Y);

    public bool Contains(int x, int y) => x >= X && y >= Y && x < Right && y < Bottom;

    public bool Contains(RectI r) => !r.IsEmpty && r.X >= X && r.Y >= Y && r.Right <= Right && r.Bottom <= Bottom;

    public bool IntersectsWith(RectI r) =>
        !IsEmpty && !r.IsEmpty && r.X < Right && X < r.Right && r.Y < Bottom && Y < r.Bottom;

    /// <summary>The overlap of both rectangles, or <see cref="Empty"/> when they do not overlap.</summary>
    public RectI Intersect(RectI r)
    {
        int left = Math.Max(X, r.X);
        int top = Math.Max(Y, r.Y);
        int right = Math.Min(Right, r.Right);
        int bottom = Math.Min(Bottom, r.Bottom);
        return right > left && bottom > top ? FromLTRB(left, top, right, bottom) : Empty;
    }

    /// <summary>The smallest rectangle containing both. An empty operand is ignored.</summary>
    public RectI Union(RectI r)
    {
        if (IsEmpty) return r;
        if (r.IsEmpty) return this;
        return FromLTRB(Math.Min(X, r.X), Math.Min(Y, r.Y), Math.Max(Right, r.Right), Math.Max(Bottom, r.Bottom));
    }

    public RectI Offset(int dx, int dy) => new RectI(X + dx, Y + dy, Width, Height);

    public RectI Offset(PointI delta) => Offset(delta.X, delta.Y);

    /// <summary>Grows each side by dx / dy (shrinks for negative values, never below zero size).</summary>
    public RectI Inflate(int dx, int dy) =>
        new RectI(X - dx, Y - dy, Math.Max(0, Width + 2 * dx), Math.Max(0, Height + 2 * dy));

    public bool Equals(RectI other) => X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;
    public override bool Equals(object? obj) => obj is RectI other && Equals(other);
    public override int GetHashCode() => unchecked((((X * 397) ^ Y) * 397 ^ Width) * 397 ^ Height);
    public override string ToString() => X + "," + Y + " " + Width + "x" + Height;

    public static bool operator ==(RectI a, RectI b) => a.Equals(b);
    public static bool operator !=(RectI a, RectI b) => !a.Equals(b);
}
