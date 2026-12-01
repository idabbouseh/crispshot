using System;
using System.Runtime.InteropServices;

namespace CrispShot.Native;

internal static class Dwmapi
{
    private const string Dll = "dwmapi.dll";

    [DllImport(Dll)]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport(Dll)]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
}
