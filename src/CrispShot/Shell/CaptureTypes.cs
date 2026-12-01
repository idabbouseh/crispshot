using System;
using System.Threading.Tasks;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Platform;

namespace CrispShot.Shell;

public enum CaptureKind { Region, Window, FullScreen, Scrolling }

/// <summary>A finished capture travelling through the after-capture pipeline (PLAN 5.3).</summary>
public sealed class CaptureResult
{
    private readonly TaskCompletionSource<string?> _saved =
        new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _savedPath;

    public CaptureResult(PixelBuffer image, CaptureKind kind, RectI sourceRect)
    {
        Image = image ?? throw new ArgumentNullException(nameof(image));
        Kind = kind;
        SourceRect = sourceRect;
    }

    public PixelBuffer Image { get; }
    public CaptureKind Kind { get; }
    /// <summary>Where the image came from on screen, in physical pixels (used to place the toast
    /// and the editor on the same monitor). Empty for images that did not come from the screen.</summary>
    public RectI SourceRect { get; }
    /// <summary>Only for the {title} file name token. Never log it.</summary>
    public string? WindowTitle { get; set; }
    public string? ProcessName { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;

    /// <summary>The saved file, once the background save finished (null until then or when not saved).</summary>
    public string? SavedPath
    {
        get => _savedPath;
        set
        {
            _savedPath = value;
            if (value != null) _saved.TrySetResult(value);
        }
    }

    /// <summary>Completes on the UI thread with the saved path, or null when the capture is not
    /// saved or saving failed.</summary>
    public Task<string?> WhenSaved => _saved.Task;

    internal void MarkNotSaved() => _saved.TrySetResult(null);

    public MonitorInfo Monitor => SourceRect.IsEmpty ? Monitors.UnderCursor() : Monitors.FromRect(SourceRect);
}

public enum SelectionMode { Capture, CaptureAndEdit, Ocr, Record, Scroll }

public sealed class SelectionRequest
{
    public SelectionRequest()
    {
    }

    public SelectionRequest(SelectionMode mode) => Mode = mode;

    public SelectionMode Mode { get; set; }
    /// <summary>Quick capture: a plain capture that never opens the main window (clipboard and
    /// file, plus the preview when it is turned on).</summary>
    public bool Quick { get; set; }
    /// <summary>Whether the overlay offers the mode keys (E, T, R, S, Tab).</summary>
    public bool AllowModeSwitch { get; set; } = true;
}

/// <summary>What the region selector returns. <see cref="Rect"/> and <see cref="FrozenBounds"/>
/// are in screen physical pixels; <see cref="FrozenScreen"/> covers <see cref="FrozenBounds"/>.</summary>
public sealed class SelectionResult
{
    public SelectionResult(RectI rect, SelectionMode mode, PixelBuffer frozenScreen, RectI frozenBounds, WindowInfo? window)
    {
        Rect = rect;
        Mode = mode;
        FrozenScreen = frozenScreen ?? throw new ArgumentNullException(nameof(frozenScreen));
        FrozenBounds = frozenBounds;
        Window = window;
    }

    public RectI Rect { get; }
    public SelectionMode Mode { get; }
    public PixelBuffer FrozenScreen { get; }
    public RectI FrozenBounds { get; }
    /// <summary>The window that was clicked, when the selection is exactly a window.</summary>
    public WindowInfo? Window { get; }

    /// <summary>The selected pixels from the frozen screen.</summary>
    public PixelBuffer CropImage() => FrozenScreen.Crop(Rect.Offset(-FrozenBounds.X, -FrozenBounds.Y));
}

public enum ToastKind { Info, Success, Warning, Error }
