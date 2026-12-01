using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Native;
using CrispShot.Platform;

namespace CrispShot.Features.Overlay;

/// <summary>
/// The frozen screen as two GDI DIB sections selected into memory DCs: the original and a copy
/// dimmed by <see cref="DimAmount"/>. Painting is then two BitBlts, which stays smooth on large
/// multi-monitor desktops. Owns every GDI object it creates; dispose it when the overlay closes.
/// </summary>
internal sealed class OverlaySurface : IDisposable
{
    /// <summary>The share of black blended over the screen outside the selection.</summary>
    public const double DimAmount = 0.45;

    private IntPtr _brightBitmap, _dimBitmap, _brightOld, _dimOld;

    private Task? _fill;

    /// <param name="fillInBackground">Copy and dim on the thread pool, so the caller can create
    /// the overlay window meanwhile; call <see cref="WaitReady"/> before the first paint.</param>
    public OverlaySurface(PixelBuffer frozen, RectI bounds, bool fillInBackground = false)
    {
        Frozen = frozen ?? throw new ArgumentNullException(nameof(frozen));
        if (frozen.Width != bounds.Width || frozen.Height != bounds.Height)
            throw new ArgumentException("The frozen image must cover the bounds exactly.", nameof(bounds));
        Bounds = bounds;
        try
        {
            BrightDc = CreateDib(frozen.Width, frozen.Height, out _brightBitmap, out _brightOld, out IntPtr brightBits);
            DimDc = CreateDib(frozen.Width, frozen.Height, out _dimBitmap, out _dimOld, out IntPtr dimBits);
            if (fillInBackground) _fill = Task.Run(() => Fill(frozen, brightBits, dimBits));
            else Fill(frozen, brightBits, dimBits);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Blocks until a background fill has finished (rethrows its failure).</summary>
    public void WaitReady()
    {
        var fill = _fill;
        if (fill == null) return;
        _fill = null;
        try
        {
            fill.Wait();
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1)
        {
            throw ex.InnerExceptions[0];
        }
    }

    public PixelBuffer Frozen { get; }
    /// <summary>Screen rectangle covered by the frozen image (the virtual screen).</summary>
    public RectI Bounds { get; }
    public IntPtr BrightDc { get; private set; }
    public IntPtr DimDc { get; private set; }

    /// <summary>The frozen pixel at a screen point as 0xAARRGGBB, or null outside the image.</summary>
    public uint? PixelAt(PointI screen)
    {
        int x = screen.X - Bounds.X, y = screen.Y - Bounds.Y;
        if (x < 0 || y < 0 || x >= Frozen.Width || y >= Frozen.Height) return null;
        return Frozen.GetPixel(x, y);
    }

    public void Dispose()
    {
        // Never free the bitmaps while the fill may still write into them.
        try
        {
            WaitReady();
        }
        catch (Exception ex)
        {
            Log.Warn("Preparing the overlay image failed.", ex);
        }
        Release(BrightDc, _brightOld, _brightBitmap);
        Release(DimDc, _dimOld, _dimBitmap);
        BrightDc = DimDc = IntPtr.Zero;
        _brightBitmap = _dimBitmap = _brightOld = _dimOld = IntPtr.Zero;
    }

    private static IntPtr CreateDib(int width, int height, out IntPtr bitmap, out IntPtr old, out IntPtr bits)
    {
        bitmap = old = bits = IntPtr.Zero;
        IntPtr dc = Gdi32.CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateCompatibleDC failed.");
        // Negative height = top-down rows, the same layout as PixelBuffer.
        var header = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
            biWidth = width,
            biHeight = -height,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = NativeConstants.BI_RGB,
        };
        bitmap = Gdi32.CreateDIBSection(dc, ref header, NativeConstants.DIB_RGB_COLORS, out bits, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero || bits == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            Gdi32.DeleteDC(dc);
            throw new Win32Exception(error, "CreateDIBSection failed for " + width + "x" + height + ".");
        }
        old = Gdi32.SelectObject(dc, bitmap);
        return dc;
    }

    // One pass per row band, in parallel: a copy for the bright DIB and a dimmed copy for the
    // other. Two 4K monitors are 16 million pixels, so per-pixel managed calls would be far too slow.
    private static unsafe void Fill(PixelBuffer frozen, IntPtr brightBits, IntPtr dimBits)
    {
        int width = frozen.Width, height = frozen.Height;
        uint keep = (uint)Math.Round((1 - DimAmount) * 256);
        fixed (byte* src = frozen.Data)
        {
            IntPtr srcPtr = (IntPtr)src;
            int bands = Math.Max(1, Math.Min(Environment.ProcessorCount * 2, height / 32));
            int rowsPerBand = (height + bands - 1) / bands;
            Parallel.For(0, bands, band =>
            {
                int y0 = band * rowsPerBand;
                int y1 = Math.Min(height, y0 + rowsPerBand);
                if (y0 >= y1) return;
                long offset = (long)y0 * width;
                long count = (long)(y1 - y0) * width;
                uint* s = (uint*)srcPtr + offset;
                uint* b = (uint*)brightBits + offset;
                uint* d = (uint*)dimBits + offset;
                Buffer.MemoryCopy(s, b, count * 4, count * 4);
                for (long i = 0; i < count; i++)
                {
                    uint px = s[i];
                    // Red and blue in one multiply, green in another; matches ImageOps.Dim exactly.
                    uint rb = ((px & 0x00FF00FFu) * keep >> 8) & 0x00FF00FFu;
                    uint g = ((px & 0x0000FF00u) * keep >> 8) & 0x0000FF00u;
                    d[i] = (px & 0xFF000000u) | rb | g;
                }
            });
        }
    }

    private static void Release(IntPtr dc, IntPtr old, IntPtr bitmap)
    {
        if (dc != IntPtr.Zero && old != IntPtr.Zero) Gdi32.SelectObject(dc, old);
        if (bitmap != IntPtr.Zero && !Gdi32.DeleteObject(bitmap)) Log.Warn("DeleteObject failed for an overlay bitmap.");
        if (dc != IntPtr.Zero && !Gdi32.DeleteDC(dc)) Log.Warn("DeleteDC failed for an overlay DC.");
    }
}
