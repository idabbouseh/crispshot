using System;
using System.Runtime.InteropServices;

namespace CrispShot.Features.Home;

/// <summary>DWM calls for hiding the main window before a capture.</summary>
internal static class HomeNative
{
    private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;

    /// <summary>Turns off the window's show and hide animations, so a hidden window is gone at
    /// the next composition instead of fading out into the capture.</summary>
    public static void DisableTransitions(IntPtr hwnd)
    {
        int on = 1;
        int hr = DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, ref on, sizeof(int));
        if (hr < 0) Platform.Log.Warn("Could not turn off window transitions, HRESULT 0x" + hr.ToString("X8") + ".");
    }

    /// <summary>Blocks until DWM has composed the next frame (returns at once without composition).</summary>
    public static void WaitForComposition()
    {
        try
        {
            DwmFlush();
        }
        catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
        {
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
