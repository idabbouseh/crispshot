using System;
using System.Runtime.InteropServices;
using CrispShot.Native;
using CrispShot.Platform;

namespace CrispShot.Features.Scrolling;

/// <summary>
/// Esc as a global hotkey, only while a scrolling capture runs (no keyboard hooks, PLAN rule 3).
/// It lives on its own message-only window rather than in <see cref="HotkeyManager"/>, whose
/// bindings are re-synced from settings at any time. Create and dispose on the UI thread.
/// </summary>
internal sealed class EscapeHotkey : IDisposable
{
    private const int HotkeyId = 0x5C01;
    private readonly MessageWindow _window;
    private readonly Action _pressed;
    private bool _registered;

    private EscapeHotkey(Action pressed)
    {
        _pressed = pressed;
        _window = new MessageWindow(AppInfo.Name + ".ScrollEsc");
        _window.Message += OnMessage;
        _registered = User32.RegisterHotKey(_window.Handle, HotkeyId, NativeConstants.MOD_NOREPEAT, ScrollNative.VK_ESCAPE);
        if (!_registered)
            Log.Warn("Esc could not be registered to stop the scrolling capture, error " + Marshal.GetLastWin32Error() + "; the Stop button still works.");
    }

    public bool IsRegistered => _registered;

    /// <summary>Registers Esc; never throws (the HUD's Stop button is the fallback).</summary>
    public static EscapeHotkey? TryRegister(Action pressed)
    {
        try
        {
            return new EscapeHotkey(pressed);
        }
        catch (Exception ex)
        {
            Log.Warn("Could not set up Esc for the scrolling capture.", ex);
            return null;
        }
    }

    public void Dispose()
    {
        if (_registered && !User32.UnregisterHotKey(_window.Handle, HotkeyId))
            Log.Warn("Unregistering Esc failed, error " + Marshal.GetLastWin32Error() + ".");
        _registered = false;
        _window.Message -= OnMessage;
        _window.Dispose();
    }

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != NativeConstants.WM_HOTKEY || wParam.ToInt32() != HotkeyId) return IntPtr.Zero;
        handled = true;
        _pressed();
        return IntPtr.Zero;
    }
}
