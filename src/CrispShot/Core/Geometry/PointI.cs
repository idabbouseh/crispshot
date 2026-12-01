using System;

namespace CrispShot.Core.Geometry;

/// <summary>An integer point, in physical pixels unless stated otherwise.</summary>
public readonly struct PointI : IEquatable<PointI>
{
    public PointI(int x, int y)
    {
        X = x;
        Y = y;
    }

    public int X { get; }
    public int Y { get; }

    public static PointI Empty => default;

    public PointI Offset(int dx, int dy) => new PointI(X + dx, Y + dy);

    public bool Equals(PointI other) => X == other.X && Y == other.Y;
    public override bool Equals(object? obj) => obj is PointI other && Equals(other);
    public override int GetHashCode() => unchecked((X * 397) ^ Y);
    public override string ToString() => X + "," + Y;

    public static bool operator ==(PointI a, PointI b) => a.Equals(b);
    public static bool operator !=(PointI a, PointI b) => !a.Equals(b);
    public static PointI operator +(PointI a, PointI b) => new PointI(a.X + b.X, a.Y + b.Y);
    public static PointI operator -(PointI a, PointI b) => new PointI(a.X - b.X, a.Y - b.Y);
}
