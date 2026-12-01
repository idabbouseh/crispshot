using System;
using CrispShot.Core.Imaging;
using Xunit;

namespace CrispShot.Tests.Imaging;

public class DibTests
{
    [Fact]
    public void HeaderDescribesA32BitBottomUpBitmap()
    {
        var dib = Dib.Encode(new PixelBuffer(3, 2));
        Assert.Equal(40 + 3 * 2 * 4, dib.Length);
        Assert.Equal(40, BitConverter.ToInt32(dib, 0));
        Assert.Equal(3, BitConverter.ToInt32(dib, 4));
        Assert.Equal(2, BitConverter.ToInt32(dib, 8));
        Assert.Equal(1, BitConverter.ToInt16(dib, 12));
        Assert.Equal(32, BitConverter.ToInt16(dib, 14));
        Assert.Equal(0, BitConverter.ToInt32(dib, 16));
        Assert.Equal(3 * 2 * 4, BitConverter.ToInt32(dib, 20));
    }

    [Fact]
    public void RowsAreStoredBottomUpWithOpaqueAlpha()
    {
        var b = new PixelBuffer(2, 2);
        b.SetPixel(0, 0, 0x00112233);   // top-left, transparent
        b.SetPixel(1, 1, 0xFF445566);   // bottom-right
        var dib = Dib.Encode(b);
        // First stored row is the bottom row of the image.
        Assert.Equal(new byte[] { 0x66, 0x55, 0x44, 0xFF }, Slice(dib, 40 + 4, 4));
        // Last stored row is the top row; the unused byte is forced to 255.
        Assert.Equal(new byte[] { 0x33, 0x22, 0x11, 0xFF }, Slice(dib, 40 + 8, 4));
    }

    private static byte[] Slice(byte[] a, int start, int length)
    {
        var r = new byte[length];
        Array.Copy(a, start, r, 0, length);
        return r;
    }
}
