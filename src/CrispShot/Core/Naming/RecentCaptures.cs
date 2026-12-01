using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CrispShot.Core.Naming;

/// <summary>Picks the newest capture images for the main window's "Recent captures" row.</summary>
public static class RecentCaptures
{
    public const int DefaultCount = 8;

    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg" };
    private static readonly string[] RecordingExtensions = { ".mp4", ".gif" };

    /// <summary>True for the image formats captures are saved in (recordings are left out).</summary>
    public static bool IsImage(string path) =>
        ImageExtensions.Contains(Path.GetExtension(path) ?? "", StringComparer.OrdinalIgnoreCase);

    /// <summary>True for the formats recordings are saved in (MP4 and GIF).</summary>
    public static bool IsRecording(string path) =>
        RecordingExtensions.Contains(Path.GetExtension(path) ?? "", StringComparer.OrdinalIgnoreCase);

    /// <summary>The newest images and recordings first, at most <paramref name="count"/>.</summary>
    public static IReadOnlyList<string> NewestCaptures(IEnumerable<KeyValuePair<string, DateTime>> files, int count = DefaultCount) =>
        files.Where(f => IsImage(f.Key) || IsRecording(f.Key))
            .OrderByDescending(f => f.Value)
            .ThenBy(f => f.Key, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(0, count))
            .Select(f => f.Key)
            .ToList();

    /// <summary>The newest images first, at most <paramref name="count"/>; ties keep the path order
    /// so the row does not shuffle between refreshes.</summary>
    public static IReadOnlyList<string> Newest(IEnumerable<KeyValuePair<string, DateTime>> files, int count = DefaultCount) =>
        files.Where(f => IsImage(f.Key))
            .OrderByDescending(f => f.Value)
            .ThenBy(f => f.Key, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(0, count))
            .Select(f => f.Key)
            .ToList();
}
