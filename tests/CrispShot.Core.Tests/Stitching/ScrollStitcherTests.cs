using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Stitching;
using Xunit;
using Xunit.Abstractions;

namespace CrispShot.Tests.Stitching;

public class ScrollStitcherTests
{
    private readonly ITestOutputHelper _output;

    public ScrollStitcherTests(ITestOutputHelper output) => _output = output;

    private static (PixelBuffer Result, ScrollStitcher Stitcher, StitchStep Last) Run(SyntheticPage page, Viewport view, IEnumerable<int> steps, StitchOptions? options = null)
    {
        var stitcher = new ScrollStitcher(options);
        StitchStep last = default;
        foreach (int pos in view.Positions(page, steps))
        {
            last = stitcher.Add(view.Frame(page, pos));
            if (last.IsFinal) break;
        }
        return (stitcher.Compose(), stitcher, last);
    }

    private static void AssertSameImage(PixelBuffer expected, PixelBuffer actual)
    {
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);
        for (int y = 0; y < expected.Height; y++)
        {
            if (!ImageOps.RowsEqual(expected, y, actual, y))
                Assert.Fail("Row " + y + " of " + expected.Height + " differs.");
        }
    }

    private static IEnumerable<int> Constant(int step) => Enumerable.Repeat(step, 1000);

    [Fact]
    public void ConstantStepsReproduceThePage()
    {
        var page = new SyntheticPage(200, 1500, seed: 1);
        var view = new Viewport { Height = 300 };
        var (result, stitcher, last) = Run(page, view, Constant(120));
        Assert.Equal(StitchStatus.NoMovement, last.Status);
        AssertSameImage(view.Expected(page), result);
        Assert.Equal(0, stitcher.CroppedColumns);
    }

    [Fact]
    public void VaryingStepsReproduceThePage()
    {
        var page = new SyntheticPage(180, 2200, seed: 2);
        var view = new Viewport { Height = 320 };
        var steps = new[] { 37, 150, 90, 211, 64, 280, 12, 199, 120, 45, 260, 101, 33, 250, 140, 77, 230, 55, 180, 90, 300 };
        var (result, _, _) = Run(page, view, steps.Concat(Constant(150)));
        AssertSameImage(view.Expected(page), result);
    }

    [Fact]
    public void StickyHeaderAndFooterAreKeptOnce()
    {
        var page = new SyntheticPage(200, 1800, seed: 3);
        var view = new Viewport { Height = 320, Header = 40, Footer = 30 };
        var steps = new[] { 100, 60, 170, 90, 30, 200, 120 };
        var (result, stitcher, _) = Run(page, view, steps.Concat(Constant(110)));
        Assert.Equal(40, stitcher.Bands.Top);
        Assert.Equal(30, stitcher.Bands.Bottom);
        AssertSameImage(view.Expected(page), result);
    }

    [Fact]
    public void BlankRowsUnderTheHeaderStayContent()
    {
        // The page starts with plain white rows that look static next to the header.
        var page = new SyntheticPage(160, 1400, seed: 4);
        page.Image.Fill(new RectI(0, 0, 160, 60), 0xFFFFFFFF);
        var view = new Viewport { Height = 300, Header = 36, Footer = 24 };
        var (result, stitcher, _) = Run(page, view, Constant(90));
        Assert.Equal(36, stitcher.Bands.Top);
        AssertSameImage(view.Expected(page), result);
    }

    [Fact]
    public void RepeatedRowsAlignToTheExpectedStep()
    {
        // A long run of identical 24-row blocks: inside it every multiple of 24 matches equally well.
        var page = new SyntheticPage(200, 2400, seed: 5, repeatFrom: 500, repeatTo: 1700, repeatPeriod: 24);
        var view = new Viewport { Height = 300, Header = 30 };
        var (result, stitcher, _) = Run(page, view, Constant(100));
        Assert.All(stitcher.Steps.Take(stitcher.Steps.Count - 1), s => Assert.Equal(100, s));
        AssertSameImage(view.Expected(page), result);
    }

    [Fact]
    public void HoverNoiseUnderTheCursorIsTolerated()
    {
        var page = new SyntheticPage(200, 1600, seed: 6);
        var view = new Viewport { Height = 300, Header = 30, Footer = 20, NoiseHalfHeight = 10 };
        var steps = new[] { 60, 90, 75, 85, 50, 90 };
        var (result, _, _) = Run(page, view, steps.Concat(Constant(80)));
        AssertSameImage(view.Expected(page), result);
    }

    [Fact]
    public void ScrollbarStripIsIgnoredAndCropped()
    {
        var page = new SyntheticPage(220, 2000, seed: 7);
        var view = new Viewport { Height = 300, Scrollbar = 14 };
        var (result, stitcher, _) = Run(page, view, Constant(130));
        Assert.Equal(14, stitcher.CroppedColumns);
        AssertSameImage(view.Expected(page), result);
    }

    [Fact]
    public void EverythingTogether()
    {
        var page = new SyntheticPage(260, 3000, seed: 8, repeatFrom: 1200, repeatTo: 1700, repeatPeriod: 18);
        var view = new Viewport { Height = 360, Header = 48, Footer = 28, Scrollbar = 12, NoiseHalfHeight = 8 };
        var (result, stitcher, last) = Run(page, view, Constant(96));
        Assert.Equal(StitchStatus.NoMovement, last.Status);
        Assert.Equal(12, stitcher.CroppedColumns);
        AssertSameImage(view.Expected(page), result);
    }

    [Fact]
    public void LargeBlankGapsDoNotConfuseAlignment()
    {
        var page = new SyntheticPage(200, 2000, seed: 9, maxBlankRun: 70);
        var view = new Viewport { Height = 320, Header = 20 };
        var (result, _, _) = Run(page, view, Constant(110));
        AssertSameImage(view.Expected(page), result);
    }

    [Fact]
    public void StopsAtMaximumHeight()
    {
        var page = new SyntheticPage(120, 4000, seed: 10);
        var view = new Viewport { Height = 300, Header = 20, Footer = 20 };
        var options = new StitchOptions { MaxHeightPx = 1000 };
        var (result, _, last) = Run(page, view, Constant(150), options);
        Assert.Equal(StitchStatus.HeightLimit, last.Status);
        Assert.Equal(1000, result.Height);
        var expected = view.Expected(page);
        for (int y = 0; y < 1000 - 20; y++) Assert.True(ImageOps.RowsEqual(expected, y, result, y), "row " + y);
    }

    [Fact]
    public void UnmovedPageGivesTheFirstFrame()
    {
        var page = new SyntheticPage(100, 500, seed: 11);
        var view = new Viewport { Height = 200 };
        var stitcher = new ScrollStitcher();
        Assert.Equal(StitchStatus.First, stitcher.Add(view.Frame(page, 0)).Status);
        var step = stitcher.Add(view.Frame(page, 0));
        Assert.Equal(StitchStatus.NoMovement, step.Status);
        Assert.True(step.IsFinal);
        AssertSameImage(view.Frame(page, 0), stitcher.Compose());
    }

    [Fact]
    public void UnrelatedFrameFailsAndKeepsWhatWasStitched()
    {
        var page = new SyntheticPage(120, 1200, seed: 12);
        var other = new SyntheticPage(120, 1200, seed: 99);
        var view = new Viewport { Height = 240 };
        var stitcher = new ScrollStitcher();
        stitcher.Add(view.Frame(page, 0));
        Assert.Equal(StitchStatus.Appended, stitcher.Add(view.Frame(page, 100)).Status);
        var step = stitcher.Add(view.Frame(other, 500));
        Assert.Equal(StitchStatus.AlignmentFailed, step.Status);
        var result = stitcher.Compose();
        Assert.Equal(340, result.Height);
        for (int y = 0; y < 340; y++) Assert.True(ImageOps.RowsEqual(page.Image, y, result, y), "row " + y);
    }

    [Fact]
    public void RejectsFramesOfAnotherSize()
    {
        var stitcher = new ScrollStitcher();
        stitcher.Add(new PixelBuffer(10, 10));
        Assert.Throws<ArgumentException>(() => stitcher.Add(new PixelBuffer(10, 11)));
    }

    [Fact]
    public void HashingAWideFrameIsFast()
    {
        // A 2000 px wide, 1200 px tall frame (a maximised browser at 1080p and more). The capture
        // loop hashes each frame two or three times while settling, so this must stay well under
        // the 50 ms budget even on a slow CI VM and on .NET Framework's JIT. Best of several runs
        // filters out scheduling noise on shared runners.
        var frame = new PixelBuffer(2000, 1200);
        new Random(1).NextBytes(frame.Data);
        RowHasher.HashRows(frame, 24);
        long best = long.MaxValue;
        for (int i = 0; i < 7; i++)
        {
            var sw = Stopwatch.StartNew();
            RowHasher.HashRows(frame, 24);
            best = Math.Min(best, sw.ElapsedTicks);
        }
        double ms = best * 1000.0 / Stopwatch.Frequency;
        _output.WriteLine("Hashing 2000x1200: best " + ms.ToString("0.00") + " ms.");
        Assert.True(ms < 25, "hashing a 2000x1200 frame took " + ms.ToString("0.00") + " ms (best of 7); the limit is 25 ms");
    }

    [Fact]
    public void HashesDependOnEveryPixelButNotAlpha()
    {
        var a = new PixelBuffer(37, 2);
        new Random(5).NextBytes(a.Data);
        var b = a.Clone();
        for (int i = 3; i < b.Data.Length; i += 4) b.Data[i] ^= 0x5A;
        foreach (bool wide in new[] { true, false })
        {
            Assert.Equal(RowHasher.HashColumns(a, 0, 37, wide), RowHasher.HashColumns(b, 0, 37, wide));
            for (int x = 0; x < 37; x++)
            {
                var c = a.Clone();
                c.SetPixel(x, 1, c.GetPixel(x, 1) ^ 0x00000100u);
                Assert.NotEqual(RowHasher.HashColumns(a, 0, 37, wide)[1], RowHasher.HashColumns(c, 0, 37, wide)[1]);
                Assert.Equal(RowHasher.HashColumns(a, 0, 37, wide)[0], RowHasher.HashColumns(c, 0, 37, wide)[0]);
            }
        }
    }
}
