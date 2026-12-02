using CrispShot.Core.Geometry;
using CrispShot.Core.Selection;
using Xunit;

namespace CrispShot.Tests.Selection;

public class MagnifierReadoutTests
{
    [Theory]
    [InlineData(1234, 567, "X 1234  Y 567")]
    [InlineData(0, 0, "X 0  Y 0")]
    [InlineData(-1920, -40, "X -1920  Y -40")]
    public void CoordinatesAreLabelled(int x, int y, string expected)
    {
        Assert.Equal(expected, OverlayText.Coordinates(new PointI(x, y)));
    }

    [Fact]
    public void ReadoutShowsTheHexCodeSwatchAndHint()
    {
        var r = MagnifierReadout.For(new PointI(1234, 567), 0x00FFFFFF, copied: false);
        Assert.Equal("X 1234  Y 567", r.Coordinates);
        Assert.Equal("#FFFFFF", r.ColorText);
        Assert.Equal("H copies colour", r.Hint);
        Assert.Equal(OverlayText.CopyColorKey + " copies colour", r.Hint);
        Assert.Equal(0xFFFFFFFFu, r.Swatch);
        Assert.Equal(0xFF000000u, r.SwatchOutline);
    }

    [Fact]
    public void AfterACopyTheReadoutSaysCopiedAndHidesTheHint()
    {
        var r = MagnifierReadout.For(new PointI(5, 6), 0xFF1A2B3C, copied: true);
        Assert.Equal("Copied #1A2B3C", r.ColorText);
        Assert.Equal("", r.Hint);
        Assert.Equal("X 5  Y 6", r.Coordinates);
    }

    [Theory]
    [InlineData(0xFFFFFFFFu, 0xFF000000u)]
    [InlineData(0xFFFFFF00u, 0xFF000000u)]
    [InlineData(0xFF000000u, 0xFFFFFFFFu)]
    [InlineData(0xFF1C1C1Cu, 0xFFFFFFFFu)]
    [InlineData(0xFF0000FFu, 0xFFFFFFFFu)]
    [InlineData(0x00FFFFFFu, 0xFF000000u)]
    public void SwatchOutlineContrastsWithTheColour(uint argb, uint outline)
    {
        Assert.Equal(outline, OverlayText.ContrastOutline(argb));
    }

    [Fact]
    public void CopyColorKeyIsNotAModeKey()
    {
        foreach (var mode in HintBar.ModeOrder) Assert.NotEqual(OverlayText.CopyColorKey, HintBar.KeyFor(mode));
        Assert.NotEqual("C", OverlayText.CopyColorKey);
    }
}
