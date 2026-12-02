using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Naming;
using CrispShot.Core.Selection;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Toast;

/// <summary>
/// The app's toasts (PLAN 5.3): capture previews, file toasts for recordings, and messages.
/// Cards stack bottom-up in the work area of their monitor, at most three at a time.
/// </summary>
internal sealed class ToastService : IToastService
{
    public const int MaxOpen = 3;
    private const double MarginDip = 12;
    private const double GapDip = 8;

    private readonly AppServices _services;
    private readonly List<ToastWindow> _open = new List<ToastWindow>();

    public ToastService(AppServices services) => _services = services;

    /// <summary>Open toasts, oldest first.</summary>
    internal IReadOnlyList<ToastWindow> Open => _open;

    public void ShowCapture(CaptureResult capture)
    {
        if (capture == null) throw new ArgumentNullException(nameof(capture));
        OnUi(() => Present(BuildCapture(capture), capture.Monitor));
    }

    public void ShowFile(string path, PixelBuffer? thumbnail, string title)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        OnUi(() => Present(BuildFile(path, thumbnail, title), Monitors.UnderCursor()));
    }

    public void ShowMessage(string title, string message, ToastKind kind = ToastKind.Info)
    {
        OnUi(() => Present(BuildMessage(title ?? "", message ?? "", kind), Monitors.UnderCursor()));
    }

    internal ToastWindow BuildCapture(CaptureResult capture)
    {
        var settings = _services.Settings.Capture;
        var toast = new ToastWindow { CloseAfter = Duration(1) };
        toast.SetPreview(capture.Image, Glyphs.Picture);
        string size = OverlayText.Size(capture.Image.Width, capture.Image.Height);
        toast.SetText(settings.CopyToClipboard ? "Screenshot copied" : "Screenshot taken", size);
        TrackSave(toast, capture, size);

        toast.AddAction(Glyphs.Copy, "Copy", () => Run("Copying", () =>
        {
            ClipboardService.SetImage(capture.Image);
            toast.SetDetail(size + " · Copied");
        }));
        toast.AddAction(Glyphs.Edit, "Edit", () => Run("Opening the editor", () =>
        {
            toast.Close();
            _services.Editor.Open(capture);
        }));
        toast.AddAction(Glyphs.Pin, "Pin", () => Run("Pinning", () =>
        {
            toast.Close();
            _services.Pins.Pin(capture.Image, capture.SourceRect.IsEmpty ? (PointI?)null : capture.SourceRect.Location);
        }));
        toast.AddAction(Glyphs.SaveAs, "Save as", () => Run("Saving", () => SaveAs(toast, capture)));
        toast.AddAction(Glyphs.FolderOpen, "Open folder", () => Run("Opening the folder", () => OpenFolder(capture)));
        toast.AddAction(Glyphs.Close, "Close", toast.Close);
        toast.PreviewClicked += (_, _) => Run("Opening the editor", () =>
        {
            toast.Close();
            _services.Editor.Open(capture);
        });
        toast.DragFile = () => FileForDrag(capture);
        return toast;
    }

    internal ToastWindow BuildFile(string path, PixelBuffer? thumbnail, string title)
    {
        var toast = new ToastWindow { CloseAfter = Duration(1) };
        toast.SetPreview(thumbnail, Glyphs.Video);
        toast.SetText(string.IsNullOrEmpty(title) ? "File saved" : title, Path.GetFileName(path));
        // Windows has no app for a guide file until the Guide view opens it, so only offer to show it.
        bool guide = string.Equals(Path.GetExtension(path), Core.Guides.GuidePackage.Extension, StringComparison.OrdinalIgnoreCase);
        if (!guide)
        {
            toast.AddAction(Glyphs.OpenFile, "Open", () => Run("Opening the file", () =>
            {
                toast.Close();
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }));
        }
        toast.AddAction(Glyphs.FolderOpen, "Open folder", () => Run("Opening the folder", () => Paths.RevealInExplorer(path)));
        toast.AddAction(Glyphs.Copy, "Copy file", () => Run("Copying the file", () =>
        {
            ClipboardService.SetFiles(new[] { path });
            toast.SetDetail("Copied · paste it into a chat, mail or folder");
        }));
        toast.AddAction(Glyphs.Delete, "Delete", () => Run("Deleting the file", () =>
        {
            RecycleBin.Recycle(path);
            Log.Info("Moved a file from a toast to the Recycle Bin.");
            toast.Close();
        }));
        toast.AddAction(Glyphs.Close, "Close", toast.Close);
        toast.PreviewClicked += (_, _) => Run("Opening the file", () =>
        {
            toast.Close();
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        });
        toast.DragFile = () => File.Exists(path) ? path : null;
        return toast;
    }

    internal ToastWindow BuildMessage(string title, string message, ToastKind kind)
    {
        var toast = new ToastWindow { CloseAfter = Duration(kind == ToastKind.Error || kind == ToastKind.Warning ? 2 : 1) };
        toast.HidePreview();
        toast.SetStatus(kind);
        toast.SetText(title, message);
        toast.ShowCloseButton();
        return toast;
    }

    /// <summary>Places, shows and stacks a built toast on the monitor.</summary>
    internal void Present(ToastWindow toast, MonitorInfo monitor)
    {
        toast.Monitor = monitor;
        WindowUtil.MakeNoActivate(toast);
        if (!WindowUtil.ExcludeFromCapture(toast)) Log.Info("Toasts are hidden during captures instead of excluded.");
        toast.Closed += (_, _) =>
        {
            _open.Remove(toast);
            Arrange();
        };
        _open.Add(toast);
        while (_open.Count > MaxOpen)
        {
            var oldest = _open[0];
            _open.RemoveAt(0);
            oldest.Close();
        }
        Arrange();
        toast.Show();
        // Showing can move a window that crossed onto a monitor with another DPI; place it again.
        Arrange();
        toast.PlayEntrance();
        toast.RestartTimer();
    }

    /// <summary>Stacks the open toasts of each monitor from the bottom of its work area, newest lowest.</summary>
    private void Arrange()
    {
        foreach (var group in _open.GroupBy(t => t.Monitor?.Handle ?? IntPtr.Zero))
        {
            var monitor = group.First().Monitor ?? Monitors.UnderCursor();
            var work = monitor.WorkArea;
            double scale = monitor.Scale;
            int margin = WindowUtil.ToPhysical(MarginDip, scale);
            int gap = WindowUtil.ToPhysical(GapDip, scale);
            int bottom = work.Bottom - margin;
            foreach (var toast in group.Reverse())
            {
                var size = toast.MeasureCard();
                int w = (int)Math.Ceiling(size.Width * scale);
                int h = (int)Math.Ceiling(size.Height * scale);
                var bounds = new RectI(work.Right - margin - w, bottom - h, w, h);
                WindowUtil.SetBoundsPhysical(toast, bounds, topmost: true);
                bottom -= h + gap;
            }
        }
    }

    private TimeSpan Duration(int factor) => TimeSpan.FromSeconds(Math.Max(1, _services.Settings.Toast.DurationSeconds) * factor);

    private async void TrackSave(ToastWindow toast, CaptureResult capture, string size)
    {
        if (!_services.Settings.Capture.SaveToFile) return;
        try
        {
            string? path = await capture.WhenSaved;
            if (toast.IsVisible) toast.SetDetail(size + (path != null ? " · Saved" : " · Not saved"));
        }
        catch (Exception ex)
        {
            Log.Warn("Could not follow the capture's save.", ex);
        }
    }

    private void SaveAs(ToastWindow toast, CaptureResult capture)
    {
        var settings = _services.Settings.Capture;
        string name = capture.SavedPath != null
            ? Path.GetFileNameWithoutExtension(capture.SavedPath)
            : FileNameTemplate.Format(FileNameTemplate.DefaultScreenshotPattern, new FileNameContext { Time = capture.Timestamp });
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save screenshot as",
            Filter = "PNG image|*.png|JPG image|*.jpg",
            FilterIndex = settings.ImageFormat == Core.Settings.ImageFormat.Jpg ? 2 : 1,
            FileName = name,
            AddExtension = true,
            InitialDirectory = capture.SavedPath != null ? Path.GetDirectoryName(capture.SavedPath) : Paths.ResolveCaptureFolder(settings),
        };
        toast.Pause();
        try
        {
            if (dialog.ShowDialog() != true) return;
            ImageCodec.Save(capture.Image, dialog.FileName, settings.JpegQuality);
            Log.Info("Saved a copy of the capture with Save as.");
            toast.SetDetail("Saved as " + Path.GetFileName(dialog.FileName));
        }
        finally
        {
            toast.Resume();
        }
    }

    private void OpenFolder(CaptureResult capture)
    {
        if (capture.SavedPath != null) Paths.RevealInExplorer(capture.SavedPath);
        else Paths.RevealInExplorer(Paths.ResolveCaptureFolder(_services.Settings.Capture));
    }

    /// <summary>The saved file, or (still saving, or not saved at all) a PNG written to the temp folder now.</summary>
    internal static string FileForDrag(CaptureResult capture)
    {
        if (capture.SavedPath != null && File.Exists(capture.SavedPath)) return capture.SavedPath;
        var saved = capture.WhenSaved;
        if (saved.Status == TaskStatus.RanToCompletion && saved.Result != null && File.Exists(saved.Result)) return saved.Result;
        Directory.CreateDirectory(Paths.TempDir);
        string name = FileNameTemplate.Format(FileNameTemplate.DefaultScreenshotPattern, new FileNameContext { Time = capture.Timestamp });
        string path = FileNameTemplate.MakeUnique(Path.Combine(Paths.TempDir, name + ".png"), File.Exists);
        ImageCodec.SavePng(capture.Image, path);
        return path;
    }

    private void Run(string what, Action action) => _services.Guard(what, action);

    private void OnUi(Action action)
    {
        if (_services.Dispatcher.CheckAccess()) _services.Guard("Showing a notification", action);
        else _services.RunOnUi(action);
    }
}
