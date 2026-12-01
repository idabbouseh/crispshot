using System;
using System.Collections.Generic;
using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;

namespace CrispShot.Features.Recording;

/// <summary>What gets grabbed and at which size it is encoded.</summary>
internal sealed class CapturePlan
{
    public CapturePlan(RectI source, SizeI output, string? note)
    {
        Source = source;
        Output = output;
        Note = note;
    }

    /// <summary>Screen rectangle grabbed each frame, physical pixels.</summary>
    public RectI Source { get; }
    /// <summary>Encoded frame size.</summary>
    public SizeI Output { get; }
    /// <summary>Plain-English note for the toast when the size had to change, else null.</summary>
    public string? Note { get; }
    public bool IsScaled => Output != Source.Size;
}

/// <summary>Pure geometry of a recording: encoder size limits and where the control bar goes.</summary>
internal static class RecordingLayout
{
    /// <summary>The largest frame the Windows H.264 encoder takes (level 5.1/5.2).</summary>
    public static readonly SizeI Mp4Max = new SizeI(4096, 2304);
    /// <summary>Second try when the encoder refuses the first size (older or hardware encoders).</summary>
    public static readonly SizeI Mp4Fallback = new SizeI(1920, 1080);
    /// <summary>GIF has no hard limit, but above about 2 megapixels it cannot be encoded in real time.</summary>
    public const long GifMaxPixels = 1920L * 1080;
    public const int MinSide = 8;

    public static CapturePlan Plan(RectI region, RecordingFormat format) =>
        format == RecordingFormat.Mp4 ? PlanMp4(region, Mp4Max) : PlanGif(region);

    /// <summary>H.264 needs even sides: an odd side loses its last pixel column or row; a region
    /// beyond <paramref name="max"/> is scaled down to fit (aspect kept).</summary>
    public static CapturePlan PlanMp4(RectI region, SizeI max)
    {
        Validate(region);
        if (region.Width <= max.Width && region.Height <= max.Height)
        {
            var even = new RectI(region.X, region.Y, region.Width & ~1, region.Height & ~1);
            string? note = even.Size == region.Size ? null
                : "Recorded " + even.Width + " × " + even.Height + " (the video needs an even width and height).";
            return new CapturePlan(even, even.Size, note);
        }
        var fit = ImageOps.FitWithin(region.Size, max.Width, max.Height);
        var output = new SizeI(Math.Max(2, fit.Width & ~1), Math.Max(2, fit.Height & ~1));
        return new CapturePlan(region, output, ScaledNote(region.Size, output));
    }

    public static CapturePlan PlanGif(RectI region)
    {
        Validate(region);
        long pixels = region.Area;
        if (pixels <= GifMaxPixels) return new CapturePlan(region, region.Size, null);
        double factor = Math.Sqrt((double)GifMaxPixels / pixels);
        var output = new SizeI(Math.Max(1, (int)(region.Width * factor)), Math.Max(1, (int)(region.Height * factor)));
        return new CapturePlan(region, output, ScaledNote(region.Size, output));
    }

    private static void Validate(RectI region)
    {
        if (region.Width < MinSide || region.Height < MinSide)
            throw new ArgumentException("The area is too small to record. Select at least " + MinSide + " × " + MinSide + " pixels.");
    }

    private static string ScaledNote(SizeI from, SizeI to) =>
        "Scaled from " + from.Width + " × " + from.Height + " to " + to.Width + " × " + to.Height + " (the encoder's limit).";

    /// <summary>
    /// Where the control bar goes, in physical pixels: centred below the region, else above it,
    /// else to its right or left, keeping <paramref name="gap"/> from the region (which includes
    /// the border) and staying inside the work area. When the region leaves no free spot (for
    /// example a full-screen recording) the bar goes to the work-area spot that overlaps the
    /// region least, bottom centre first.
    /// </summary>
    public static RectI PlaceBar(RectI region, SizeI bar, RectI workArea, int gap)
    {
        var keepOut = region.Inflate(gap, gap);
        int cx = region.X + (region.Width - bar.Width) / 2;
        int cy = region.Y + (region.Height - bar.Height) / 2;
        var candidates = new List<RectI>
        {
            new RectI(cx, keepOut.Bottom, bar.Width, bar.Height),
            new RectI(cx, keepOut.Top - bar.Height, bar.Width, bar.Height),
            new RectI(keepOut.Right, region.Bottom - bar.Height, bar.Width, bar.Height),
            new RectI(keepOut.Left - bar.Width, region.Bottom - bar.Height, bar.Width, bar.Height),
            new RectI(keepOut.Right, cy, bar.Width, bar.Height),
            new RectI(keepOut.Left - bar.Width, cy, bar.Width, bar.Height),
        };
        foreach (var c in candidates)
        {
            var clamped = Clamp(c, workArea);
            if (workArea.Contains(clamped) && !clamped.IntersectsWith(keepOut)) return clamped;
        }

        int margin = Math.Max(gap, 8);
        int left = workArea.X + margin, right = workArea.Right - margin - bar.Width;
        int top = workArea.Y + margin, bottom = workArea.Bottom - margin - bar.Height;
        int middle = workArea.X + (workArea.Width - bar.Width) / 2;
        var fallbacks = new[]
        {
            new RectI(middle, bottom, bar.Width, bar.Height),
            new RectI(middle, top, bar.Width, bar.Height),
            new RectI(right, bottom, bar.Width, bar.Height),
            new RectI(left, bottom, bar.Width, bar.Height),
            new RectI(right, top, bar.Width, bar.Height),
            new RectI(left, top, bar.Width, bar.Height),
        }.Select(r => Clamp(r, workArea));
        return fallbacks.OrderBy(r => r.Intersect(keepOut).Area).First();
    }

    private static RectI Clamp(RectI r, RectI area)
    {
        int x = Math.Max(area.X, Math.Min(r.X, area.Right - r.Width));
        int y = Math.Max(area.Y, Math.Min(r.Y, area.Bottom - r.Height));
        return new RectI(x, y, r.Width, r.Height);
    }
}
