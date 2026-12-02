using System;
using System.Windows.Controls;
using CrispShot.Core.Imaging;
using CrispShot.Core.Workspace;
using CrispShot.Shell;

namespace CrispShot.Features.Editor;

/// <summary>
/// One editable image: its base image, annotation document, undo history and canvas, kept in
/// memory only (never written to disk unflattened). The editor view shows one session at a time;
/// switching sessions keeps every other session's annotations editable.
/// </summary>
internal sealed class EditorSession : IDisposable
{
    public EditorSession(PixelBuffer image, AppServices? services, string? filePath = null, Core.Annotations.AnnotationDocument? annotations = null)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));
        FilePath = filePath;
        Surface = new AnnotationCanvas();
        Overlay = new Canvas { ClipToBounds = true };
        Host = new Grid();
        Host.Children.Add(Surface);
        Host.Children.Add(Overlay);
        Controller = new EditorController(image, Surface, Overlay, services, annotations);
        Controller.Document.Changed += (_, _) =>
        {
            ChangedSinceWrite = true;
            ChangedSinceThumbnail = true;
            Revision++;
        };
        Bytes = SessionBudget.EstimateBytes(image.Width, image.Height);
    }

    /// <summary>The canvas and its text-box overlay, placed in the view's canvas area.</summary>
    public Grid Host { get; }
    public AnnotationCanvas Surface { get; }
    public Canvas Overlay { get; }
    public EditorController Controller { get; }

    /// <summary>The file this image is shown from and written back to (null: not saved, for
    /// example a pasted image or a capture with saving turned off).</summary>
    public string? FilePath { get; set; }

    /// <summary>The annotations or crop changed since the file was last written.</summary>
    public bool ChangedSinceWrite { get; set; }

    /// <summary>The annotations or crop changed since the thumbnail was last made (an image
    /// opened from outside the captures folder keeps unsaved markup without writing its file).</summary>
    public bool ChangedSinceThumbnail { get; set; }

    /// <summary>Counts every change of the annotations or crop.</summary>
    public long Revision { get; private set; }

    /// <summary>Memory this session holds, for the workspace budget.</summary>
    public long Bytes { get; }

    public bool IsDisposed { get; private set; }

    /// <summary>The flattened image (crop and annotations), exactly as shown.</summary>
    public PixelBuffer Export() => Controller.Export();

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        Controller.Release();
        Host.Children.Clear();
    }
}
