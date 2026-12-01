using System;
using System.Collections.Generic;

namespace CrispShot.Core.Stitching;

public enum AlignStatus { Aligned, NoMovement, Failed }

/// <summary>How far the content moved up between two frames.</summary>
public readonly struct Alignment
{
    public Alignment(AlignStatus status, int offset, double matchRatio, int anchors, bool decisive = false)
    {
        Decisive = decisive;
        Status = status;
        Offset = offset;
        MatchRatio = matchRatio;
        Anchors = anchors;
    }

    public AlignStatus Status { get; }
    /// <summary>Rows the content moved up (row y of the new frame shows row y + Offset of the old one).</summary>
    public int Offset { get; }
    /// <summary>Share of overlapping rows that matched at <see cref="Offset"/>.</summary>
    public double MatchRatio { get; }
    /// <summary>Matched rows whose content occurs only once in both frames (the strongest evidence).</summary>
    public int Anchors { get; }
    /// <summary>True when rows that occur only once settled the offset (no ambiguity from
    /// repeated or plain content).</summary>
    public bool Decisive { get; }

    public override string ToString() => Status + " offset " + Offset + " ratio " + MatchRatio.ToString("0.000") + " anchors " + Anchors + (Decisive ? " decisive" : "");
}

/// <summary>Rows at the top and bottom of the frame that stay put while the content scrolls
/// (sticky headers, footers, toolbars).</summary>
public readonly struct StaticBands
{
    public StaticBands(int top, int bottom)
    {
        Top = top;
        Bottom = bottom;
    }

    public int Top { get; }
    public int Bottom { get; }

    public override string ToString() => "top " + Top + ", bottom " + Bottom;
}

/// <summary>Pure alignment of two frames by their row hashes (PLAN 5.7).</summary>
public static class FrameAligner
{
    /// <summary>Leading and trailing rows that are identical in both frames. May over-count rows of
    /// plain background; <see cref="TrimBands"/> fixes that once the offset is known.</summary>
    public static StaticBands DetectRawBands(ulong[] prev, ulong[] cur)
    {
        Check(prev, cur);
        int h = prev.Length;
        int top = 0;
        while (top < h && prev[top] == cur[top]) top++;
        int bottom = 0;
        while (bottom < h - top && prev[h - 1 - bottom] == cur[h - 1 - bottom]) bottom++;
        return new StaticBands(top, bottom);
    }

    /// <summary>Gives back to the content the rows at the inner edge of each band that also fit the
    /// scroll by <paramref name="offset"/> (plain background directly under a header, for example).</summary>
    public static StaticBands TrimBands(ulong[] prev, ulong[] cur, StaticBands bands, int offset)
    {
        Check(prev, cur);
        int h = prev.Length;
        int top = bands.Top;
        while (top > 0 && top - 1 + offset < h && prev[top - 1 + offset] == cur[top - 1]) top--;
        int bottom = bands.Bottom;
        while (bottom > 0)
        {
            int row = h - bottom;
            if (row + offset >= h || prev[row + offset] != cur[row]) break;
            bottom--;
        }
        return new StaticBands(top, bottom);
    }

    /// <summary>
    /// Finds how far the rows [start, end) moved up from <paramref name="prev"/> to <paramref name="cur"/>.
    /// Candidates need <see cref="StitchOptions.MinMatchRatio"/> of their overlap to match. Among
    /// them, offsets that match the rows occurring only once (anchors) win; when content repeats and
    /// no anchor decides, the offset closest to <paramref name="expectedStep"/> (0 = unknown) wins.
    /// </summary>
    public static Alignment FindOffset(ulong[] prev, ulong[] cur, int start, int end, int expectedStep, StitchOptions options) =>
        FindOffset(prev, cur, start, end, expectedStep, options, 0, 0);

    /// <summary>As above, but rows [noiseFrom, noiseTo) of either frame (the hover zone under the
    /// parked cursor) are left out of the comparison: noise there can line up by chance over
    /// repeated content and outvote the real move.</summary>
    public static Alignment FindOffset(ulong[] prev, ulong[] cur, int start, int end, int expectedStep, StitchOptions options, int noiseFrom, int noiseTo)
    {
        Check(prev, cur);
        if (options == null) throw new ArgumentNullException(nameof(options));
        start = Math.Max(0, start);
        end = Math.Min(prev.Length, end);
        int m = end - start;
        if (m <= 0) return new Alignment(AlignStatus.Failed, 0, 0, 0);

        int still = 0;
        for (int y = start; y < end; y++)
            if (prev[y] == cur[y]) still++;
        double stillRatio = still / (double)m;
        var noMovement = new Alignment(AlignStatus.NoMovement, 0, stillRatio, 0);

        var anchor = FindAnchors(prev, cur, start, end);
        int minOverlap = Math.Max(Math.Max(1, options.MinOverlapRows), m / 20);
        var candidates = new List<Alignment>();
        var decisive = new List<bool>();
        int bestDecisive = 0;
        double bestRatio = 0;
        for (int d = 1; d <= m - minOverlap; d++)
        {
            int n = 0, matched = 0, anchors = 0, available = 0;
            for (int y = start, last = end - d; y < last; y++)
            {
                if ((y >= noiseFrom && y < noiseTo) || (y + d >= noiseFrom && y + d < noiseTo)) continue;
                n++;
                bool isAnchor = anchor[y - start];
                if (isAnchor) available++;
                if (cur[y] != prev[y + d]) continue;
                matched++;
                if (isAnchor) anchors++;
            }
            if (n < minOverlap) continue;
            double ratio = matched / (double)n;
            if (ratio < options.MinMatchRatio) continue;
            // Anchors decide only when most of the anchor rows in the overlap agree: a few stray
            // matches (hover noise lining up over repeated content) prove nothing.
            bool isDecisive = anchors >= 3 && anchors * 2 >= available;
            candidates.Add(new Alignment(AlignStatus.Aligned, d, ratio, anchors, isDecisive));
            decisive.Add(isDecisive);
            if (isDecisive) bestDecisive = Math.Max(bestDecisive, anchors);
            bestRatio = Math.Max(bestRatio, ratio);
        }
        bool stood = stillRatio >= options.NoMovementRatio;
        if (candidates.Count == 0) return stood ? noMovement : new Alignment(AlignStatus.Failed, 0, 0, 0);

        Alignment? best = null;
        for (int i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            if (bestDecisive > 0 ? !decisive[i] || c.Anchors < bestDecisive * 0.8 : c.MatchRatio < bestRatio - 0.02) continue;
            if (best == null || Better(c, best.Value, expectedStep)) best = c;
        }
        // A mostly plain page can look unmoved; a better-matching move backed by anchors wins.
        if (stood && !(best!.Value.Decisive && best.Value.MatchRatio > stillRatio)) return noMovement;
        return best!.Value;
    }

    private static bool Better(Alignment a, Alignment b, int expectedStep)
    {
        if (expectedStep > 0)
        {
            int da = Math.Abs(a.Offset - expectedStep), db = Math.Abs(b.Offset - expectedStep);
            if (da != db) return da < db;
        }
        if (a.Anchors != b.Anchors) return a.Anchors > b.Anchors;
        if (Math.Abs(a.MatchRatio - b.MatchRatio) > 1e-9) return a.MatchRatio > b.MatchRatio;
        // Same evidence: the smaller move keeps more overlap and never invents content.
        return a.Offset < b.Offset;
    }

    // A row of cur is an anchor when its content occurs exactly once in cur and once in prev.
    private static bool[] FindAnchors(ulong[] prev, ulong[] cur, int start, int end)
    {
        var inPrev = new Dictionary<ulong, int>(end - start);
        var inCur = new Dictionary<ulong, int>(end - start);
        for (int y = start; y < end; y++)
        {
            inPrev.TryGetValue(prev[y], out int p);
            inPrev[prev[y]] = p + 1;
            inCur.TryGetValue(cur[y], out int c);
            inCur[cur[y]] = c + 1;
        }
        var result = new bool[end - start];
        for (int y = start; y < end; y++)
            result[y - start] = inCur[cur[y]] == 1 && inPrev.TryGetValue(cur[y], out int p) && p == 1;
        return result;
    }

    private static void Check(ulong[] prev, ulong[] cur)
    {
        if (prev == null) throw new ArgumentNullException(nameof(prev));
        if (cur == null) throw new ArgumentNullException(nameof(cur));
        if (prev.Length != cur.Length) throw new ArgumentException("Frames must have the same height.", nameof(cur));
    }
}
