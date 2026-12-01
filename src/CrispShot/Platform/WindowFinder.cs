using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using CrispShot.Core.Geometry;
using CrispShot.Native;

namespace CrispShot.Platform;

/// <summary>A top-level window. <see cref="Title"/> can contain customer data: never log it.</summary>
public sealed class WindowInfo
{
    public WindowInfo(IntPtr handle, string title, string processName, string className, int processId, RectI bounds)
    {
        Handle = handle;
        Title = title;
        ProcessName = processName;
        ClassName = className;
        ProcessId = processId;
        Bounds = bounds;
    }

    public IntPtr Handle { get; }
    public string Title { get; }
    /// <summary>Executable name without extension, for example "EXCEL"; empty when unknown.</summary>
    public string ProcessName { get; }
    public string ClassName { get; }
    public int ProcessId { get; }
    /// <summary>Visible frame in physical pixels (DWM extended frame bounds, without the invisible resize border).</summary>
    public RectI Bounds { get; }

    /// <summary>The taskbar ("Shell_TrayWnd" or a secondary "Shell_SecondaryTrayWnd").</summary>
    public bool IsTaskbar => ClassName == "Shell_TrayWnd" || ClassName == "Shell_SecondaryTrayWnd";
}

public static class WindowFinder
{
    private static readonly int OwnProcessId = Process.GetCurrentProcess().Id;

    /// <summary>Visible, non-minimised, non-cloaked top-level windows of other processes, front to
    /// back (z-order), with DWM frame bounds. The desktop itself is left out.</summary>
    public static IReadOnlyList<WindowInfo> TopLevelWindows() => TopLevelWindows(includeOwnWindows: false);

    /// <summary>Same, optionally including CrispShot's own windows (a pinned image, an open editor) so
    /// they can be click-selected. Own windows excluded from capture (toasts, recording bar) are
    /// still left out, because they are not in a screen capture either.</summary>
    public static IReadOnlyList<WindowInfo> TopLevelWindows(bool includeOwnWindows)
    {
        var result = new List<WindowInfo>();
        var processNames = new Dictionary<uint, string>();
        User32.EnumWindowsProc proc = (hwnd, _) =>
        {
            try
            {
                var info = Describe(hwnd, processNames, skipOwnProcess: !includeOwnWindows);
                if (info != null && !(includeOwnWindows && IsOwnExcludedFromCapture(hwnd))) result.Add(info);
            }
            catch (Exception ex)
            {
                Log.Warn("Skipping a window that could not be inspected.", ex);
            }
            return true;
        };
        if (!User32.EnumWindows(proc, IntPtr.Zero))
            Log.Warn("EnumWindows failed, error " + Marshal.GetLastWin32Error());
        GC.KeepAlive(proc);
        return result;
    }

    private static bool IsOwnExcludedFromCapture(IntPtr hwnd)
    {
        User32.GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == OwnProcessId && User32.GetWindowDisplayAffinity(hwnd, out uint affinity) && affinity != 0;
    }

    /// <summary>The foreground window when it is a normal window of another process, else null.</summary>
    public static WindowInfo? Foreground()
    {
        var hwnd = User32.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        var root = User32.GetAncestor(hwnd, NativeConstants.GA_ROOT);
        return Describe(root == IntPtr.Zero ? hwnd : root, new Dictionary<uint, string>(), skipOwnProcess: true);
    }

    /// <summary>Describes any window, including our own (used by self-tests and features).</summary>
    public static WindowInfo? FromHandle(IntPtr hwnd) => Describe(hwnd, new Dictionary<uint, string>(), skipOwnProcess: false);

    /// <summary>The visible frame of a window in physical pixels.</summary>
    public static RectI GetBounds(IntPtr hwnd)
    {
        if (Dwmapi.DwmGetWindowAttribute(hwnd, NativeConstants.DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame, Marshal.SizeOf(typeof(RECT))) == 0)
        {
            var r = frame.ToRectI();
            if (!r.IsEmpty) return r;
        }
        return User32.GetWindowRect(hwnd, out RECT rect) ? rect.ToRectI() : RectI.Empty;
    }

    private static WindowInfo? Describe(IntPtr hwnd, Dictionary<uint, string> processNames, bool skipOwnProcess)
    {
        if (!User32.IsWindowVisible(hwnd) || User32.IsIconic(hwnd)) return null;
        if (Dwmapi.DwmGetWindowAttribute(hwnd, NativeConstants.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return null;
        User32.GetWindowThreadProcessId(hwnd, out uint pid);
        if (skipOwnProcess && pid == OwnProcessId) return null;

        int exStyle = User32.GetWindowLong(hwnd, NativeConstants.GWL_EXSTYLE);
        // Click-through and fully transparent layered windows (game overlays, screen dimmers) are
        // not what the user points at.
        if ((exStyle & NativeConstants.WS_EX_TRANSPARENT) != 0 && (exStyle & NativeConstants.WS_EX_LAYERED) != 0) return null;
        if ((exStyle & NativeConstants.WS_EX_LAYERED) != 0 &&
            User32.GetLayeredWindowAttributes(hwnd, out _, out byte alpha, out uint flags) &&
            (flags & NativeConstants.LWA_ALPHA) != 0 && alpha == 0)
            return null;

        string className = GetClassName(hwnd);
        if (className == "Progman" || className == "WorkerW") return null;

        var bounds = GetBounds(hwnd);
        if (bounds.IsEmpty) return null;

        if (!processNames.TryGetValue(pid, out var processName))
        {
            processName = GetProcessName(pid);
            processNames[pid] = processName;
        }
        return new WindowInfo(hwnd, GetTitle(hwnd), processName, className, (int)pid, bounds);
    }

    private static string GetTitle(IntPtr hwnd)
    {
        int len = User32.GetWindowTextLength(hwnd);
        if (len <= 0) return "";
        var sb = new StringBuilder(len + 1);
        User32.GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string GetClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        return User32.GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    private static string GetProcessName(uint pid)
    {
        IntPtr h = Kernel32.OpenProcess(NativeConstants.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return Kernel32.QueryFullProcessImageName(h, 0, sb, ref size) ? Path.GetFileNameWithoutExtension(sb.ToString()) : "";
        }
        finally
        {
            Kernel32.CloseHandle(h);
        }
    }
}
