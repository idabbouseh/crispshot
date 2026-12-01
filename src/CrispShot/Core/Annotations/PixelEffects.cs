using System;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;

namespace CrispShot.Core.Annotations;

/// <summary>
/// The result of a pixel effect: <see cref="Pixels"/> stretched over <see cref="Target"/> and
/// clipped to <see cref="Area"/> (all in base-image pixels). A pixelated area is one patch pixel
/// per block, and very large areas are computed at reduced resolution, so a patch never costs a
/// full-size bitmap.
/// </summary>
public sealed class EffectPatch
{
    public EffectPatch(PixelBuffer pixels, RectI area, RectI target, bool smooth)
    {
        Pixels = pixels ?? throw new ArgumentNullException(nameof(pixels));
        Area = area;
        Target = target;
        Smooth = smooth;
    }

    public PixelBuffer Pixels { get; }
    /// <summary>The part of the image the effect covers (draw clipped to this).</summary>
    public RectI Area { get; }
    /// <summary>Where the patch is stretched to. Contains <see cref="Area"/>.</summary>
    public RectI Target { get; }
    /// <summary>True when the patch was computed at reduced resolution and should be scaled with
    /// smooth filtering; false means nearest-neighbour (exact blocks or 1:1 pixels).</summary>
    public bool Smooth { get; }
    /// <summary>Image pixels per patch pixel along each axis (1 = full resolution).</summary>
    public int Scale => Pixels.Width > 0 ? Target.Width / Pixels.Width : 1;
}

/// <summary>Pixel effects for redaction and highlighting, computed from the base image only.
/// Pure functions; safe on any thread.</summary>
public static class PixelEffects
{
    /// <summary>Above this many patch pixels the work is done at reduced resolution.</summary>
    public const int MaxPatchPixels = 4_000_000;
    public const int BlurPasses = 3;

    /// <summary>Averages square blocks (anchored at the area's top-left). Null when the area does
    /// not overlap the image.</summary>
    public static EffectPatch? Pixelate(PixelBuffer source, RectI area, int block)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        var a = area.Intersect(source.Bounds);
        if (a.IsEmpty) return null;
        int b = Math.Max(2, block);
        while ((long)CeilDiv(a.Width, b) * CeilDiv(a.Height, b) > MaxPatchPixels) b *= 2;
        int nx = CeilDiv(a.Width, b), ny = CeilDiv(a.Height, b);
        var patch = new PixelBuffer(nx, ny);
        var src = source.Data;
        var dst = patch.Data;
        int stride = source.Stride;
        for (int by = 0; by < ny; by++)
        {
            int y0 = a.Y + by * b, y1 = Math.Min(a.Bottom, y0 + b);
            for (int bx = 0; bx < nx; bx++)
            {
                int x0 = a.X + bx * b, x1 = Math.Min(a.Right, x0 + b);
                long s0 = 0, s1 = 0, s2 = 0, s3 = 0;
                for (int y = y0; y < y1; y++)
                {
                    int i = y * stride + x0 * 4;
                    int end = y * stride + x1 * 4;
                    for (; i < end; i += 4)
                    {
                        s0 += src[i];
                        s1 += src[i + 1];
                        s2 += src[i + 2];
                        s3 += src[i + 3];
                    }
                }
                long n = (long)(x1 - x0) * (y1 - y0);
                int d = (by * nx + bx) * 4;
                dst[d] = (byte)((s0 + n / 2) / n);
                dst[d + 1] = (byte)((s1 + n / 2) / n);
                dst[d + 2] = (byte)((s2 + n / 2) / n);
                dst[d + 3] = (byte)((s3 + n / 2) / n);
            }
        }
        return new EffectPatch(patch, a, new RectI(a.X, a.Y, nx * b, ny * b), smooth: false);
    }

    /// <summary>A strong blur (<see cref="BlurPasses"/> box passes, close to a Gaussian) that
    /// samples the surrounding image so edges do not fade. Null when the area is outside the image.</summary>
    public static EffectPatch? Blur(PixelBuffer source, RectI area, int radius)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        var a = area.Intersect(source.Bounds);
        if (a.IsEmpty) return null;
        int r = Math.Max(1, radius);
        var work = a.Inflate(r * BlurPasses, r * BlurPasses).Intersect(source.Bounds);
        int f = ScaleFor(work.Area);
        var small = Downsample(source, work, f);
        int rs = Math.Max(1, (int)Math.Round((double)r / f));
        var data = small.Data;
        var temp = new byte[data.Length];
        for (int pass = 0; pass < BlurPasses; pass++)
        {
            BoxBlurHorizontal(data, temp, small.Width, small.Height, rs);
            BoxBlurVertical(temp, data, small.Width, small.Height, rs);
        }
        // The part of the reduced work buffer that covers the area.
        int dx0 = (a.X - work.X) / f, dy0 = (a.Y - work.Y) / f;
        int dx1 = Math.Min(small.Width, CeilDiv(a.Right - work.X, f));
        int dy1 = Math.Min(small.Height, CeilDiv(a.Bottom - work.Y, f));
        var patch = small.Crop(RectI.FromLTRB(dx0, dy0, dx1, dy1));
        var target = new RectI(work.X + dx0 * f, work.Y + dy0 * f, patch.Width * f, patch.Height * f);
        return new EffectPatch(patch, a, target, smooth: f > 1);
    }

    /// <summary>Multiplies the area with the colour per channel (a highlighter: white becomes the
    /// colour, black stays black, so text stays crisp). Alpha is kept.</summary>
    public static EffectPatch? Multiply(PixelBuffer source, RectI area, uint argb)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        var a = area.Intersect(source.Bounds);
        if (a.IsEmpty) return null;
        int f = ScaleFor(a.Area);
        var patch = Downsample(source, a, f);
        int cb = (int)(argb & 0xFF), cg = (int)((argb >> 8) & 0xFF), cr = (int)((argb >> 16) & 0xFF);
        var lb = Lut(cb);
        var lg = Lut(cg);
        var lr = Lut(cr);
        var d = patch.Data;
        for (int i = 0; i < d.Length; i += 4)
        {
            d[i] = lb[d[i]];
            d[i + 1] = lg[d[i + 1]];
            d[i + 2] = lr[d[i + 2]];
        }
        var target = new RectI(a.X, a.Y, patch.Width * f, patch.Height * f);
        return new EffectPatch(patch, a, target, smooth: f > 1);
    }

    /// <summary>The area in one solid colour (a 1 x 1 patch stretched over it).</summary>
    public static EffectPatch? SolidFill(SizeI imageSize, RectI area, uint argb)
    {
        var a = area.Intersect(new RectI(0, 0, imageSize.Width, imageSize.Height));
        if (a.IsEmpty) return null;
        var patch = new PixelBuffer(1, 1);
        patch.SetPixel(0, 0, argb | 0xFF000000u);
        return new EffectPatch(patch, a, a, smooth: false);
    }

    /// <summary>Paints the patch into the image in place (nearest-neighbour, clipped to the
    /// patch area). The editor draws patches with WPF instead; this is the reference used by the
    /// tests and for flattening without a UI.</summary>
    public static void Apply(PixelBuffer image, EffectPatch patch)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));
        if (patch == null) throw new ArgumentNullException(nameof(patch));
        var a = patch.Area.Intersect(image.Bounds);
        if (a.IsEmpty) return;
        var p = patch.Pixels;
        var src = p.Data;
        var dst = image.Data;
        var t = patch.Target;
        var xMap = new int[a.Width];
        for (int x = 0; x < a.Width; x++)
            xMap[x] = Clamp((int)((long)(a.X + x - t.X) * p.Width / t.Width), 0, p.Width - 1) * 4;
        for (int y = a.Y; y < a.Bottom; y++)
        {
            int py = Clamp((int)((long)(y - t.Y) * p.Height / t.Height), 0, p.Height - 1);
            int srcRow = py * p.Stride;
            int dstRow = y * image.Stride + a.X * 4;
            for (int x = 0; x < a.Width; x++)
            {
                int s = srcRow + xMap[x];
                int d = dstRow + x * 4;
                dst[d] = src[s];
                dst[d + 1] = src[s + 1];
                dst[d + 2] = src[s + 2];
                dst[d + 3] = src[s + 3];
            }
        }
    }

    /// <summary>The reduction factor that keeps a computation over <paramref name="pixels"/> under
    /// <see cref="MaxPatchPixels"/>.</summary>
    public static int ScaleFor(long pixels)
    {
        if (pixels <= MaxPatchPixels) return 1;
        return (int)Math.Ceiling(Math.Sqrt((double)pixels / MaxPatchPixels));
    }

    /// <summary>The region averaged over f x f boxes (a plain copy when f is 1). The last row and
    /// column average whatever part of their box lies inside the region.</summary>
    private static PixelBuffer Downsample(PixelBuffer source, RectI region, int f)
    {
        if (f <= 1) return source.Crop(region);
        int w = CeilDiv(region.Width, f), h = CeilDiv(region.Height, f);
        var result = new PixelBuffer(w, h);
        var src = source.Data;
        var dst = result.Data;
        int stride = source.Stride;
        var sums = new long[w * 4];
        var counts = new int[w];
        for (int oy = 0; oy < h; oy++)
        {
            Array.Clear(sums, 0, sums.Length);
            Array.Clear(counts, 0, counts.Length);
            int y0 = region.Y + oy * f, y1 = Math.Min(region.Bottom, y0 + f);
            for (int y = y0; y < y1; y++)
            {
                int row = y * stride;
                for (int x = 0; x < region.Width; x++)
                {
                    int ox = x / f;
                    int i = row + (region.X + x) * 4;
                    int s = ox * 4;
                    sums[s] += src[i];
                    sums[s + 1] += src[i + 1];
                    sums[s + 2] += src[i + 2];
                    sums[s + 3] += src[i + 3];
                    counts[ox]++;
                }
            }
            int drow = oy * result.Stride;
            for (int ox = 0; ox < w; ox++)
            {
                int n = counts[ox];
                for (int c = 0; c < 4; c++) dst[drow + ox * 4 + c] = (byte)((sums[ox * 4 + c] + n / 2) / n);
            }
        }
        return result;
    }

    private static void BoxBlurHorizontal(byte[] src, byte[] dst, int w, int h, int r)
    {
        int window = 2 * r + 1;
        int half = window / 2;
        for (int y = 0; y < h; y++)
        {
            int row = y * w * 4;
            int s0 = 0, s1 = 0, s2 = 0, s3 = 0;
            for (int k = -r; k <= r; k++)
            {
                int i = row + Clamp(k, 0, w - 1) * 4;
                s0 += src[i]; s1 += src[i + 1]; s2 += src[i + 2]; s3 += src[i + 3];
            }
            for (int x = 0; x < w; x++)
            {
                int d = row + x * 4;
                dst[d] = (byte)((s0 + half) / window);
                dst[d + 1] = (byte)((s1 + half) / window);
                dst[d + 2] = (byte)((s2 + half) / window);
                dst[d + 3] = (byte)((s3 + half) / window);
                int o = row + Clamp(x - r, 0, w - 1) * 4;
                int n = row + Clamp(x + r + 1, 0, w - 1) * 4;
                s0 += src[n] - src[o]; s1 += src[n + 1] - src[o + 1]; s2 += src[n + 2] - src[o + 2]; s3 += src[n + 3] - src[o + 3];
            }
        }
    }

    private static void BoxBlurVertical(byte[] src, byte[] dst, int w, int h, int r)
    {
        int window = 2 * r + 1;
        int half = window / 2;
        int stride = w * 4;
        for (int x = 0; x < w; x++)
        {
            int col = x * 4;
            int s0 = 0, s1 = 0, s2 = 0, s3 = 0;
            for (int k = -r; k <= r; k++)
            {
                int i = Clamp(k, 0, h - 1) * stride + col;
                s0 += src[i]; s1 += src[i + 1]; s2 += src[i + 2]; s3 += src[i + 3];
            }
            for (int y = 0; y < h; y++)
            {
                int d = y * stride + col;
                dst[d] = (byte)((s0 + half) / window);
                dst[d + 1] = (byte)((s1 + half) / window);
                dst[d + 2] = (byte)((s2 + half) / window);
                dst[d + 3] = (byte)((s3 + half) / window);
                int o = Clamp(y - r, 0, h - 1) * stride + col;
                int n = Clamp(y + r + 1, 0, h - 1) * stride + col;
                s0 += src[n] - src[o]; s1 += src[n + 1] - src[o + 1]; s2 += src[n + 2] - src[o + 2]; s3 += src[n + 3] - src[o + 3];
            }
        }
    }

    private static byte[] Lut(int factor)
    {
        var lut = new byte[256];
        for (int i = 0; i < 256; i++) lut[i] = (byte)((i * factor + 127) / 255);
        return lut;
    }

    private static int CeilDiv(int a, int b) => (a + b - 1) / b;

    private static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
}
