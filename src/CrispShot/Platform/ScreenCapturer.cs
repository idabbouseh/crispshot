using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Native;

namespace CrispShot.Platform;

/// <summary>GDI screen capture into a <see cref="PixelBuffer"/>. Works in physical pixels;
/// coordinates may be negative on multi-monitor setups.</summary>
public static class ScreenCapturer
{
    public static PixelBuffer CaptureVirtualScreen(bool includeCursor = false) => Capture(Monitors.VirtualScreen, includeCursor);

    public static PixelBuffer Capture(RectI screenRect, bool includeCursor = false)
    {
        if (screenRect.IsEmpty) throw new ArgumentException("The capture rectangle is empty.", nameof(screenRect));
        int w = screenRect.Width, h = screenRect.Height;
        IntPtr screenDc = IntPtr.Zero, memDc = IntPtr.Zero, bitmap = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            screenDc = User32.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) throw new Win32Exception("GetDC failed.");
            memDc = Gdi32.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateCompatibleDC failed.");

            // Negative height = top-down rows, so the bits match PixelBuffer's layout directly.
            var header = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                biWidth = w,
                biHeight = -h,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = NativeConstants.BI_RGB,
            };
            bitmap = Gdi32.CreateDIBSection(screenDc, ref header, NativeConstants.DIB_RGB_COLORS, out IntPtr bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero || bits == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateDIBSection failed for " + w + "x" + h + ".");
            old = Gdi32.SelectObject(memDc, bitmap);

            // CAPTUREBLT includes layered windows (tooltips, menus, translucent apps).
            if (!Gdi32.BitBlt(memDc, 0, 0, w, h, screenDc, screenRect.X, screenRect.Y, NativeConstants.SRCCOPY | NativeConstants.CAPTUREBLT))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "BitBlt failed.");

            if (includeCursor) DrawCursor(memDc, screenRect.Location);
            Gdi32.GdiFlush();

            var buffer = new PixelBuffer(w, h);
            Marshal.Copy(bits, buffer.Data, 0, buffer.Data.Length);
            // GDI leaves the alpha byte at 0; screen content is opaque.
            ImageOps.MakeOpaque(buffer);
            return buffer;
        }
        finally
        {
            if (old != IntPtr.Zero) Gdi32.SelectObject(memDc, old);
            if (bitmap != IntPtr.Zero) Gdi32.DeleteObject(bitmap);
            if (memDc != IntPtr.Zero) Gdi32.DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) User32.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>Draws the current mouse pointer into a DC whose origin is at
    /// <paramref name="origin"/> in screen coordinates. Shared with recording.</summary>
    public static void DrawCursor(IntPtr hdc, PointI origin)
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf(typeof(CURSORINFO)) };
        if (!User32.GetCursorInfo(ref ci) || (ci.flags & NativeConstants.CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero)
            return;
        int hotX = 0, hotY = 0;
        if (User32.GetIconInfo(ci.hCursor, out var ii))
        {
            hotX = ii.xHotspot;
            hotY = ii.yHotspot;
            // GetIconInfo hands out copies of both bitmaps; they leak unless deleted.
            if (ii.hbmMask != IntPtr.Zero) Gdi32.DeleteObject(ii.hbmMask);
            if (ii.hbmColor != IntPtr.Zero) Gdi32.DeleteObject(ii.hbmColor);
        }
        int x = ci.ptScreenPos.X - hotX - origin.X;
        int y = ci.ptScreenPos.Y - hotY - origin.Y;
        if (!User32.DrawIconEx(hdc, x, y, ci.hCursor, 0, 0, 0, IntPtr.Zero, NativeConstants.DI_NORMAL))
            Log.Warn("DrawIconEx failed for the cursor, error " + Marshal.GetLastWin32Error());
    }
}
