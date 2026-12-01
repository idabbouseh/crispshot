using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using CrispShot.Core.Geometry;
using CrispShot.Native;
using CrispShot.Platform;

namespace CrispShot.Features.Recording;

/// <summary>
/// Grabs a screen rectangle into one reused top-down 32-bit DIB section (no allocation per
/// frame, unlike ScreenCapturer.Capture). When the output size differs from the source it scales
/// with HALFTONE StretchBlt in the same step. Owned by the capture thread.
/// </summary>
internal sealed class FrameGrabber : IDisposable
{
    private readonly RectI _source;
    private readonly SizeI _output;
    private readonly bool _drawCursor;
    private IntPtr _memDc;
    private IntPtr _bitmap;
    private IntPtr _oldBitmap;
    private IntPtr _bits;

    public FrameGrabber(RectI source, SizeI output, bool drawCursor)
    {
        if (source.IsEmpty || output.Width <= 0 || output.Height <= 0) throw new ArgumentException("Empty capture rectangle.");
        _source = source;
        _output = output;
        _drawCursor = drawCursor;
        IntPtr screenDc = User32.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) throw new Win32Exception("GetDC failed.");
        try
        {
            _memDc = Gdi32.CreateCompatibleDC(screenDc);
            if (_memDc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateCompatibleDC failed.");
            var header = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                biWidth = output.Width,
                biHeight = -output.Height, // top-down, matching the encoders' input layout
                biPlanes = 1,
                biBitCount = 32,
                biCompression = NativeConstants.BI_RGB,
            };
            _bitmap = Gdi32.CreateDIBSection(screenDc, ref header, NativeConstants.DIB_RGB_COLORS, out _bits, IntPtr.Zero, 0);
            if (_bitmap == IntPtr.Zero || _bits == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateDIBSection failed for " + output.Width + "x" + output.Height + ".");
            _oldBitmap = Gdi32.SelectObject(_memDc, _bitmap);
            if (IsScaled)
            {
                RecordingNative.SetStretchBltMode(_memDc, RecordingNative.HALFTONE);
                RecordingNative.SetBrushOrgEx(_memDc, 0, 0, IntPtr.Zero);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            User32.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public bool IsScaled => _output.Width != _source.Width || _output.Height != _source.Height;
    public int FrameBytes => _output.Width * _output.Height * 4;

    /// <summary>Grabs the current screen content into <paramref name="destination"/>.</summary>
    public void Grab(byte[] destination)
    {
        if (destination.Length < FrameBytes) throw new ArgumentException("Buffer too small.", nameof(destination));
        IntPtr screenDc = User32.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) throw new Win32Exception("GetDC failed.");
        try
        {
            // No CAPTUREBLT: with DWM composition the screen DC already contains layered windows,
            // and CAPTUREBLT makes the mouse pointer flicker when used many times per second.
            bool ok = IsScaled
                ? RecordingNative.StretchBlt(_memDc, 0, 0, _output.Width, _output.Height, screenDc,
                    _source.X, _source.Y, _source.Width, _source.Height, NativeConstants.SRCCOPY)
                : Gdi32.BitBlt(_memDc, 0, 0, _output.Width, _output.Height, screenDc, _source.X, _source.Y, NativeConstants.SRCCOPY);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), IsScaled ? "StretchBlt failed." : "BitBlt failed.");
            if (_drawCursor)
            {
                // DrawCursor works in the DC's own pixels; for a scaled grab place the pointer at
                // its scaled position (the pointer itself keeps its size).
                var origin = _source.Location;
                if (IsScaled)
                {
                    var cursor = Monitors.CursorPosition();
                    int sx = _source.X + (int)((cursor.X - _source.X) * (1 - (double)_output.Width / _source.Width));
                    int sy = _source.Y + (int)((cursor.Y - _source.Y) * (1 - (double)_output.Height / _source.Height));
                    origin = new PointI(sx, sy);
                }
                ScreenCapturer.DrawCursor(_memDc, origin);
            }
            Gdi32.GdiFlush();
            Marshal.Copy(_bits, destination, 0, FrameBytes);
        }
        finally
        {
            User32.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public void Dispose()
    {
        if (_oldBitmap != IntPtr.Zero) Gdi32.SelectObject(_memDc, _oldBitmap);
        if (_bitmap != IntPtr.Zero) Gdi32.DeleteObject(_bitmap);
        if (_memDc != IntPtr.Zero) Gdi32.DeleteDC(_memDc);
        _oldBitmap = _bitmap = _memDc = _bits = IntPtr.Zero;
    }
}
