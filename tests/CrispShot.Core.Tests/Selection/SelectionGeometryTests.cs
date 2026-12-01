using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Selection;
using Xunit;

namespace CrispShot.Tests.Selection;

public class SelectionGeometryTests
{
    private static readonly RectI Sel = new RectI(100, 100, 200, 100);
    private static readonly RectI Screen = new RectI(0, 0, 1000, 800);

    [Theory]
    [InlineData(100, 100, HandleKind.TopLeft)]
    [InlineData(95, 96, HandleKind.TopLeft)]
    [InlineData(200, 98, HandleKind.Top)]
    [InlineData(300, 100, HandleKind.TopRight)]
    [InlineData(304, 150, HandleKind.Right)]
    [InlineData(299, 199, HandleKind.BottomRight)]
    [InlineData(200, 205, HandleKind.Bottom)]
    [InlineData(100, 200, HandleKind.BottomLeft)]
    [InlineData(96, 150, HandleKind.Left)]
    [InlineData(200, 150, HandleKind.Move)]
    [InlineData(50, 50, HandleKind.None)]
    [InlineData(320, 150, HandleKind.None)]
    public void HitTestFindsHandlesEdgesAndInside(int x, int y, HandleKind expected)
    {
        Assert.Equal(expected, SelectionHandles.HitTest(Sel, new PointI(x, y), 8));
    }

    [Fact]
    public void TinySelectionsKeepAMovableInside()
    {
        var tiny = new RectI(10, 10, 12, 12);
        Assert.Equal(HandleKind.Move, SelectionHandles.HitTest(tiny, new PointI(16, 16), 8));
        Assert.Equal(HandleKind.TopLeft, SelectionHandles.HitTest(tiny, new PointI(8, 8), 8));
    }

    [Fact]
    public void HandleRectsAreCentredOnCornersAndEdges()
    {
        Assert.Equal(new RectI(96, 96, 8, 8), SelectionHandles.HandleRect(Sel, HandleKind.TopLeft, 8));
        Assert.Equal(new RectI(196, 196, 8, 8), SelectionHandles.HandleRect(Sel, HandleKind.Bottom, 8));
        Assert.Equal(8, SelectionHandles.All.Count);
    }

    [Fact]
    public void ResizingMovesOnlyTheGrabbedEdgesAndFlipsPastTheOpposite()
    {
        Assert.Equal(RectI.FromLTRB(100, 100, 350, 200), SelectionHandles.Apply(Sel, HandleKind.Right, new PointI(50, 30), Screen));
        Assert.Equal(RectI.FromLTRB(90, 80, 300, 200), SelectionHandles.Apply(Sel, HandleKind.TopLeft, new PointI(-10, -20), Screen));
        Assert.Equal(RectI.FromLTRB(300, 100, 350, 200), SelectionHandles.Apply(Sel, HandleKind.Left, new PointI(250, 0), Screen));
        // Collapsing to zero width still leaves one pixel.
        Assert.Equal(1, SelectionHandles.Apply(Sel, HandleKind.Left, new PointI(200, 0), Screen).Width);
    }

    [Fact]
    public void ResizeAndMoveAreClampedToTheScreen()
    {
        Assert.Equal(RectI.FromLTRB(0, 100, 300, 200), SelectionHandles.Apply(Sel, HandleKind.Left, new PointI(-500, 0), Screen));
        Assert.Equal(new RectI(800, 0, 200, 100), SelectionHandles.Apply(Sel, HandleKind.Move, new PointI(5000, -5000), Screen));
    }

    [Fact]
    public void SizeLabelSitsAboveAndFlipsInsideWhenThereIsNoRoom()
    {
        var monitor = new RectI(0, 0, 1920, 1080);
        var label = new SizeI(80, 24);
        Assert.Equal(new RectI(100, 68, 80, 24), OverlayPlacement.SizeLabel(new RectI(100, 100, 300, 200), label, monitor, 8));
        // Selection at the top edge: inside the top-left corner.
        Assert.Equal(new RectI(108, 8, 80, 24), OverlayPlacement.SizeLabel(new RectI(100, 0, 300, 200), label, monitor, 8));
        // Too small to hold it inside: below.
        Assert.Equal(new RectI(100, 28, 80, 24), OverlayPlacement.SizeLabel(new RectI(100, 0, 20, 20), label, monitor, 8));
        // Near the right edge it is shifted back onto the monitor.
        Assert.Equal(new RectI(1840, 68, 80, 24), OverlayPlacement.SizeLabel(new RectI(1900, 100, 20, 20), label, monitor, 8));
    }

    [Fact]
    public void MagnifierFlipsNearEdgesOnMonitorsWithNegativeCoordinates()
    {
        var monitor = new RectI(-1920, 200, 1920, 1080);
        var size = new SizeI(150, 170);
        Assert.Equal(new RectI(-980, 720, 150, 170), OverlayPlacement.Magnifier(new PointI(-1000, 700), size, monitor, 20));
        // Right edge: flips left. Bottom edge: flips up.
        Assert.Equal(new RectI(-180, 720, 150, 170), OverlayPlacement.Magnifier(new PointI(-10, 700), size, monitor, 20));
        Assert.Equal(new RectI(-980, 1080, 150, 170), OverlayPlacement.Magnifier(new PointI(-1000, 1270), size, monitor, 20));
        // Top-left corner: stays below-right.
        Assert.Equal(new RectI(-1900, 220, 150, 170), OverlayPlacement.Magnifier(new PointI(-1920, 200), size, monitor, 20));
    }

    [Fact]
    public void HintBarIsBottomCentreAndAvoidsTheCursor()
    {
        var monitor = new RectI(1920, 0, 1920, 1080);
        var size = new SizeI(400, 40);
        var expected = new RectI(1920 + 760, 1080 - 24 - 40, 400, 40);
        Assert.Equal(expected, OverlayPlacement.HintBar(size, monitor, 24, new PointI(2000, 100)));
        Assert.Equal(new RectI(1920 + 760, 24, 400, 40), OverlayPlacement.HintBar(size, monitor, 24, new PointI(2880, 1030)));
        // The magnifier hanging over the bar's place pushes it to the top as well.
        var magnifier = new RectI(2600, 900, 150, 170);
        Assert.Equal(new RectI(1920 + 760, 24, 400, 40), OverlayPlacement.HintBar(size, monitor, 24, new PointI(2580, 880), magnifier));
        Assert.Equal(expected, OverlayPlacement.HintBar(size, monitor, 24, new PointI(2000, 100), new RectI(2000, 100, 150, 170)));
    }

    [Fact]
    public void MonitorAtUsesTheNearestMonitorForGaps()
    {
        var layout = SelectionMachineTests.TwoMonitors();
        Assert.Equal(1.0, layout.MonitorAt(new PointI(-100, 300)).Scale);
        Assert.Equal(1.5, layout.MonitorAt(new PointI(100, 300)).Scale);
        // Above the left monitor (y < 200) is a gap: the nearest is the left monitor.
        Assert.Equal(1.0, layout.MonitorAt(new PointI(-1500, 50)).Scale);
        Assert.Equal(RectI.FromLTRB(-1920, 0, 2560, 1440), layout.VirtualBounds);
        Assert.Equal(new RectI(-1920, 0, 100, 100), layout.ClampInside(new RectI(-3000, -50, 100, 100)));
        Assert.Equal(3, new ScreenMonitor(RectI.Empty, 1.5).Px(2));
    }

    [Fact]
    public void SubtractAndFrameCoverExactlyTheChangedArea()
    {
        var a = new RectI(0, 0, 100, 100);
        var b = new RectI(50, 50, 100, 100);
        var parts = DirtyRegion.Subtract(a, b);
        Assert.Equal(10000 - 2500, parts.Sum(r => r.Area));
        Assert.All(parts, p => Assert.False(p.IntersectsWith(b)));
        Assert.Single(DirtyRegion.Subtract(a, new RectI(500, 500, 1, 1)));
        Assert.Empty(DirtyRegion.Subtract(a, a));

        var frame = DirtyRegion.Frame(new RectI(10, 10, 100, 50), 3);
        Assert.Equal(106 * 56 - 94 * 44, frame.Sum(r => r.Area));
        Assert.Empty(DirtyRegion.ForHighlightChange(a, a, 3));
    }

    [Fact]
    public void CoalesceMergesNeighboursButNotDistantRectangles()
    {
        var merged = DirtyRegion.Coalesce(new[] { new RectI(0, 0, 10, 10), new RectI(10, 0, 10, 10), new RectI(1000, 1000, 10, 10), RectI.Empty });
        Assert.Equal(2, merged.Count);
        Assert.Contains(new RectI(0, 0, 20, 10), merged);

        // The four border bands of a big selection stay separate.
        var bands = DirtyRegion.Coalesce(DirtyRegion.Frame(new RectI(0, 0, 3000, 2000), 4));
        Assert.Equal(4, bands.Count);
    }

    [Fact]
    public void TextIsFormattedForTheLabels()
    {
        Assert.Equal("1280 × 720", OverlayText.Size(1280, 720));
        Assert.Equal("#1A2B3C", OverlayText.Color(0xFF1A2B3C));
        Assert.Equal("-5, 12", OverlayText.Position(new PointI(-5, 12)));
    }

    [Fact]
    public void HintBarListsAvailableModesWithTheActiveOneHighlighted()
    {
        var items = HintBar.Build(new[] { OverlayMode.Capture, OverlayMode.Edit, OverlayMode.Scroll }, OverlayMode.Scroll, true, SelectionPhase.Hover);
        Assert.Equal(new[] { "Capture", "Edit", "Scroll", "Cancel" }, items.Select(i => i.Label).ToArray());
        Assert.Equal(new[] { "", "E", "S", "Esc" }, items.Select(i => i.Key).ToArray());
        Assert.True(items[2].IsActive);
        Assert.Equal(1, items.Count(i => i.IsActive));
        var adjusting = HintBar.Build(new[] { OverlayMode.Capture }, OverlayMode.Capture, true, SelectionPhase.Adjusting);
        Assert.Contains(adjusting, i => i.Key == "Enter");
    }
}
