using System;
using System.Windows.Interop;
using CrispShot.Native;

namespace CrispShot.Platform;

/// <summary>A message-only window (parent HWND_MESSAGE) owned by the UI thread. It receives
/// hotkeys and IPC messages and is never visible. Note: FindWindow cannot see message-only
/// windows; use FindWindowEx with HWND_MESSAGE as the parent.</summary>
public sealed class MessageWindow : IDisposable
{
    private readonly HwndSource _source;

    public MessageWindow(string name)
    {
        var parameters = new HwndSourceParameters(name)
        {
            ParentWindow = NativeConstants.HWND_MESSAGE,
            WindowStyle = 0,
            Width = 0,
            Height = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(Hook);
    }

    public IntPtr Handle => _source.Handle;

    /// <summary>Called for every message; set handled to stop default processing.</summary>
    public event HwndSourceHook? Message;

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        var handler = Message;
        return handler != null ? handler(hwnd, msg, wParam, lParam, ref handled) : IntPtr.Zero;
    }

    public void Dispose()
    {
        _source.RemoveHook(Hook);
        _source.Dispose();
    }
}
