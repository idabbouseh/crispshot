using System;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Stitching;
using Xunit;

namespace CrispShot.Tests.Stitching;

public class ScrollStepPlannerTests
{
    private static Alignment Good(int offset) => new Alignment(AlignStatus.Aligned, offset, 1.0, 50, decisive: true);

    [Fact]
    public void GrowsTowardsHalfTheContentHeightAtMostTwofoldPerStep()
    {
        var p = new ScrollStepPlanner(3);
        Assert.Equal(0, p.ExpectedStep);
        p.Observe(3, Good(48), 1000);     // 16 px per unit; half of 1000 = 500 px = 31 units, capped at 6
        Assert.Equal(16, p.PixelsPerUnit, 6);
        Assert.Equal(6, p.Units);
        Assert.Equal(96, p.ExpectedStep);
        p.Observe(6, Good(96), 1000);
        Assert.Equal(12, p.Units);
        p.Observe(12, Good(192), 1000);
        Assert.Equal(20, p.Units);          // max units
        p.Observe(20, Good(320), 400);      // a smaller content height brings it down at once
        Assert.Equal(12, p.Units);
    }

    [Fact]
    public void AmbiguousMatchesHoldAndWeakMatchesHalveTheStep()
    {
        var p = new ScrollStepPlanner(4);
        p.Observe(4, new Alignment(AlignStatus.Aligned, 80, 1.0, 0, decisive: false), 1000);
        Assert.Equal(4, p.Units);   // would grow to 8 if unique rows had confirmed it
        p.Observe(4, new Alignment(AlignStatus.Aligned, 80, 0.7, 40, decisive: true), 1000);
        Assert.Equal(2, p.Units);
        p.Observe(2, new Alignment(AlignStatus.Aligned, 40, 0.6, 40, decisive: true), 1000);
        p.Observe(1, new Alignment(AlignStatus.Aligned, 20, 0.6, 40, decisive: true), 1000);
        Assert.Equal(1, p.Units);
    }

    [Fact]
    public void ShortLastStepDoesNotChangeTheRate()
    {
        var p = new ScrollStepPlanner(4);
        p.Observe(4, Good(200), 2000);
        p.Observe(p.Units, Good(37), 2000);
        Assert.Equal(50, p.PixelsPerUnit, 6);
    }

    [Fact]
    public void IgnoresFailedAlignments()
    {
        var p = new ScrollStepPlanner(3);
        p.Observe(3, new Alignment(AlignStatus.Failed, 0, 0, 0), 1000);
        Assert.Equal(3, p.Units);
        Assert.Equal(0, p.PixelsPerUnit);
    }

    [Fact]
    public void AdaptiveScrollingStitchesTheSamePageWithFewerFrames()
    {
        const int pxPerUnit = 16;
        var page = new SyntheticPage(240, 6000, seed: 21);
        var view = new Viewport { Height = 500, Header = 40, Footer = 20, NoiseHalfHeight = 8 };
        int max = page.Height - view.ContentHeight;
        var stitcher = new ScrollStitcher();
        var planner = new ScrollStepPlanner(3);
        int pos = 0, frames = 1;
        stitcher.Add(view.Frame(page, 0));
        while (true)
        {
            int units = planner.Units;
            int expected = planner.ExpectedStep;
            pos = Math.Min(max, pos + units * pxPerUnit);
            var step = stitcher.Add(view.Frame(page, pos), expected);
            if (step.IsFinal) break;
            frames++;
            planner.Observe(units, step.Alignment, stitcher.FrameHeight - stitcher.Bands.Top - stitcher.Bands.Bottom);
        }
        var result = stitcher.Compose();
        var expectedImage = view.Expected(page);
        Assert.Equal(expectedImage.Height, result.Height);
        for (int y = 0; y < result.Height; y++) Assert.True(ImageOps.RowsEqual(expectedImage, y, result, y), "row " + y);
        // Fixed 3-notch steps (48 px) would need about 120 frames.
        Assert.True(frames < 35, "took " + frames + " frames");
    }

    [Fact]
    public void StaticBadgeInsideTheStripIsNotCropped()
    {
        // No scroll bar, but a static badge sits in the strip away from the right edge.
        var page = new SyntheticPage(200, 1500, seed: 22);
        var view = new Viewport { Height = 300 };
        var stitcher = new ScrollStitcher();
        foreach (int pos in view.Positions(page, new[] { 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100 }))
        {
            var frame = view.Frame(page, pos);
            frame.Fill(new RectI(180, 100, 8, 40), 0xFFFF0000);
            if (stitcher.Add(frame).IsFinal) break;
        }
        Assert.Equal(0, stitcher.CroppedColumns);
        Assert.Equal(200, stitcher.Compose().Width);
    }
}
