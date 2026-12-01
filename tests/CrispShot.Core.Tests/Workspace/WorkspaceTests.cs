using System.Collections.Generic;
using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Workspace;
using Xunit;

namespace CrispShot.Tests.Workspace;

public class SessionBudgetTests
{
    private static SessionUsage U(int id, long mb, long used, bool current = false) =>
        new SessionUsage(id, mb * 1024 * 1024, used, current);

    [Fact]
    public void WithinBudgetNothingIsEvicted() =>
        Assert.Empty(SessionBudget.SelectEvictions(Enumerable.Range(1, 12).Select(i => U(i, 10, i))));

    [Fact]
    public void ThirteenthItemEvictsTheLeastRecentlyUsed()
    {
        var items = Enumerable.Range(1, 13).Select(i => U(i, 1, i == 5 ? 0 : i)).ToList();
        Assert.Equal(new[] { 5 }, SessionBudget.SelectEvictions(items));
    }

    [Fact]
    public void BytesLimitEvictsOldestUntilUnder()
    {
        var items = new[] { U(1, 120, 1), U(2, 120, 2), U(3, 120, 3, current: true) };
        Assert.Equal(new[] { 1 }, SessionBudget.SelectEvictions(items));
    }

    [Fact]
    public void CurrentItemIsNeverEvictedEvenWhenAloneOverBudget()
    {
        var items = new[] { U(1, 500, 1, current: true), U(2, 10, 9) };
        Assert.Equal(new[] { 2 }, SessionBudget.SelectEvictions(items));
        Assert.Empty(SessionBudget.SelectEvictions(new[] { U(1, 500, 1, current: true) }));
    }

    [Fact]
    public void EstimateCountsImageAndCanvasCopy() =>
        Assert.Equal(2L * 4 * 1920 * 1080, SessionBudget.EstimateBytes(1920, 1080));
}

public class WindowPlacementTests
{
    private static readonly RectI Primary = new RectI(0, 0, 1920, 1040);
    private static readonly RectI Right = new RectI(1920, 0, 2560, 1400);
    private static readonly SizeI Default = new SizeI(1100, 720), Min = new SizeI(860, 560);

    [Fact]
    public void NoSavedPlaceCentresOnPrimary() =>
        Assert.Equal(new RectI(410, 160, 1100, 720), WindowPlacement.Restore(null, new[] { Primary }, Primary, Default, Min));

    [Fact]
    public void SavedPlaceOnASecondMonitorIsKept()
    {
        var saved = new RectI(2100, 100, 1200, 800);
        Assert.Equal(saved, WindowPlacement.Restore(saved, new[] { Primary, Right }, Primary, Default, Min));
    }

    [Fact]
    public void SavedPlaceOnAMonitorThatIsGoneFallsBackToPrimary()
    {
        var saved = new RectI(2100, 100, 1200, 800);
        Assert.Equal(new RectI(410, 160, 1100, 720), WindowPlacement.Restore(saved, new[] { Primary }, Primary, Default, Min));
    }

    [Fact]
    public void TitleBarMustBeReachable()
    {
        var above = new RectI(100, -700, 1100, 720);  // only the bottom edge is on screen
        Assert.Equal(new RectI(410, 160, 1100, 720), WindowPlacement.Restore(above, new[] { Primary }, Primary, Default, Min));
    }

    [Fact]
    public void SmallPrimaryLimitsTheDefault() =>
        Assert.Equal(new RectI(0, 4, 1024, 720), WindowPlacement.Restore(null, new[] { new RectI(0, 0, 1024, 728) }, new RectI(0, 0, 1024, 728), Default, Min));

    [Theory]
    [InlineData("10,20,1100,720", true)]
    [InlineData("-1500,20,1100,720", true)]
    [InlineData("10,20,0,720", false)]
    [InlineData("10,20,1100", false)]
    [InlineData("a,b,c,d", false)]
    [InlineData("", false)]
    public void ParsesStoredBounds(string text, bool valid)
    {
        var r = WindowPlacement.Parse(text);
        Assert.Equal(valid, r.HasValue);
        if (r.HasValue) Assert.Equal(text, WindowPlacement.Format(r.Value));
    }
}
