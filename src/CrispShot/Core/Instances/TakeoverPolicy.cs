using System;

namespace CrispShot.Core.Instances;

/// <summary>What a starting copy does when another copy is already running.</summary>
public enum TakeoverDecision
{
    /// <summary>Forward the command line and let the running copy show its window (as before 0.3).</summary>
    ShowRunningCopy,

    /// <summary>The running copy is older: ask it to exit, then start in its place.</summary>
    TakeOver,
}

/// <summary>
/// Decides when a newer copy replaces an older running one, so that updating is just running the
/// new exe. Pure: the shell reads the versions from the exe files and carries out the result.
/// </summary>
public static class TakeoverPolicy
{
    /// <summary>Take over only from a strictly older copy. An unknown version or path (the running
    /// copy could not be inspected) keeps the old behaviour.</summary>
    public static TakeoverDecision Decide(Version ours, string ourPath, Version? theirs, string? theirPath)
    {
        if (ours == null) throw new ArgumentNullException(nameof(ours));
        if (theirs == null || string.IsNullOrEmpty(theirPath) || string.IsNullOrEmpty(ourPath)) return TakeoverDecision.ShowRunningCopy;
        return Compare(theirs, ours) < 0 ? TakeoverDecision.TakeOver : TakeoverDecision.ShowRunningCopy;
    }

    /// <summary>
    /// Whether an older copy that ignored the handover request may be ended: its exe has the same
    /// file name as ours (case-insensitive) and a strictly lower file version. Anything else is
    /// left running.
    /// </summary>
    public static bool MayEndOldCopy(Version ours, string ourPath, Version? theirs, string? theirPath)
    {
        if (ours == null) throw new ArgumentNullException(nameof(ours));
        if (theirs == null || string.IsNullOrEmpty(theirPath) || string.IsNullOrEmpty(ourPath)) return false;
        string a = FileName(ourPath), b = FileName(theirPath!);
        if (a.Length == 0 || !string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return false;
        return Compare(theirs, ours) < 0;
    }

    // Windows paths; split by hand so the unit tests behave the same on Linux.
    private static string FileName(string path) => path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1);

    /// <summary>Parses "0.3.0" or "0.3.0.0"; null when it is not a version.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string t = text!.Trim();
        int cut = t.IndexOfAny(new[] { '+', '-', ' ' });
        if (cut > 0) t = t.Substring(0, cut);
        return Version.TryParse(t, out var v) ? v : null;
    }

    // Version treats a missing component (-1) as smaller than 0, so "0.3" < "0.3.0"; files carry
    // four parts and assemblies three, so missing parts count as 0 here.
    private static int Compare(Version a, Version b)
    {
        int c = a.Major.CompareTo(b.Major);
        if (c != 0) return c;
        c = Math.Max(0, a.Minor).CompareTo(Math.Max(0, b.Minor));
        if (c != 0) return c;
        c = Math.Max(0, a.Build).CompareTo(Math.Max(0, b.Build));
        if (c != 0) return c;
        return Math.Max(0, a.Revision).CompareTo(Math.Max(0, b.Revision));
    }
}
