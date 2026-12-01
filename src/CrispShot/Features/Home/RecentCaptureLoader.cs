using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using CrispShot.Core.Naming;
using CrispShot.Platform;

namespace CrispShot.Features.Home;

/// <summary>A recent capture or recording and its thumbnail (frozen, so it can cross threads;
/// null for an MP4, which WPF cannot decode).</summary>
internal sealed class RecentCapture
{
    public RecentCapture(string path, BitmapSource? thumbnail)
    {
        Path = path;
        Thumbnail = thumbnail;
    }

    public string Path { get; }
    public BitmapSource? Thumbnail { get; }
    public bool IsRecording => RecentCaptures.IsRecording(Path);
}

/// <summary>Finds the newest images and recordings in the captures folder and its monthly subfolders and decodes
/// small thumbnails. Runs on a background thread; never reads more than the first level of
/// subfolders, so a captures folder pointed at a big tree stays fast.</summary>
internal static class RecentCaptureLoader
{
    /// <summary>Decoded size: twice the shown size, sharp up to 200% scaling.</summary>
    public const int ThumbWidth = 464, ThumbHeight = 232;

    public static IReadOnlyList<RecentCapture> Load(string folder, int count = RecentCaptures.DefaultCount)
    {
        var result = new List<RecentCapture>();
        foreach (var path in RecentCaptures.NewestCaptures(Enumerate(folder), count))
        {
            if (string.Equals(System.IO.Path.GetExtension(path), ".mp4", StringComparison.OrdinalIgnoreCase))
            {
                result.Add(new RecentCapture(path, null));
                continue;
            }
            var thumb = Decode(path);
            if (thumb != null) result.Add(new RecentCapture(path, thumb));
        }
        return result;
    }

    private static IEnumerable<KeyValuePair<string, DateTime>> Enumerate(string folder)
    {
        var files = new List<KeyValuePair<string, DateTime>>();
        if (!Directory.Exists(folder)) return files;
        var folders = new List<string> { folder };
        try
        {
            folders.AddRange(Directory.EnumerateDirectories(folder));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Log.Warn("Could not list the subfolders of the captures folder.", ex);
        }
        foreach (var dir in folders)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    if (RecentCaptures.IsImage(file) || RecentCaptures.IsRecording(file)) files.Add(new KeyValuePair<string, DateTime>(file, File.GetLastWriteTimeUtc(file)));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Warn("Could not list a captures subfolder.", ex);
            }
        }
        return files;
    }

    /// <summary>Decodes at reduced size: only enough pixels to fill the thumbnail box.</summary>
    private static BitmapSource? Decode(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                BitmapCacheOption.None).Frames[0];
            int width = header.PixelWidth, height = header.PixelHeight;
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            // The box follows the image's aspect between limits and is filled (UniformToFill):
            // decode to the box height, or to the box width for very wide images; never larger
            // than the image itself.
            if ((double)width / Math.Max(1, height) > (double)ThumbWidth / ThumbHeight)
                image.DecodePixelHeight = Math.Min(height, ThumbHeight);
            else
                image.DecodePixelWidth = Math.Min(width, Math.Max(1, (int)Math.Round((double)ThumbHeight * width / Math.Max(1, height))));
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException ||
                                   ex is FileFormatException || ex is InvalidOperationException || ex is ArgumentException)
        {
            // File names can contain a window title ({title} in the name pattern): log the kind only.
            Log.Warn("Could not make a thumbnail for a recent capture (" + ex.GetType().Name + ").");
            return null;
        }
    }
}
