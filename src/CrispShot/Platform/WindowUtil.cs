using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using CrispShot.Core.Geometry;
using CrispShot.Native;

namespace CrispShot.Platform;

/// <summary>Helpers for placing WPF windows in physical pixels (PLAN section 4, Coordinates).</summary>
public static class WindowUtil
{
    public static IntPtr EnsureHandle(Window window) => new WindowInteropHelper(window).EnsureHandle();

    /// <summary>
    /// Moves and sizes the window in physical pixels. Positioning first and sizing second matters:
    /// when the move crosses onto a monitor with another DPI, WPF applies the WM_DPICHANGED
    /// suggested size, which the second call overrides.
    /// </summary>
    public static void SetBoundsPhysical(Window window, RectI bounds, bool topmost = false)
    {
        FirstFrameGuard.Attach(window);
        IntPtr hwnd = EnsureHandle(window);
        uint flags = NativeConstants.SWP_NOACTIVATE | (topmost ? 0 : NativeConstants.SWP_NOZORDER);
        IntPtr after = topmost ? NativeConstants.HWND_TOPMOST : IntPtr.Zero;
        if (!User32.SetWindowPos(hwnd, after, bounds.X, bounds.Y, 0, 0, flags | NativeConstants.SWP_NOSIZE))
            Log.Warn("SetWindowPos (move) failed, error " + Marshal.GetLastWin32Error());
        if (!User32.SetWindowPos(hwnd, after, bounds.X, bounds.Y, bounds.Width, bounds.Height, flags))
            Log.Warn("SetWindowPos (size) failed, error " + Marshal.GetLastWin32Error());
    }

    /// <summary>
    /// Moves the window's top-left corner to a physical-pixel point without touching its size, for
    /// SizeToContent windows (toasts, flyouts) whose size WPF owns. Crossing onto a monitor with
    /// another DPI lets WPF rescale the content as usual.
    /// </summary>
    public static void MovePhysical(Window window, PointI location, bool topmost = false)
    {
        FirstFrameGuard.Attach(window);
        IntPtr hwnd = EnsureHandle(window);
        uint flags = NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_NOSIZE | (topmost ? 0 : NativeConstants.SWP_NOZORDER);
        IntPtr after = topmost ? NativeConstants.HWND_TOPMOST : IntPtr.Zero;
        if (!User32.SetWindowPos(hwnd, after, location.X, location.Y, 0, 0, flags))
            Log.Warn("SetWindowPos (move only) failed, error " + Marshal.GetLastWin32Error());
    }

    /// <summary>The window's frame in physical pixels.</summary>
    public static RectI GetBoundsPhysical(Window window) => WindowFinder.GetBounds(EnsureHandle(window));

    /// <summary>Makes the window a tool window (no taskbar button, not in Alt+Tab) that never
    /// takes focus when shown or clicked. Safe to call before the window is shown.</summary>
    public static void MakeNoActivate(Window window)
    {
        FirstFrameGuard.Attach(window);
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        IntPtr hwnd = EnsureHandle(window);
        int ex = User32.GetWindowLong(hwnd, NativeConstants.GWL_EXSTYLE);
        ex |= NativeConstants.WS_EX_NOACTIVATE | NativeConstants.WS_EX_TOOLWINDOW;
        User32.SetWindowLong(hwnd, NativeConstants.GWL_EXSTYLE, ex);
        User32.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER |
            NativeConstants.SWP_NOACTIVATE | NativeConstants.SWP_FRAMECHANGED);
    }

    /// <summary>Keeps the window out of screenshots and recordings (see <see cref="CaptureExclusion"/>).
    /// The window is unregistered automatically when it closes.</summary>
    public static bool ExcludeFromCapture(Window window)
    {
        FirstFrameGuard.Attach(window);
        IntPtr hwnd = EnsureHandle(window);
        window.Closed += (_, _) => CaptureExclusion.Remove(hwnd);
        return CaptureExclusion.Exclude(hwnd);
    }

    /// <summary>DPI scale of the monitor the window is on (1.0 = 96 DPI).</summary>
    public static double GetScale(Window window) => GetScale(EnsureHandle(window));

    public static double GetScale(IntPtr hwnd)
    {
        try
        {
            uint dpi = User32.GetDpiForWindow(hwnd);
            if (dpi > 0) return dpi / 96.0;
        }
        catch (EntryPointNotFoundException)
        {
            // Before Windows 10 1607.
        }
        return Monitors.FromWindow(hwnd).Scale;
    }

    public static MonitorInfo GetMonitor(Window window) => Monitors.FromWindow(EnsureHandle(window));

    /// <summary>Converts a physical-pixel length to WPF device-independent units for a monitor.</summary>
    public static double ToDip(int physical, double scale) => physical / (scale <= 0 ? 1 : scale);

    public static int ToPhysical(double dip, double scale) => (int)Math.Round(dip * (scale <= 0 ? 1 : scale));
}
