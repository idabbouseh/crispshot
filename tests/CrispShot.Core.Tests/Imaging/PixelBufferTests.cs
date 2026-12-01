using System;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using Xunit;

namespace CrispShot.Tests.Imaging;

public class PixelBufferTests
{
    internal static PixelBuffer Gradient(int w, int h)
    {
        var b = new PixelBuffer(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                b.SetPixel(x, y, 0xFF000000u | (uint)(x * 7 % 256) << 16 | (uint)(y * 13 % 256) << 8 | (uint)((x + y) % 256));
        return b;
    }

    [Fact]
    public void PixelsAreStoredAsBgra()
    {
        var b = new PixelBuffer(2, 1);
        b.SetPixel(1, 0, 0x80112233);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0x33, 0x22, 0x11, 0x80 }, b.Data);
        Assert.Equal(0x80112233u, b.GetPixel(1, 0));
        Assert.Equal(8, b.Stride);
    }

    [Fact]
    public void ConstructorValidates()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PixelBuffer(0, 5));
        Assert.Throws<ArgumentException>(() => new PixelBuffer(2, 2, new byte[15]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PixelBuffer(2, 2).GetPixel(2, 0));
    }

    [Fact]
    public void CropCopiesTheRegionAndClipsToBounds()
    {
        var src = Gradient(20, 10);
        var crop = src.Crop(new RectI(5, 3, 4, 2));
        Assert.Equal(4, crop.Width);
        Assert.Equal(2, crop.Height);
        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 4; x++)
                Assert.Equal(src.GetPixel(5 + x, 3 + y), crop.GetPixel(x, y));

        var clipped = src.Crop(new RectI(15, 8, 100, 100));
        Assert.Equal(new SizeI(5, 2), clipped.Size);
        Assert.Throws<ArgumentException>(() => src.Crop(new RectI(50, 50, 5, 5)));
    }

    [Fact]
    public void CopyToClipsAtNegativeAndOverflowingOffsets()
    {
        var src = Gradient(4, 4);
        var dst = new PixelBuffer(6, 6);
        src.CopyTo(dst, new PointI(-2, 4));
        Assert.Equal(src.GetPixel(2, 0), dst.GetPixel(0, 4));
        Assert.Equal(src.GetPixel(3, 1), dst.GetPixel(1, 5));
        Assert.Equal(0u, dst.GetPixel(2, 4));
        Assert.Equal(0u, dst.GetPixel(0, 3));
    }

    [Fact]
    public void FillAndCloneAreIndependent()
    {
        var b = new PixelBuffer(3, 3);
        b.Fill(0xFFFF0000);
        b.Fill(new RectI(1, 1, 10, 10), 0xFF00FF00);
        var c = b.Clone();
        c.SetPixel(0, 0, 0);
        Assert.Equal(0xFFFF0000u, b.GetPixel(0, 0));
        Assert.Equal(0xFF00FF00u, b.GetPixel(2, 2));
        Assert.Equal(0xFFFF0000u, b.GetPixel(2, 0));
    }
}
