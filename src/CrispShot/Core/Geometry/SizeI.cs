using System;

namespace CrispShot.Core.Geometry;

public readonly struct SizeI : IEquatable<SizeI>
{
    public SizeI(int width, int height)
    {
        Width = width;
        Height = height;
    }

    public int Width { get; }
    public int Height { get; }

    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Equals(SizeI other) => Width == other.Width && Height == other.Height;
    public override bool Equals(object? obj) => obj is SizeI other && Equals(other);
    public override int GetHashCode() => unchecked((Width * 397) ^ Height);
    public override string ToString() => Width + "x" + Height;

    public static bool operator ==(SizeI a, SizeI b) => a.Equals(b);
    public static bool operator !=(SizeI a, SizeI b) => !a.Equals(b);
}
