using System;
using System.Collections.Generic;
using System.Globalization;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Workspace;

/// <summary>Where the main window opens: its saved place when that is still on a screen, else
/// centred on the primary monitor. All rectangles are physical pixels.</summary>
public static class WindowPlacement
{
    /// <summary>How much of the window's top strip (the title bar) must be on a work area for the
    /// saved place to count as on screen.</summary>
    public const int MinVisibleWidth = 120, MinVisibleHeight = 24;

    public static RectI Restore(RectI? saved, IReadOnlyList<RectI> workAreas, RectI primaryWork, SizeI defaultSize, SizeI minSize)
    {
        if (saved is RectI s && s.Width >= minSize.Width && s.Height >= minSize.Height)
        {
            var titleStrip = new RectI(s.X, s.Y, s.Width, Math.Min(s.Height, 32));
            foreach (var work in workAreas)
            {
                var visible = titleStrip.Intersect(work);
                if (visible.Width >= MinVisibleWidth && visible.Height >= MinVisibleHeight) return s;
            }
        }
        int w = Math.Min(Math.Max(defaultSize.Width, minSize.Width), primaryWork.Width);
        int h = Math.Min(Math.Max(defaultSize.Height, minSize.Height), primaryWork.Height);
        return new RectI(primaryWork.X + (primaryWork.Width - w) / 2, primaryWork.Y + (primaryWork.Height - h) / 2, w, h);
    }

    /// <summary>"x,y,w,h" as stored in the settings.</summary>
    public static string Format(RectI r) =>
        string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}", r.X, r.Y, r.Width, r.Height);

    public static RectI? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text!.Split(',');
        if (parts.Length != 4) return null;
        var v = new int[4];
        for (int i = 0; i < 4; i++)
            if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i])) return null;
        if (v[2] <= 0 || v[3] <= 0) return null;
        return new RectI(v[0], v[1], v[2], v[3]);
    }
}
