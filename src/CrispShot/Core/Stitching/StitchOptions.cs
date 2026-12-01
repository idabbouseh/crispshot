namespace CrispShot.Core.Stitching;

/// <summary>Tuning for <see cref="ScrollStitcher"/> and <see cref="FrameAligner"/>.</summary>
public sealed class StitchOptions
{
    /// <summary>Width of the strip at the right edge left out of row matching (scroll bar). When
    /// the strip turns out to change independently of the content it is cropped from the result.</summary>
    public int ScrollbarStripPx { get; set; } = 24;

    /// <summary>The result never gets taller than this.</summary>
    public int MaxHeightPx { get; set; } = 30000;

    /// <summary>Share of overlapping rows that must match for an offset to count (the rest is
    /// tolerated noise such as a hover highlight under the cursor).</summary>
    public double MinMatchRatio { get; set; } = 0.6;

    /// <summary>Share of rows that must stay put for a frame to count as "did not move".</summary>
    public double NoMovementRatio { get; set; } = 0.97;

    /// <summary>Smallest overlap, in rows, between two frames that alignment accepts.</summary>
    public int MinOverlapRows { get; set; } = 8;

    /// <summary>Frame row where hover noise is expected (the parked cursor); -1 = the middle.
    /// Where two frames disagree about a row, the copy farther from this row is kept.</summary>
    public int NoiseRow { get; set; } = -1;

    /// <summary>Rows on each side of <see cref="NoiseRow"/> left out of alignment (at most a
    /// sixteenth of the frame height, so small frames keep enough rows to align on).</summary>
    public int NoiseHalfHeight { get; set; } = 32;
}
