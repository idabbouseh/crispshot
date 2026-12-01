using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using CrispShot.Core.Imaging;
using CrispShot.Core.Naming;
using CrispShot.Core.Workspace;
using CrispShot.Features.Editor;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Home;

/// <summary>A capture, opened image or recording shown in the main window this run.</summary>
internal sealed class WorkspaceItem
{
    private static int _nextId;

    public WorkspaceItem(string? filePath, bool isRecording)
    {
        Id = ++_nextId;
        FilePath = filePath;
        IsRecording = isRecording;
    }

    public int Id { get; }
    public string? FilePath { get; set; }
    public bool IsRecording { get; }
    /// <summary>The editable image while it is in memory; null once evicted (then the file is
    /// the image) and for recordings.</summary>
    public EditorSession? Session { get; set; }
    /// <summary>Small preview with the markup, frozen.</summary>
    public BitmapSource? Thumbnail { get; set; }
    /// <summary>A recording's first frame, when it was recorded this run.</summary>
    public PixelBuffer? FirstFrame { get; set; }
    public long LastUsed { get; set; }
    /// <summary>The last write of the flattened image, so writes to one file stay in order.</summary>
    public Task Writing { get; set; } = Task.FromResult(0);
    public string Name => FilePath != null ? Path.GetFileName(FilePath) : "Unsaved image";
}

/// <summary>
/// The captures and images of this run (PLAN 5.5, workspace). Each keeps its base image and
/// annotations in memory, so switching between them keeps the markup editable. The item's file
/// always shows what the user sees: the flattened image is written back when the user switches
/// away, copies, minimises or exits (encoded on a background thread). Base images and annotation
/// documents are never written to disk. At most <see cref="SessionBudget.MaxItems"/> items or
/// <see cref="SessionBudget.MaxBytes"/> stay editable; older ones are flattened to their file.
/// </summary>
internal sealed class Workspace
{
    public const int ThumbWidth = RecentCaptureLoader.ThumbWidth, ThumbHeight = RecentCaptureLoader.ThumbHeight;

    private readonly AppServices _services;
    private readonly List<WorkspaceItem> _items = new List<WorkspaceItem>();
    private long _clock;

    public Workspace(AppServices services) => _services = services;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<WorkspaceItem> Items => _items;

    public WorkspaceItem? Current { get; private set; }

    /// <summary>Items were added, removed, switched or got a new thumbnail or file.</summary>
    public event EventHandler? Changed;

    /// <summary>Limits used by <see cref="EnforceBudget"/> (the self-test lowers them).</summary>
    internal int MaxItems { get; set; } = SessionBudget.MaxItems;
    internal long MaxBytes { get; set; } = SessionBudget.MaxBytes;

    /// <summary>Adds a capture and makes it current. Its file arrives when the background save finishes.</summary>
    public WorkspaceItem AddCapture(CaptureResult capture)
    {
        var item = AddImage(capture.Image, capture.SavedPath);
        if (capture.SavedPath == null)
        {
            capture.WhenSaved.ContinueWith(t =>
            {
                if (t.Status != TaskStatus.RanToCompletion || t.Result == null) return;
                _services.RunOnUi(() => OnSaved(item, t.Result));
            }, TaskScheduler.Default);
        }
        return item;
    }

    /// <summary>Adds an image (a capture, a pasted image or an opened file) and makes it current.</summary>
    public WorkspaceItem AddImage(PixelBuffer image, string? filePath)
    {
        var item = new WorkspaceItem(filePath, isRecording: false)
        {
            Session = new EditorSession(image, _services, filePath),
            Thumbnail = MakeThumbnail(image),
        };
        _items.Insert(0, item);
        Select(item);
        return item;
    }

    public WorkspaceItem AddRecording(string path, PixelBuffer? firstFrame)
    {
        var existing = Find(path);
        if (existing != null && existing.IsRecording)
        {
            Select(existing);
            return existing;
        }
        var item = new WorkspaceItem(path, isRecording: true)
        {
            FirstFrame = firstFrame,
            Thumbnail = firstFrame != null ? MakeThumbnail(firstFrame) : null,
        };
        _items.Insert(0, item);
        Select(item);
        return item;
    }

    public WorkspaceItem? Find(string path) =>
        _items.FirstOrDefault(i => i.FilePath != null && string.Equals(i.FilePath, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Makes <paramref name="item"/> current. The item left behind writes its file; an
    /// evicted item is loaded again from its file.</summary>
    public void Select(WorkspaceItem? item)
    {
        if (item != null && !item.IsRecording && item.Session == null) Reload(item);
        var previous = Current;
        if (previous != null && !ReferenceEquals(previous, item)) Flush(previous, wait: false);
        Current = item;
        if (item != null) item.LastUsed = ++_clock;
        EnforceBudget();
        RaiseChanged();
    }

    /// <summary>Writes the flattened image of the current item (copy, minimise).</summary>
    public void FlushCurrent(bool wait = false)
    {
        if (Current != null && Flush(Current, wait)) RaiseChanged();
    }

    /// <summary>Writes every changed item and waits (exit).</summary>
    public void FlushAll()
    {
        foreach (var item in _items) Flush(item, wait: true);
    }

    /// <summary>Removes an item from the row and frees its memory (its file is left alone).</summary>
    public void Remove(WorkspaceItem item)
    {
        if (!_items.Remove(item)) return;
        item.Session?.Dispose();
        item.Session = null;
        if (ReferenceEquals(Current, item)) Current = null;
        RaiseChanged();
    }

    /// <summary>
    /// Writes the item's flattened image to its file when its markup changed since the last write.
    /// The export runs here (WPF rendering needs the UI thread); encoding and writing run on a
    /// background thread. Returns true when the thumbnail changed.
    /// </summary>
    internal bool Flush(WorkspaceItem item, bool wait)
    {
        var session = item.Session;
        if (session == null || session.IsDisposed || !session.ChangedSinceWrite) return false;
        PixelBuffer image;
        try
        {
            image = session.Export();
        }
        catch (Exception ex)
        {
            Log.Error("Flattening an image for its file failed.", ex);
            return false;
        }
        session.ChangedSinceWrite = false;
        item.Thumbnail = MakeThumbnail(image);
        string? path = item.FilePath;
        if (path == null) return true;
        int quality = _services.Settings.Capture.JpegQuality;
        item.Writing = item.Writing.ContinueWith(_ => Write(image, path, quality), TaskScheduler.Default);
        if (wait)
        {
            try
            {
                item.Writing.Wait(TimeSpan.FromSeconds(30));
            }
            catch (AggregateException)
            {
            }
        }
        return true;
    }

    private void Write(PixelBuffer image, string path, int quality)
    {
        try
        {
            ImageCodec.Save(image, path, quality);
            Log.Info("Wrote the marked-up image back to its file (" + image.Width + "x" + image.Height + ").");
        }
        catch (Exception ex)
        {
            // File names can contain a window title: log the kind of failure only.
            Log.Error("Writing the marked-up image to its file failed (" + ex.GetType().Name + ").", null);
            _services.RunOnUi(() => _services.Toasts.ShowMessage("Could not save your changes",
                "The marked-up image could not be written to its file. Use Save as to keep it.", ToastKind.Error));
        }
    }

    /// <summary>Flattens the least recently used items beyond the budget to their files and frees
    /// them; they stay in the row as plain images. One without a file is saved to the captures
    /// folder first when saving is on, and dropped otherwise.</summary>
    internal void EnforceBudget()
    {
        var usage = _items.Where(i => i.Session != null)
            .Select(i => new SessionUsage(i.Id, i.Session!.Bytes, i.LastUsed, ReferenceEquals(i, Current)));
        foreach (int id in SessionBudget.SelectEvictions(usage, MaxItems, MaxBytes).ToList())
        {
            var item = _items.First(i => i.Id == id);
            if (item.FilePath == null && _services.Settings.Capture.SaveToFile)
            {
                var settings = _services.Settings.Capture;
                item.FilePath = Paths.ResolveSavePath(settings, new FileNameContext(), Paths.ImageExtension(settings), null, p => false);
                item.Session!.ChangedSinceWrite = true;
            }
            Flush(item, wait: false);
            item.Session!.Dispose();
            item.Session = null;
            if (item.FilePath == null) _items.Remove(item);
            Log.Info("A capture left the editable set and was flattened.");
        }
    }

    private void Reload(WorkspaceItem item)
    {
        if (item.FilePath == null) throw new InvalidOperationException("The image is no longer available.");
        item.Writing.Wait(TimeSpan.FromSeconds(30));
        var image = ImageCodec.Load(item.FilePath);
        item.Session = new EditorSession(image, _services, item.FilePath);
        item.Thumbnail ??= MakeThumbnail(image);
    }

    private void OnSaved(WorkspaceItem item, string path)
    {
        if (!_items.Contains(item)) return;
        item.FilePath = path;
        if (item.Session != null) item.Session.FilePath = path;
        // Marked up while the original was still being saved, and already left behind: write now.
        if (!ReferenceEquals(item, Current)) Flush(item, wait: false);
        RaiseChanged();
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>A thumbnail that fills the recent row's box, decoded small.</summary>
    internal static BitmapSource MakeThumbnail(PixelBuffer image)
    {
        // The box height, but wide enough for the narrowest box of a very tall image (filled and clipped).
        double scale = Math.Min(1, Math.Max((double)ThumbHeight / image.Height, 176.0 / image.Width));
        int w = Math.Max(1, (int)Math.Round(image.Width * scale)), h = Math.Max(1, (int)Math.Round(image.Height * scale));
        var small = scale < 1 ? ImageOps.ScaleBilinear(image, w, h) : image;
        var source = ImageCodec.ToBitmapSource(small);
        if (source.CanFreeze && !source.IsFrozen) source.Freeze();
        return source;
    }
}
