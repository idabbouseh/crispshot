using System.Linq;
using CrispShot.Core.Imaging;
using CrispShot.Core.Stitching;
using Xunit;

namespace CrispShot.Tests.Stitching;

public class FrameAlignerTests
{
    private static readonly StitchOptions Options = new StitchOptions();

    private static ulong[] Window(ulong[] page, int pos, int height) => page.Skip(pos).Take(height).ToArray();

    private static ulong[] UniquePage(int n) => Enumerable.Range(0, n).Select(i => (ulong)(i * 7919 + 13)).ToArray();

    [Fact]
    public void FindsTheOffsetOfUniqueRows()
    {
        var page = UniquePage(1000);
        var a = FrameAligner.FindOffset(Window(page, 100, 200), Window(page, 173, 200), 0, 200, 0, Options);
        Assert.Equal(AlignStatus.Aligned, a.Status);
        Assert.Equal(73, a.Offset);
        Assert.Equal(1.0, a.MatchRatio, 3);
    }

    [Fact]
    public void ReportsNoMovement()
    {
        var page = UniquePage(300);
        var a = FrameAligner.FindOffset(Window(page, 0, 200), Window(page, 0, 200), 0, 200, 0, Options);
        Assert.Equal(AlignStatus.NoMovement, a.Status);
    }

    [Fact]
    public void FailsWithoutOverlap()
    {
        var page = UniquePage(1000);
        var a = FrameAligner.FindOffset(Window(page, 0, 200), Window(page, 500, 200), 0, 200, 0, Options);
        Assert.Equal(AlignStatus.Failed, a.Status);
    }

    [Fact]
    public void PeriodicContentPrefersTheExpectedStep()
    {
        // Rows repeat every 10: offsets 33, 43, 53 ... match equally; the previous step decides.
        var page = Enumerable.Range(0, 1000).Select(i => (ulong)(i % 10)).ToArray();
        var prev = Window(page, 0, 200);
        var cur = Window(page, 43, 200);
        Assert.Equal(43, FrameAligner.FindOffset(prev, cur, 0, 200, 41, Options).Offset);
        Assert.Equal(53, FrameAligner.FindOffset(prev, cur, 0, 200, 56, Options).Offset);
    }

    [Fact]
    public void ToleratesSomeMismatchingRows()
    {
        var page = UniquePage(1000);
        var prev = Window(page, 0, 300);
        var cur = Window(page, 90, 300);
        for (int y = 140; y < 160; y++) cur[y] ^= 0xABCDEF;
        var a = FrameAligner.FindOffset(prev, cur, 0, 300, 0, Options);
        Assert.Equal(90, a.Offset);
        Assert.True(a.MatchRatio < 1);
    }

    [Fact]
    public void MostlyPlainFramesStillDetectAMove()
    {
        // 97% plain rows: at offset 0 nearly everything matches, but the few text rows moved.
        var page = Enumerable.Range(0, 2000).Select(i => i % 50 == 0 ? (ulong)(1000 + i) : 1UL).ToArray();
        var a = FrameAligner.FindOffset(Window(page, 0, 400), Window(page, 130, 400), 0, 400, 0, Options);
        Assert.Equal(AlignStatus.Aligned, a.Status);
        Assert.Equal(130, a.Offset);
    }

    [Fact]
    public void BandsAreDetectedAndTrimmed()
    {
        var page = UniquePage(1000);
        var prev = Window(page, 0, 100);
        var cur = Window(page, 20, 100);
        for (int y = 0; y < 10; y++) prev[y] = cur[y] = 500000 + (ulong)y;   // header
        for (int y = 95; y < 100; y++) prev[y] = cur[y] = 600000 + (ulong)y; // footer
        // Plain rows directly under the header look static but also fit the scroll.
        for (int y = 10; y < 40; y++) prev[y] = 7;
        for (int y = 10; y < 20; y++) cur[y] = 7;
        var raw = FrameAligner.DetectRawBands(prev, cur);
        Assert.Equal(20, raw.Top);
        Assert.Equal(5, raw.Bottom);
        var trimmed = FrameAligner.TrimBands(prev, cur, raw, 20);
        Assert.Equal(10, trimmed.Top);
        Assert.Equal(5, trimmed.Bottom);
    }

    [Fact]
    public void RowHashesIgnoreTheRightStrip()
    {
        var a = new PixelBuffer(50, 3);
        var b = new PixelBuffer(50, 3);
        b.SetPixel(45, 1, 0xFF123456);
        Assert.Equal(RowHasher.HashRows(a, 10), RowHasher.HashRows(b, 10));
        Assert.NotEqual(RowHasher.HashRows(a, 0)[1], RowHasher.HashRows(b, 0)[1]);
        b.SetPixel(3, 2, 0xFF000001);
        Assert.NotEqual(RowHasher.HashRows(a, 10)[2], RowHasher.HashRows(b, 10)[2]);
    }

    [Fact]
    public void RowBufferGrowsAcrossChunksAndComposes()
    {
        var frame = new PixelBuffer(3, 300);
        for (int y = 0; y < 300; y++) frame.SetPixel(0, y, 0xFF000000u | (uint)y);
        var rows = new RowBuffer(3);
        rows.Append(frame, 0, 200);
        rows.Append(frame, 100, 200);
        Assert.Equal(400, rows.Height);
        rows.SetRow(5, frame, 299);
        var result = rows.ToPixelBuffer(2, frame, 290, 10);
        Assert.Equal(2, result.Width);
        Assert.Equal(410, result.Height);
        Assert.Equal(0xFF000000u | 299, result.GetPixel(0, 5));
        Assert.Equal(0xFF000000u | 150, result.GetPixel(0, 250));
        Assert.Equal(0xFF000000u | 290, result.GetPixel(0, 400));
    }
}
