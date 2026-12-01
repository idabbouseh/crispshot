using System;
using System.Runtime.InteropServices;
using CrispShot.Native;

namespace CrispShot.Features.Overlay;

/// <summary>P/Invoke the overlay needs beyond Native/ (kept here per PLAN section 3).</summary>
internal static class OverlayNative
{
    public const int WM_GETMINMAXINFO = 0x0024;
    public const int WM_DPICHANGED = 0x02E0;

    public const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    public const int DWMWA_CLOAK = 13;

    [StructLayout(LayoutKind.Sequential)]
    public struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    public static extern int DwmFlush();

    /// <summary>Best effort: cloaks (true) or uncloaks the window. Returns false when DWM refused.</summary>
    public static bool SetCloak(IntPtr hwnd, bool cloak)
    {
        try
        {
            int value = cloak ? 1 : 0;
            return DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref value, sizeof(int)) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
        {
            return false;
        }
    }

    public static void DisableTransitions(IntPtr hwnd)
    {
        try
        {
            int value = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, ref value, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
        {
            // No DWM: nothing animates anyway.
        }
    }

    /// <summary>Waits for the next DWM frame so a just-hidden window is really off the screen.</summary>
    public static void Flush()
    {
        try
        {
            DwmFlush();
        }
        catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
        {
        }
    }
}
