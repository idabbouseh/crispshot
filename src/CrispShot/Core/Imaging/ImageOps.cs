using System;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Imaging;

/// <summary>Pure pixel operations on <see cref="PixelBuffer"/>. All return new buffers unless
/// the name says otherwise.</summary>
public static class ImageOps
{
    /// <summary>A copy darkened by blending <paramref name="amount"/> (0 to 1) of black over every
    /// pixel; 0.45 gives the overlay's dimmed backdrop. Alpha is kept.</summary>
    public static PixelBuffer Dim(PixelBuffer source, double amount)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        int keep = (int)Math.Round((1 - Clamp01(amount)) * 256);
        var lut = new byte[256];
        for (int i = 0; i < 256; i++) lut[i] = (byte)((i * keep) >> 8);
        var src = source.Data;
        var dst = new byte[src.Length];
        for (int i = 0; i < src.Length; i += 4)
        {
            dst[i] = lut[src[i]];
            dst[i + 1] = lut[src[i + 1]];
            dst[i + 2] = lut[src[i + 2]];
            dst[i + 3] = src[i + 3];
        }
        return new PixelBuffer(source.Width, source.Height, dst);
    }

    /// <summary>Sets every alpha byte to 255 in place. GDI leaves alpha at 0 after BitBlt.</summary>
    public static void MakeOpaque(PixelBuffer buffer)
    {
        if (buffer == null) throw new ArgumentNullException(nameof(buffer));
        var data = buffer.Data;
        for (int i = 3; i < data.Length; i += 4) data[i] = 255;
    }

    public static PixelBuffer ScaleNearest(PixelBuffer source, int width, int height)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        var result = new PixelBuffer(width, height);
        var src = source.Data;
        var dst = result.Data;
        var xMap = new int[width];
        for (int x = 0; x < width; x++)
            xMap[x] = Math.Min(source.Width - 1, (int)((x + 0.5) * source.Width / width)) * 4;
        for (int y = 0; y < height; y++)
        {
            int sy = Math.Min(source.Height - 1, (int)((y + 0.5) * source.Height / height));
            int srcRow = sy * source.Stride;
            int dstRow = y * result.Stride;
            for (int x = 0; x < width; x++)
            {
                int s = srcRow + xMap[x];
                int d = dstRow + x * 4;
                dst[d] = src[s];
                dst[d + 1] = src[s + 1];
                dst[d + 2] = src[s + 2];
                dst[d + 3] = src[s + 3];
            }
        }
        return result;
    }

    /// <summary>Bilinear resampling with pixel-centre alignment. For downscaling by more than 2x
    /// it first halves with box filtering so thumbnails do not alias.</summary>
    public static PixelBuffer ScaleBilinear(PixelBuffer source, int width, int height)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        while (source.Width >= width * 2 && source.Height >= height * 2 && source.Width > 1 && source.Height > 1)
            source = HalveBox(source);
        var result = new PixelBuffer(width, height);
        var src = source.Data;
        var dst = result.Data;
        double sx = (double)source.Width / width;
        double sy = (double)source.Height / height;
        for (int y = 0; y < height; y++)
        {
            double fy = (y + 0.5) * sy - 0.5;
            int y0 = Clamp((int)Math.Floor(fy), 0, source.Height - 1);
            int y1 = Math.Min(y0 + 1, source.Height - 1);
            double wy = Clamp01(fy - y0);
            for (int x = 0; x < width; x++)
            {
                double fx = (x + 0.5) * sx - 0.5;
                int x0 = Clamp((int)Math.Floor(fx), 0, source.Width - 1);
                int x1 = Math.Min(x0 + 1, source.Width - 1);
                double wx = Clamp01(fx - x0);
                int i00 = (y0 * source.Width + x0) * 4, i01 = (y0 * source.Width + x1) * 4;
                int i10 = (y1 * source.Width + x0) * 4, i11 = (y1 * source.Width + x1) * 4;
                int d = (y * width + x) * 4;
                for (int c = 0; c < 4; c++)
                {
                    double top = src[i00 + c] + (src[i01 + c] - src[i00 + c]) * wx;
                    double bottom = src[i10 + c] + (src[i11 + c] - src[i10 + c]) * wx;
                    dst[d + c] = (byte)Clamp((int)Math.Round(top + (bottom - top) * wy), 0, 255);
                }
            }
        }
        return result;
    }

    /// <summary>The largest size with the same aspect ratio that fits in the box, never larger
    /// than the original and never smaller than 1 x 1.</summary>
    public static SizeI FitWithin(SizeI size, int maxWidth, int maxHeight)
    {
        if (size.IsEmpty) return new SizeI(1, 1);
        double scale = Math.Min(1.0, Math.Min((double)maxWidth / size.Width, (double)maxHeight / size.Height));
        return new SizeI(Math.Max(1, (int)Math.Round(size.Width * scale)), Math.Max(1, (int)Math.Round(size.Height * scale)));
    }

    /// <summary>True when row <paramref name="rowA"/> of a equals row <paramref name="rowB"/> of b
    /// over the first <paramref name="width"/> pixels (default: the full common width).</summary>
    public static bool RowsEqual(PixelBuffer a, int rowA, PixelBuffer b, int rowB, int width = -1)
    {
        if (a == null) throw new ArgumentNullException(nameof(a));
        if (b == null) throw new ArgumentNullException(nameof(b));
        if ((uint)rowA >= (uint)a.Height || (uint)rowB >= (uint)b.Height) return false;
        int w = width < 0 ? Math.Min(a.Width, b.Width) : width;
        if (w > a.Width || w > b.Width) return false;
        int ia = rowA * a.Stride, ib = rowB * b.Stride, n = w * 4;
        var da = a.Data;
        var db = b.Data;
        for (int i = 0; i < n; i++)
            if (da[ia + i] != db[ib + i]) return false;
        return true;
    }

    public static bool ImagesEqual(PixelBuffer a, PixelBuffer b) => CountDifferentPixels(a, b, 0) == 0;

    /// <summary>Number of pixels whose largest channel difference exceeds the tolerance, or
    /// int.MaxValue when the sizes differ.</summary>
    public static int CountDifferentPixels(PixelBuffer a, PixelBuffer b, int tolerance)
    {
        if (a == null) throw new ArgumentNullException(nameof(a));
        if (b == null) throw new ArgumentNullException(nameof(b));
        if (a.Width != b.Width || a.Height != b.Height) return int.MaxValue;
        int count = 0;
        var da = a.Data;
        var db = b.Data;
        for (int i = 0; i < da.Length; i += 4)
        {
            if (Math.Abs(da[i] - db[i]) > tolerance || Math.Abs(da[i + 1] - db[i + 1]) > tolerance ||
                Math.Abs(da[i + 2] - db[i + 2]) > tolerance || Math.Abs(da[i + 3] - db[i + 3]) > tolerance)
                count++;
        }
        return count;
    }

    private static PixelBuffer HalveBox(PixelBuffer source)
    {
        int w = Math.Max(1, source.Width / 2), h = Math.Max(1, source.Height / 2);
        var result = new PixelBuffer(w, h);
        var src = source.Data;
        var dst = result.Data;
        for (int y = 0; y < h; y++)
        {
            int r0 = (2 * y) * source.Stride;
            int r1 = Math.Min(2 * y + 1, source.Height - 1) * source.Stride;
            for (int x = 0; x < w; x++)
            {
                int c0 = 2 * x * 4, c1 = Math.Min(2 * x + 1, source.Width - 1) * 4;
                int d = (y * w + x) * 4;
                for (int c = 0; c < 4; c++)
                    dst[d + c] = (byte)((src[r0 + c0 + c] + src[r0 + c1 + c] + src[r1 + c0 + c] + src[r1 + c1 + c] + 2) >> 2);
            }
        }
        return result;
    }

    private static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
}
