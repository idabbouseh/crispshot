using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Platform;

namespace CrispShot.Features.Guides;

/// <summary>
/// Automatic click capture, all of it (GUIDE-BUILDER section 6). While a guide with "Capture a
/// step on every mouse click" is running, Raw Input delivers mouse reports for the whole desktop
/// to a hidden window of ours. Only the mouse is registered (usage page 1, usage 2, see
/// <see cref="RawMouseRequest"/>); only button-down flags are read; movement, the wheel and the
/// keyboard are never looked at. Registration is removed when the session pauses or finishes.
/// No hook is installed: Raw Input is a read-only notification and cannot block or alter input.
/// </summary>
internal sealed class GuideRawMouse : IDisposable
{
    private const int WM_INPUT = 0x00FF;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIM_TYPEMOUSE = 0;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private readonly Action<ClickAction, PointI> _onPress;
    private HwndSource? _sink;

    /// <param name="onPress">Called on the UI thread for each left or right button press, with the
    /// pointer position in physical screen pixels.</param>
    public GuideRawMouse(Action<ClickAction, PointI> onPress) => _onPress = onPress;

    public bool IsRegistered { get; private set; }

    public bool Register()
    {
        if (IsRegistered) return true;
        // A hidden top-level tool window (not a message-only one) is the documented target for
        // RIDEV_INPUTSINK; it is never shown.
        _sink ??= new HwndSource(new HwndSourceParameters("CrispShot guide clicks")
        {
            WindowStyle = 0,
            ExtendedWindowStyle = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            Width = 0,
            Height = 0,
        });
        _sink.AddHook(OnMessage);
        if (!Call(RawMouseRequest.Register(), _sink.Handle))
        {
            Log.Warn("RegisterRawInputDevices for the mouse failed (error " + Marshal.GetLastWin32Error() + "); clicks are not captured.");
            _sink.RemoveHook(OnMessage);
            return false;
        }
        IsRegistered = true;
        Log.Info("Automatic click capture on (raw mouse input registered).");
        return true;
    }

    public void Unregister()
    {
        if (!IsRegistered) return;
        IsRegistered = false;
        _sink?.RemoveHook(OnMessage);
        if (!Call(RawMouseRequest.Remove(), IntPtr.Zero))
            Log.Warn("Removing the raw mouse registration failed (error " + Marshal.GetLastWin32Error() + ").");
        else
            Log.Info("Automatic click capture off (raw mouse input removed).");
    }

    public void Dispose()
    {
        Unregister();
        _sink?.Dispose();
        _sink = null;
    }

    /// <summary>The (usage page, usage) pairs this process has registered for raw input.</summary>
    public static IReadOnlyList<(ushort Page, ushort Usage)> RegisteredDevices()
    {
        var result = new List<(ushort, ushort)>();
        uint count = 0;
        int size = Marshal.SizeOf(typeof(RAWINPUTDEVICE));
        if (GetRegisteredRawInputDevices(null, ref count, (uint)size) == unchecked((uint)-1) || count == 0) return result;
        var devices = new RAWINPUTDEVICE[count];
        uint got = GetRegisteredRawInputDevices(devices, ref count, (uint)size);
        if (got == unchecked((uint)-1)) return result;
        for (int i = 0; i < got; i++) result.Add((devices[i].usUsagePage, devices[i].usUsage));
        return result;
    }

    private static bool Call(IReadOnlyList<RawDeviceRequest> requests, IntPtr hwnd)
    {
        var devices = new RAWINPUTDEVICE[requests.Count];
        for (int i = 0; i < devices.Length; i++)
        {
            devices[i] = new RAWINPUTDEVICE
            {
                usUsagePage = requests[i].UsagePage,
                usUsage = requests[i].Usage,
                dwFlags = requests[i].Flags,
                hwndTarget = requests[i].WithWindow ? hwnd : IntPtr.Zero,
            };
        }
        return RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
    }

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Not handled: DefWindowProc must still see WM_INPUT so Windows frees the report.
        if (msg != WM_INPUT || !IsRegistered) return IntPtr.Zero;
        var action = ReadClick(lParam);
        if (action != ClickAction.None) _onPress(action, Monitors.CursorPosition());
        return IntPtr.Zero;
    }

    private static ClickAction ReadClick(IntPtr hRawInput)
    {
        int headerSize = Marshal.SizeOf(typeof(RAWINPUTHEADER));
        uint size = 0;
        if (GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, (uint)headerSize) != 0 || size < headerSize + 8) return ClickAction.None;
        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(hRawInput, RID_INPUT, buffer, ref size, (uint)headerSize) == unchecked((uint)-1)) return ClickAction.None;
            if ((uint)Marshal.ReadInt32(buffer) != RIM_TYPEMOUSE) return ClickAction.None;
            // RAWMOUSE: USHORT usFlags, then (ULONG-aligned) the union whose low word is usButtonFlags.
            ushort buttonFlags = (ushort)Marshal.ReadInt16(buffer, headerSize + 4);
            return RawMouseRequest.FromButtonFlags(buttonFlags);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices([In] RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRegisteredRawInputDevices([Out] RAWINPUTDEVICE[]? pRawInputDevices, ref uint puiNumDevices, uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);
}
