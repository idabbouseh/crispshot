using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using Xunit;

namespace CrispShot.Tests.Imaging;

public class ImageOpsTests
{
    [Fact]
    public void DimDarkensColourAndKeepsAlpha()
    {
        var b = new PixelBuffer(1, 1);
        b.SetPixel(0, 0, 0xFFC86432);
        var dim = ImageOps.Dim(b, 0.5);
        Assert.Equal(0xFF643219u, dim.GetPixel(0, 0));
        Assert.Equal(0xFFC86432u, b.GetPixel(0, 0));
        Assert.Equal(0xFF000000u, ImageOps.Dim(b, 1).GetPixel(0, 0));
        Assert.Equal(0xFFC86432u, ImageOps.Dim(b, 0).GetPixel(0, 0));
    }

    [Fact]
    public void MakeOpaqueSetsAlpha()
    {
        var b = new PixelBuffer(2, 2);
        ImageOps.MakeOpaque(b);
        Assert.All(new[] { b.GetPixel(0, 0), b.GetPixel(1, 1) }, p => Assert.Equal(0xFF000000u, p));
    }

    [Fact]
    public void ScaleNearestDoublesPixels()
    {
        var b = new PixelBuffer(2, 1);
        b.SetPixel(0, 0, 0xFF000001);
        b.SetPixel(1, 0, 0xFF000002);
        var s = ImageOps.ScaleNearest(b, 4, 2);
        Assert.Equal(new uint[] { 1, 1, 2, 2 }, new[] { s.GetPixel(0, 1) & 0xFF, s.GetPixel(1, 1) & 0xFF, s.GetPixel(2, 0) & 0xFF, s.GetPixel(3, 0) & 0xFF });
    }

    [Fact]
    public void ScaleBilinearOfUniformImageIsUniform()
    {
        var b = new PixelBuffer(37, 23);
        b.Fill(0xFF336699);
        foreach (var size in new[] { new SizeI(10, 5), new SizeI(80, 60), new SizeI(1, 1) })
        {
            var s = ImageOps.ScaleBilinear(b, size.Width, size.Height);
            Assert.Equal(size, s.Size);
            Assert.Equal(0xFF336699u, s.GetPixel(size.Width - 1, size.Height - 1));
        }
    }

    [Fact]
    public void ScaleBilinearInterpolatesBetweenNeighbours()
    {
        var b = new PixelBuffer(2, 1);
        b.SetPixel(0, 0, 0xFF000000);
        b.SetPixel(1, 0, 0xFF0000FF);
        var s = ImageOps.ScaleBilinear(b, 4, 1);
        uint p1 = s.GetPixel(1, 0) & 0xFF, p2 = s.GetPixel(2, 0) & 0xFF;
        Assert.InRange(p1, 50u, 80u);
        Assert.InRange(p2, 175u, 205u);
    }

    [Fact]
    public void FitWithinKeepsAspectAndNeverUpscales()
    {
        Assert.Equal(new SizeI(260, 146), ImageOps.FitWithin(new SizeI(1920, 1080), 260, 160));
        Assert.Equal(new SizeI(100, 50), ImageOps.FitWithin(new SizeI(100, 50), 260, 160));
        Assert.Equal(new SizeI(1, 160), ImageOps.FitWithin(new SizeI(10, 30000), 260, 160));
    }

    [Fact]
    public void RowsEqualAndPixelDiffs()
    {
        var a = PixelBufferTests.Gradient(10, 10);
        var b = a.Clone();
        Assert.True(ImageOps.RowsEqual(a, 3, b, 3));
        Assert.False(ImageOps.RowsEqual(a, 3, b, 4));
        Assert.False(ImageOps.RowsEqual(a, 3, b, 40));
        b.SetPixel(9, 3, 0xFF123456);
        Assert.False(ImageOps.RowsEqual(a, 3, b, 3));
        Assert.True(ImageOps.RowsEqual(a, 3, b, 3, width: 9));
        Assert.Equal(1, ImageOps.CountDifferentPixels(a, b, 0));
        Assert.False(ImageOps.ImagesEqual(a, b));
        Assert.Equal(int.MaxValue, ImageOps.CountDifferentPixels(a, new PixelBuffer(1, 1), 0));
    }
}
