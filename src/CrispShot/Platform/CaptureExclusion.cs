using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using CrispShot.Native;

namespace CrispShot.Platform;

/// <summary>
/// Keeps the app's own transient windows (toasts, recording border and bar, scrolling HUD) out of
/// captures. Preferred: SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE), Windows 10 2004+.
/// Where that fails the window is registered here and hidden around every screen freeze.
/// </summary>
public static class CaptureExclusion
{
    private static readonly HashSet<IntPtr> Fallback = new HashSet<IntPtr>();
    private static readonly object Gate = new object();

    /// <summary>Excludes the window from screen capture. Returns false when only the hide-before-
    /// capture fallback applies. Call after the window has a handle; call <see cref="Remove"/>
    /// when it closes.</summary>
    public static bool Exclude(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) throw new ArgumentException("The window has no handle yet.", nameof(hwnd));
        if (User32.SetWindowDisplayAffinity(hwnd, NativeConstants.WDA_EXCLUDEFROMCAPTURE)) return true;
        Log.Info("WDA_EXCLUDEFROMCAPTURE not available (error " + Marshal.GetLastWin32Error() + "); the window will be hidden during captures.");
        lock (Gate) Fallback.Add(hwnd);
        return false;
    }

    public static void Remove(IntPtr hwnd)
    {
        lock (Gate) Fallback.Remove(hwnd);
    }

    /// <summary>Hides the fallback-registered windows that are visible, and shows them again
    /// (without activating) when disposed. Wrap every screen capture in it.</summary>
    public static IDisposable HideFallbackWindows()
    {
        List<IntPtr> hidden;
        lock (Gate)
        {
            Fallback.RemoveWhere(h => !User32.IsWindow(h));
            hidden = Fallback.Where(User32.IsWindowVisible).ToList();
        }
        foreach (var h in hidden) User32.ShowWindow(h, NativeConstants.SW_HIDE);
        return new Restore(hidden);
    }

    private sealed class Restore : IDisposable
    {
        private List<IntPtr>? _windows;

        public Restore(List<IntPtr> windows) => _windows = windows;

        public void Dispose()
        {
            var windows = _windows;
            _windows = null;
            if (windows == null) return;
            foreach (var h in windows)
            {
                if (User32.IsWindow(h)) User32.ShowWindow(h, NativeConstants.SW_SHOWNA);
            }
        }
    }
}
