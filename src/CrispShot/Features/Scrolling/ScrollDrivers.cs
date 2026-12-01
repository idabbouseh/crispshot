using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using CrispShot.Core.Geometry;
using CrispShot.Core.Settings;
using CrispShot.Native;
using CrispShot.Platform;

namespace CrispShot.Features.Scrolling;

/// <summary>Moves the page under the capture region one step. Called on the capture thread.</summary>
internal interface IScrollDriver
{
    /// <summary>Before the first frame (park the cursor, remember the target window).</summary>
    void Begin();

    /// <summary>Scroll units (wheel notches, arrow presses) the first step sends.</summary>
    int InitialUnits { get; }

    /// <summary>False when the step size cannot be tuned (Page Down moves a page whatever happens).</summary>
    bool Adaptive { get; }

    void Scroll(int units);

    /// <summary>Always called at the end, also after an error (restore the cursor).</summary>
    void End();
}

internal static class ScrollDrivers
{
    public static IScrollDriver Create(ScrollingSettings settings, RectI region, IntPtr targetWindow) =>
        settings.Method switch
        {
            ScrollMethod.PageDown => new KeyScrollDriver(region, targetWindow, ScrollNative.VK_NEXT, 1, adaptive: false),
            ScrollMethod.DownArrow => new KeyScrollDriver(region, targetWindow, ScrollNative.VK_DOWN, Math.Max(1, settings.WheelNotches) * 3, adaptive: true),
            _ => new WheelScrollDriver(region, Math.Max(1, settings.WheelNotches)),
        };

    /// <summary>The top-level window under the middle of the region (what the keys must go to).</summary>
    public static IntPtr TopLevelWindowAt(RectI region)
    {
        var centre = new POINT(region.X + region.Width / 2, region.Y + region.Height / 2);
        IntPtr hwnd = ScrollNative.WindowFromPoint(centre);
        return hwnd == IntPtr.Zero ? IntPtr.Zero : User32.GetAncestor(hwnd, NativeConstants.GA_ROOT);
    }

    internal static void Send(INPUT[] inputs, string what)
    {
        uint sent = ScrollNative.SendInput((uint)inputs.Length, inputs, ScrollNative.InputSize);
        if (sent == inputs.Length) return;
        int error = Marshal.GetLastWin32Error();
        // Error 87 here means a wrong INPUT size; 5 means another desktop or a blocked session.
        throw new Win32Exception(error, "SendInput (" + what + ") sent " + sent + " of " + inputs.Length + " inputs, error " + error +
                                        ", INPUT size " + ScrollNative.InputSize + ".");
    }

    internal static PointI Centre(RectI r) => new PointI(r.X + r.Width / 2, r.Y + r.Height / 2);
}

/// <summary>The wheel goes to the window under the cursor, so the cursor is parked in the middle of
/// the region for the whole capture and put back afterwards. Never clicks.</summary>
internal sealed class WheelScrollDriver : IScrollDriver
{
    private const int NotchGapMs = 17;
    private readonly RectI _region;
    private readonly int _notches;
    private POINT _saved;
    private bool _haveSaved;

    public WheelScrollDriver(RectI region, int notches)
    {
        _region = region;
        _notches = notches;
    }

    public void Begin()
    {
        _haveSaved = User32.GetCursorPos(out _saved);
        if (!_haveSaved) Log.Warn("GetCursorPos failed, error " + Marshal.GetLastWin32Error() + "; the cursor will not be put back.");
        Park();
    }

    public int InitialUnits => _notches;

    public bool Adaptive => true;

    public void Scroll(int units)
    {
        // Re-park every step: the user may have nudged the mouse.
        Park();
        var input = new INPUT[1];
        input[0].type = ScrollNative.INPUT_MOUSE;
        input[0].u.mi.mouseData = unchecked((uint)-ScrollNative.WHEEL_DELTA);   // negative = towards the user (down)
        input[0].u.mi.dwFlags = ScrollNative.MOUSEEVENTF_WHEEL;
        for (int i = 0; i < Math.Max(1, units); i++)
        {
            // One notch per frame: WPF (and apps like it) add each notch to the offset of the last
            // layout pass, so notches that arrive together collapse into one.
            if (i > 0) Thread.Sleep(NotchGapMs);
            ScrollDrivers.Send(input, "wheel");
        }
    }

    public void End()
    {
        if (_haveSaved && !ScrollNative.SetCursorPos(_saved.X, _saved.Y))
            Log.Warn("Restoring the cursor failed, error " + Marshal.GetLastWin32Error() + ".");
    }

    private void Park()
    {
        var c = ScrollDrivers.Centre(_region);
        if (!ScrollNative.SetCursorPos(c.X, c.Y)) Log.Warn("SetCursorPos failed, error " + Marshal.GetLastWin32Error() + ".");
    }
}

/// <summary>Page Down or Down arrow presses, sent to the window that was active when the capture
/// started (focus is restored to it first if something else took it).</summary>
internal sealed class KeyScrollDriver : IScrollDriver
{
    private readonly RectI _region;
    private readonly ushort _vk;
    private readonly int _presses;
    private IntPtr _target;
    private bool _warned;

    public KeyScrollDriver(RectI region, IntPtr target, ushort vk, int presses, bool adaptive)
    {
        _region = region;
        _target = target;
        _vk = vk;
        _presses = presses;
        Adaptive = adaptive;
    }

    public int InitialUnits => _presses;

    public bool Adaptive { get; }

    public void Begin()
    {
        if (_target == IntPtr.Zero) _target = ScrollDrivers.TopLevelWindowAt(_region);
    }

    public void Scroll(int units)
    {
        int presses = Adaptive ? Math.Max(1, units) : _presses;
        if (_target != IntPtr.Zero && User32.GetForegroundWindow() != _target && !User32.SetForegroundWindow(_target) && !_warned)
        {
            _warned = true;
            Log.Warn("Could not give the focus back to the scrolled window; the keys go to the active window.");
        }
        ushort scan = (ushort)ScrollNative.MapVirtualKey(_vk, ScrollNative.MAPVK_VK_TO_VSC);
        var inputs = new INPUT[presses * 2];
        for (int i = 0; i < inputs.Length; i++)
        {
            inputs[i].type = ScrollNative.INPUT_KEYBOARD;
            inputs[i].u.ki.wVk = _vk;
            inputs[i].u.ki.wScan = scan;
            // Page Down and the arrows are extended keys; without the flag they read as the numeric keypad.
            inputs[i].u.ki.dwFlags = ScrollNative.KEYEVENTF_EXTENDEDKEY | (i % 2 == 1 ? ScrollNative.KEYEVENTF_KEYUP : 0);
        }
        ScrollDrivers.Send(inputs, "keys");
    }

    public void End()
    {
    }
}
