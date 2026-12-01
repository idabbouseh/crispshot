using CrispShot.Core.Geometry;
using Xunit;

namespace CrispShot.Tests.Geometry;

public class RectITests
{
    [Fact]
    public void EdgesAreDerivedFromLocationAndSize()
    {
        var r = new RectI(-10, 5, 20, 30);
        Assert.Equal(-10, r.Left);
        Assert.Equal(5, r.Top);
        Assert.Equal(10, r.Right);
        Assert.Equal(35, r.Bottom);
        Assert.False(r.IsEmpty);
        Assert.Equal(new PointI(0, 20), r.Center);
    }

    [Fact]
    public void FromPointsNormalisesAnyCornerOrder()
    {
        var expected = new RectI(10, 20, 30, 40);
        Assert.Equal(expected, RectI.FromPoints(new PointI(10, 20), new PointI(40, 60)));
        Assert.Equal(expected, RectI.FromPoints(new PointI(40, 60), new PointI(10, 20)));
        Assert.Equal(expected, RectI.FromPoints(new PointI(40, 20), new PointI(10, 60)));
        Assert.True(RectI.FromPoints(new PointI(5, 5), new PointI(5, 5)).IsEmpty);
    }

    [Fact]
    public void FromLTRBMatchesConstructor() =>
        Assert.Equal(new RectI(1, 2, 3, 4), RectI.FromLTRB(1, 2, 4, 6));

    [Fact]
    public void IntersectReturnsOverlapOrEmpty()
    {
        var a = new RectI(0, 0, 100, 100);
        Assert.Equal(new RectI(50, 60, 50, 40), a.Intersect(new RectI(50, 60, 200, 200)));
        Assert.True(a.Intersect(new RectI(100, 0, 10, 10)).IsEmpty);
        Assert.True(a.Intersect(new RectI(-50, -50, 10, 10)).IsEmpty);
        Assert.True(a.IntersectsWith(new RectI(99, 99, 5, 5)));
        Assert.False(a.IntersectsWith(new RectI(100, 100, 5, 5)));
    }

    [Fact]
    public void UnionSpansBothAndIgnoresEmpty()
    {
        var a = new RectI(-1920, 0, 1920, 1080);
        var b = new RectI(0, -200, 2560, 1440);
        Assert.Equal(RectI.FromLTRB(-1920, -200, 2560, 1240), a.Union(b));
        Assert.Equal(a, a.Union(RectI.Empty));
        Assert.Equal(a, RectI.Empty.Union(a));
    }

    [Fact]
    public void ContainsUsesExclusiveRightAndBottom()
    {
        var r = new RectI(0, 0, 10, 10);
        Assert.True(r.Contains(new PointI(0, 0)));
        Assert.True(r.Contains(9, 9));
        Assert.False(r.Contains(10, 5));
        Assert.False(r.Contains(5, 10));
        Assert.True(r.Contains(new RectI(2, 2, 8, 8)));
        Assert.False(r.Contains(new RectI(2, 2, 9, 8)));
    }

    [Fact]
    public void OffsetAndInflate()
    {
        var r = new RectI(10, 10, 20, 20);
        Assert.Equal(new RectI(15, 5, 20, 20), r.Offset(5, -5));
        Assert.Equal(new RectI(8, 7, 24, 26), r.Inflate(2, 3));
        Assert.Equal(new RectI(25, 25, 0, 0), r.Inflate(-15, -15));
    }

    [Fact]
    public void EqualityAndHashCode()
    {
        Assert.Equal(new RectI(1, 2, 3, 4), new RectI(1, 2, 3, 4));
        Assert.True(new RectI(1, 2, 3, 4) != new RectI(1, 2, 3, 5));
        Assert.Equal(new RectI(1, 2, 3, 4).GetHashCode(), new RectI(1, 2, 3, 4).GetHashCode());
        Assert.Equal(new PointI(3, 4), new PointI(1, 1) + new PointI(2, 3));
        Assert.True(new SizeI(0, 5).IsEmpty);
    }
}
