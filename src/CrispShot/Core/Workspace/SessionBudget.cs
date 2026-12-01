using System;
using System.Collections.Generic;
using System.Linq;

namespace CrispShot.Core.Workspace;

/// <summary>One editable capture held in memory, as the budget sees it.</summary>
public readonly struct SessionUsage
{
    public SessionUsage(int id, long bytes, long lastUsed, bool isCurrent)
    {
        Id = id;
        Bytes = bytes;
        LastUsed = lastUsed;
        IsCurrent = isCurrent;
    }

    public int Id { get; }
    public long Bytes { get; }
    /// <summary>Any increasing stamp; larger is more recent.</summary>
    public long LastUsed { get; }
    public bool IsCurrent { get; }
}

/// <summary>
/// Keeps the editable captures in memory within a budget: at most <see cref="MaxItems"/> items
/// and <see cref="MaxBytes"/> bytes, whichever is reached first. The least recently used go
/// first; the item on screen is never evicted, even when it alone is over the byte limit.
/// </summary>
public static class SessionBudget
{
    public const int MaxItems = 12;
    public const long MaxBytes = 300L * 1024 * 1024;

    /// <summary>Memory an item holds: the base image plus the canvas copy of it (BGRA, 4 bytes
    /// per pixel each). Effect patches are small and bounded by the image, so they are left out.</summary>
    public static long EstimateBytes(int width, int height) => 2L * 4 * Math.Max(0, width) * Math.Max(0, height);

    /// <summary>The ids to evict, oldest first.</summary>
    public static IReadOnlyList<int> SelectEvictions(IEnumerable<SessionUsage> items, int maxItems = MaxItems, long maxBytes = MaxBytes)
    {
        var list = items.ToList();
        int count = list.Count;
        long bytes = list.Sum(i => i.Bytes);
        var evict = new List<int>();
        foreach (var item in list.Where(i => !i.IsCurrent).OrderBy(i => i.LastUsed))
        {
            if (count <= maxItems && bytes <= maxBytes) break;
            evict.Add(item.Id);
            count--;
            bytes -= item.Bytes;
        }
        return evict;
    }
}
