using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using CrispShot.Core.Geometry;
using CrispShot.Native;

namespace CrispShot.Platform;

/// <summary>One display. All rectangles are in physical pixels (the process is Per-Monitor-V2).</summary>
public sealed class MonitorInfo
{
    public MonitorInfo(IntPtr handle, RectI bounds, RectI workArea, int dpi, bool isPrimary, string deviceName)
    {
        Handle = handle;
        Bounds = bounds;
        WorkArea = workArea;
        Dpi = dpi;
        IsPrimary = isPrimary;
        DeviceName = deviceName;
    }

    public IntPtr Handle { get; }
    public RectI Bounds { get; }
    public RectI WorkArea { get; }
    public int Dpi { get; }
    /// <summary>Dpi / 96, for example 1.5 at 150% scaling.</summary>
    public double Scale => Dpi / 96.0;
    public bool IsPrimary { get; }
    public string DeviceName { get; }

    public override string ToString() => DeviceName + " " + Bounds + " @" + Dpi + "dpi" + (IsPrimary ? " primary" : "");
}

public static class Monitors
{
    /// <summary>All monitors, primary first. Never empty: falls back to the virtual-screen metrics.</summary>
    public static IReadOnlyList<MonitorInfo> All()
    {
        var handles = new List<IntPtr>();
        User32.MonitorEnumProc proc = (IntPtr h, IntPtr hdc, ref RECT r, IntPtr data) =>
        {
            handles.Add(h);
            return true;
        };
        if (!User32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero))
            Log.Warn("EnumDisplayMonitors failed, error " + Marshal.GetLastWin32Error());
        GC.KeepAlive(proc);

        var list = new List<MonitorInfo>();
        foreach (var h in handles)
        {
            var info = Describe(h);
            if (info != null) list.Add(info);
        }
        if (list.Count == 0)
        {
            var vs = MetricsVirtualScreen();
            list.Add(new MonitorInfo(IntPtr.Zero, vs, vs, 96, true, "fallback"));
        }
        return list.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToList();
    }

    public static MonitorInfo Primary => All()[0];

    /// <summary>The union of all monitors. Coordinates can be negative (monitors left of or above the primary).</summary>
    public static RectI VirtualScreen
    {
        get
        {
            var union = RectI.Empty;
            foreach (var m in All()) union = union.Union(m.Bounds);
            return union.IsEmpty ? MetricsVirtualScreen() : union;
        }
    }

    public static MonitorInfo FromPoint(PointI p)
    {
        var h = User32.MonitorFromPoint(new POINT(p.X, p.Y), NativeConstants.MONITOR_DEFAULTTONEAREST);
        return Find(h) ?? All().FirstOrDefault(m => m.Bounds.Contains(p)) ?? All()[0];
    }

    public static MonitorInfo FromRect(RectI r)
    {
        var rect = new RECT(r);
        var h = User32.MonitorFromRect(ref rect, NativeConstants.MONITOR_DEFAULTTONEAREST);
        return Find(h) ?? All().OrderByDescending(m => m.Bounds.Intersect(r).Area).First();
    }

    public static MonitorInfo FromWindow(IntPtr hwnd)
    {
        var h = User32.MonitorFromWindow(hwnd, NativeConstants.MONITOR_DEFAULTTONEAREST);
        return Find(h) ?? All()[0];
    }

    /// <summary>The pointer position in physical pixels.</summary>
    public static PointI CursorPosition()
    {
        if (User32.GetCursorPos(out var p)) return p.ToPointI();
        Log.Warn("GetCursorPos failed, error " + Marshal.GetLastWin32Error());
        return Primary.Bounds.Center;
    }

    public static MonitorInfo UnderCursor() => FromPoint(CursorPosition());

    private static MonitorInfo? Find(IntPtr handle) => handle == IntPtr.Zero ? null : Describe(handle);

    private static MonitorInfo? Describe(IntPtr h)
    {
        var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)), szDevice = "" };
        if (!User32.GetMonitorInfo(h, ref mi))
        {
            Log.Warn("GetMonitorInfo failed, error " + Marshal.GetLastWin32Error());
            return null;
        }
        return new MonitorInfo(h, mi.rcMonitor.ToRectI(), mi.rcWork.ToRectI(), GetDpi(h),
            (mi.dwFlags & NativeConstants.MONITORINFOF_PRIMARY) != 0, mi.szDevice ?? "");
    }

    private static int GetDpi(IntPtr monitor)
    {
        try
        {
            int hr = Shcore.GetDpiForMonitor(monitor, NativeConstants.MDT_EFFECTIVE_DPI, out uint x, out _);
            if (hr == 0 && x > 0) return (int)x;
            Log.Warn("GetDpiForMonitor failed with 0x" + hr.ToString("X8"));
        }
        catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
        {
            // Windows 8.0 and older: no per-monitor DPI.
        }
        return 96;
    }

    private static RectI MetricsVirtualScreen() => new RectI(
        User32.GetSystemMetrics(NativeConstants.SM_XVIRTUALSCREEN), User32.GetSystemMetrics(NativeConstants.SM_YVIRTUALSCREEN),
        User32.GetSystemMetrics(NativeConstants.SM_CXVIRTUALSCREEN), User32.GetSystemMetrics(NativeConstants.SM_CYVIRTUALSCREEN));
}
