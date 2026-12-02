using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using CrispShot.Native;
using WinForms = System.Windows.Forms;

namespace CrispShot.SelfTest;

/// <summary>
/// Finds windows a self-test left on screen: visible top-level windows of this process that were
/// not there before the test. A leftover window changes the screen (and which app is in the
/// foreground) for every later test, so the runner reports it on the test that left it and
/// closes it. Only this process's windows are listed; nothing is read from other apps.
/// </summary>
internal static class WindowLeakCheck
{
    private const int GWL_EXSTYLE = -20, WS_EX_TOPMOST = 0x8, WM_CLOSE = 0x10;

    public static HashSet<IntPtr> Snapshot()
    {
        uint pid = (uint)Process.GetCurrentProcess().Id;
        var set = new HashSet<IntPtr>();
        User32.EnumWindows((h, _) =>
        {
            User32.GetWindowThreadProcessId(h, out uint owner);
            if (owner == pid && User32.IsWindowVisible(h)) set.Add(h);
            return true;
        }, IntPtr.Zero);
        return set;
    }

    /// <summary>True when the foreground window belongs to this process.</summary>
    public static bool OwnsForeground()
    {
        var h = User32.GetForegroundWindow();
        if (h == IntPtr.Zero) return false;
        User32.GetWindowThreadProcessId(h, out uint owner);
        return owner == (uint)Process.GetCurrentProcess().Id;
    }

    /// <summary>The .NET type that owns the window (a WPF window, a WinForms form or a popup).</summary>
    public static string TypeOf(IntPtr h)
    {
        var app = Application.Current;
        if (app != null)
        {
            foreach (Window w in app.Windows)
                if (new WindowInteropHelper(w).Handle == h) return w.GetType().Name;
        }
        if (WinForms.Control.FromHandle(h) is WinForms.Control c) return c.GetType().Name;
        if (HwndSource.FromHwnd(h)?.RootVisual is object root) return root.GetType().Name;
        return "native";
    }

    public static string Describe(IntPtr h)
    {
        var cls = new StringBuilder(256);
        User32.GetClassName(h, cls, cls.Capacity);
        User32.GetWindowRect(h, out RECT r);
        bool topmost = (User32.GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        return string.Format(CultureInfo.InvariantCulture, "{0} (class {1}, {2}x{3} at {4},{5}{6})",
            TypeOf(h), cls, r.Right - r.Left, r.Bottom - r.Top, r.Left, r.Top, topmost ? ", topmost" : "");
    }

    public static void Close(IntPtr h)
    {
        var app = Application.Current;
        if (app != null)
        {
            foreach (Window w in app.Windows.Cast<Window>().ToList())
            {
                if (new WindowInteropHelper(w).Handle != h) continue;
                try
                {
                    w.Close();
                }
                catch (InvalidOperationException)
                {
                    w.Hide();
                }
                return;
            }
        }
        if (WinForms.Control.FromHandle(h) is WinForms.Form f)
        {
            f.Close();
            return;
        }
        User32.PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }
}
