using System.Collections.Generic;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Selection;

/// <summary>What the pointer hovers: a window from the pre-enumerated list, or a monitor.</summary>
public readonly struct HoverTarget
{
    public HoverTarget(RectI bounds, int windowIndex)
    {
        Bounds = bounds;
        WindowIndex = windowIndex;
    }

    /// <summary>Clipped to the virtual screen.</summary>
    public RectI Bounds { get; }
    /// <summary>Index into the window list, or -1 for a monitor.</summary>
    public int WindowIndex { get; }
    public bool IsWindow => WindowIndex >= 0;
}

public static class WindowLookup
{
    /// <summary>
    /// The frontmost window containing the point (the list is in z-order, front first), clipped to
    /// the virtual screen; when none contains it, the monitor under the point.
    /// </summary>
    public static HoverTarget Find(IReadOnlyList<RectI> windowsFrontToBack, ScreenLayout layout, PointI p)
    {
        if (windowsFrontToBack != null)
        {
            for (int i = 0; i < windowsFrontToBack.Count; i++)
            {
                var r = windowsFrontToBack[i].Intersect(layout.VirtualBounds);
                if (r.Contains(p)) return new HoverTarget(r, i);
            }
        }
        return new HoverTarget(layout.MonitorAt(p).Bounds, -1);
    }
}
