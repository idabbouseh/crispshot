using System;
using System.Runtime.InteropServices;
using System.Windows;
using CrispShot.Core.Geometry;
using CrispShot.Core.Ocr;
using CrispShot.Native;
using CrispShot.Platform;

namespace CrispShot.Features.Ocr;

/// <summary>Places a SizeToContent flyout (OCR result window, scrolling HUD) next to a region in
/// physical pixels. Only moves the window: sizing it with SetWindowPos would make WPF switch
/// SizeToContent off, and the window would stop growing with its text.</summary>
internal static class FlyoutPositioning
{
    /// <summary>The window's size in physical pixels: its real size once shown, else its content
    /// measured at the scale of the target monitor.</summary>
    public static SizeI PhysicalSize(Window window, FrameworkElement content, double scale)
    {
        if (window.IsVisible) return WindowUtil.GetBoundsPhysical(window).Size;
        content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return new SizeI(WindowUtil.ToPhysical(content.DesiredSize.Width, scale), WindowUtil.ToPhysical(content.DesiredSize.Height, scale));
    }

    public static RectI PlaceNear(Window window, FrameworkElement content, RectI region)
    {
        var monitor = Monitors.FromRect(region);
        var size = PhysicalSize(window, content, monitor.Scale);
        var bounds = AnchoredPlacement.Place(region, size, monitor.WorkArea, WindowUtil.ToPhysical(8, monitor.Scale));
        IntPtr hwnd = WindowUtil.EnsureHandle(window);
        if (!User32.SetWindowPos(hwnd, NativeConstants.HWND_TOPMOST, bounds.X, bounds.Y, 0, 0, NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOACTIVATE))
            Log.Warn("Placing a flyout failed, error " + Marshal.GetLastWin32Error() + ".");
        return bounds;
    }
}
