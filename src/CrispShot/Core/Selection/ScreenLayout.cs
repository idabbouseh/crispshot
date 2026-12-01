using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Selection;

/// <summary>One display as the overlay sees it: bounds in physical pixels and its DPI scale.</summary>
public readonly struct ScreenMonitor
{
    public ScreenMonitor(RectI bounds, double scale)
    {
        Bounds = bounds;
        Scale = scale > 0 ? scale : 1.0;
    }

    public RectI Bounds { get; }
    /// <summary>1.0 = 96 DPI.</summary>
    public double Scale { get; }

    /// <summary>A length in device-independent units converted to this monitor's pixels (at least 1).</summary>
    public int Px(double dip) => Math.Max(1, (int)Math.Round(dip * Scale));
}

/// <summary>The virtual screen and its monitors. Coordinates can be negative.</summary>
public sealed class ScreenLayout
{
    public ScreenLayout(IReadOnlyList<ScreenMonitor> monitors)
    {
        if (monitors == null || monitors.Count == 0) throw new ArgumentException("At least one monitor is required.", nameof(monitors));
        Monitors = monitors;
        var union = RectI.Empty;
        foreach (var m in monitors) union = union.Union(m.Bounds);
        if (union.IsEmpty) throw new ArgumentException("The monitors have no area.", nameof(monitors));
        VirtualBounds = union;
    }

    public IReadOnlyList<ScreenMonitor> Monitors { get; }
    public RectI VirtualBounds { get; }

    /// <summary>The monitor containing the point, else the nearest one (gaps between monitors of
    /// different sizes are not on any monitor).</summary>
    public ScreenMonitor MonitorAt(PointI p)
    {
        foreach (var m in Monitors)
        {
            if (m.Bounds.Contains(p)) return m;
        }
        var best = Monitors[0];
        long bestDistance = long.MaxValue;
        foreach (var m in Monitors)
        {
            long d = DistanceSquared(m.Bounds, p);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = m;
            }
        }
        return best;
    }

    /// <summary>The point moved onto the nearest pixel of the virtual screen.</summary>
    public PointI Clamp(PointI p) => new PointI(
        Math.Max(VirtualBounds.Left, Math.Min(VirtualBounds.Right - 1, p.X)),
        Math.Max(VirtualBounds.Top, Math.Min(VirtualBounds.Bottom - 1, p.Y)));

    /// <summary>The rectangle shifted (not shrunk) to lie inside the virtual screen; shrunk only
    /// when it is larger than the virtual screen.</summary>
    public RectI ClampInside(RectI r)
    {
        var vs = VirtualBounds;
        int w = Math.Min(r.Width, vs.Width);
        int h = Math.Min(r.Height, vs.Height);
        int x = Math.Max(vs.Left, Math.Min(vs.Right - w, r.X));
        int y = Math.Max(vs.Top, Math.Min(vs.Bottom - h, r.Y));
        return new RectI(x, y, w, h);
    }

    private static long DistanceSquared(RectI r, PointI p)
    {
        long dx = p.X < r.Left ? r.Left - p.X : p.X >= r.Right ? p.X - (r.Right - 1) : 0;
        long dy = p.Y < r.Top ? r.Top - p.Y : p.Y >= r.Bottom ? p.Y - (r.Bottom - 1) : 0;
        return dx * dx + dy * dy;
    }
}
