using System;

namespace CrispShot.Core.Stitching;

/// <summary>
/// Decides how many scroll units (wheel notches, arrow presses) to send per step. It learns how
/// many pixels one unit moves from each aligned frame and aims for a step of about half the
/// scrolling content height, growing at most twofold per step while matches are unambiguous,
/// holding while they rest on repeated content, and halving as soon as one is weak (few matching
/// rows). Pure; the capture loop feeds it.
/// </summary>
public sealed class ScrollStepPlanner
{
    private readonly int _maxUnits;

    public ScrollStepPlanner(int initialUnits, int maxUnits = 20)
    {
        _maxUnits = Math.Max(1, maxUnits);
        Units = Clamp(initialUnits, 1, _maxUnits);
    }

    /// <summary>Units to send for the next step.</summary>
    public int Units { get; private set; }

    /// <summary>Learned pixels per unit (0 until the first aligned step).</summary>
    public double PixelsPerUnit { get; private set; }

    /// <summary>The offset the next step should produce (0 while unknown).</summary>
    public int ExpectedStep => PixelsPerUnit > 0 ? (int)Math.Round(PixelsPerUnit * Units) : 0;

    /// <summary>Feeds back the frame that followed <paramref name="unitsSent"/> units.
    /// <paramref name="contentHeight"/> is the scrolling part of the frame (without sticky bands).</summary>
    public void Observe(int unitsSent, Alignment alignment, int contentHeight)
    {
        if (alignment.Status != AlignStatus.Aligned || unitsSent <= 0 || alignment.Offset <= 0) return;
        double perUnit = alignment.Offset / (double)unitsSent;
        // A much shorter move than predicted is the end of the page, not a new rate.
        bool clipped = PixelsPerUnit > 0 && perUnit < PixelsPerUnit * 0.6;
        if (!clipped) PixelsPerUnit = perUnit;
        if (alignment.MatchRatio < 0.9)
        {
            Units = Math.Max(1, Units / 2);
            return;
        }
        if (PixelsPerUnit <= 0) return;
        int desired = (int)Math.Floor(contentHeight / 2.0 / PixelsPerUnit);
        // Repeated or plain content was matched by the predicted step, not by unique rows: keep the
        // step (shrinking only if the target says so) until unique rows confirm the rate again.
        int ceiling = alignment.Decisive ? Math.Min(_maxUnits, Units * 2) : Units;
        Units = Clamp(desired, 1, ceiling);
    }

    private static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
}
