using System;

namespace CrispShot.Core.Imaging;

/// <summary>The clipboard's CF_DIB format, built straight from the pixels (no GDI round trip).</summary>
public static class Dib
{
    /// <summary>CF_DIB: BITMAPINFOHEADER then bottom-up BGRX rows (32 bpp rows need no padding),
    /// with the unused byte set to 255 for apps that read it as alpha.</summary>
    public static byte[] Encode(PixelBuffer image)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));
        const int header = 40;
        int stride = image.Stride;
        var dib = new byte[header + stride * image.Height];
        void Int(int offset, int value)
        {
            dib[offset] = (byte)value;
            dib[offset + 1] = (byte)(value >> 8);
            dib[offset + 2] = (byte)(value >> 16);
            dib[offset + 3] = (byte)(value >> 24);
        }
        Int(0, header);
        Int(4, image.Width);
        Int(8, image.Height);                 // positive height = bottom-up
        dib[12] = 1;                          // planes
        dib[14] = 32;                         // bits per pixel; compression 0 = BI_RGB
        Int(20, stride * image.Height);       // image size
        Int(24, 3780);                        // 96 dpi in pixels per metre
        Int(28, 3780);
        var src = image.Data;
        for (int y = 0; y < image.Height; y++)
        {
            int to = header + (image.Height - 1 - y) * stride;
            Buffer.BlockCopy(src, y * stride, dib, to, stride);
            for (int i = to + 3, end = to + stride; i < end; i += 4) dib[i] = 255;
        }
        return dib;
    }
}
