using System;
using System.Runtime.InteropServices;

namespace CrispShot.Native;

internal static class Shcore
{
    /// <summary>Windows 8.1+. Returns an HRESULT; callers fall back to 96 DPI on failure.</summary>
    [DllImport("shcore.dll")]
    public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
