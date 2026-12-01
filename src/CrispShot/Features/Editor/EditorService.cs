using System;
using System.Collections.Generic;
using System.IO;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Editor;

/// <summary>Opens editor windows. Several can be open; each owns its own state.</summary>
internal sealed class EditorService : IEditorService
{
    // Title bar (48), properties strip (47 measured) and status line (36 measured), with slack,
    // plus the canvas margins.
    private const double ChromeWidthDip = 24;
    private const double ChromeHeightDip = 48 + 48 + 40 + 24;
    private const double MinWidthDip = 720;
    private const double MinHeightDip = 480;

    private readonly AppServices _services;
    private readonly List<EditorWindow> _open = new List<EditorWindow>();

    public EditorService(AppServices services) => _services = services;

    public IReadOnlyList<EditorWindow> OpenWindows => _open;

    public void Open(CaptureResult capture)
    {
        if (capture == null) throw new ArgumentNullException(nameof(capture));
        Show(capture.Image, capture.Monitor, capture.SavedPath, capture);
    }

    public void OpenFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("No file given.", nameof(path));
        PixelBuffer image;
        try
        {
            image = ImageCodec.Load(path);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException ||
                                   ex is FileFormatException || ex is InvalidDataException || ex is ArgumentException)
        {
            Log.Warn("The editor could not open an image file.", ex);
            _services.Toasts.ShowMessage("Could not open the image", "The file is missing, locked or not an image " + AppInfo.Name + " can read.", ToastKind.Error);
            return;
        }
        Show(image, Monitors.UnderCursor(), Path.GetFullPath(path), null);
    }

    /// <summary>Creates, places and shows an editor window.</summary>
    internal EditorWindow Show(PixelBuffer image, MonitorInfo monitor, string? filePath, CaptureResult? capture)
    {
        var window = new EditorWindow(image, _services, filePath, capture);
        var bounds = ComputeBounds(image.Size, monitor, _open.Count);
        // Place in physical pixels before showing, so it opens on the capture's monitor at that
        // monitor's scale (SetBoundsPhysical handles the DPI change on the way).
        WindowUtil.SetBoundsPhysical(window, bounds);
        _open.Add(window);
        window.Closed += (_, _) => _open.Remove(window);
        window.Show();
        WindowUtil.SetBoundsPhysical(window, bounds);
        window.Activate();
        Log.Info("Editor opened for an image of " + image.Width + "x" + image.Height + ".");
        return window;
    }

    /// <summary>
    /// The window rectangle in physical pixels: big enough to show the image at 100% plus the
    /// chrome, at least 720 x 480 and at most 90% of the work area, centred (cascaded a little
    /// when other editors are open).
    /// </summary>
    internal static RectI ComputeBounds(SizeI image, MonitorInfo monitor, int alreadyOpen)
    {
        double s = monitor.Scale <= 0 ? 1 : monitor.Scale;
        var work = monitor.WorkArea;
        int maxW = Math.Max(1, (int)(work.Width * 0.9)), maxH = Math.Max(1, (int)(work.Height * 0.9));
        int minW = Math.Min(maxW, (int)Math.Round(MinWidthDip * s)), minH = Math.Min(maxH, (int)Math.Round(MinHeightDip * s));
        int w = Clamp(image.Width + (int)Math.Ceiling(ChromeWidthDip * s), minW, maxW);
        int h = Clamp(image.Height + (int)Math.Ceiling(ChromeHeightDip * s), minH, maxH);
        int cascade = (int)Math.Round(32 * s) * (alreadyOpen % 5);
        int x = work.X + (work.Width - w) / 2 + cascade;
        int y = work.Y + (work.Height - h) / 2 + cascade;
        x = Math.Min(x, work.Right - w);
        y = Math.Min(y, work.Bottom - h);
        return new RectI(Math.Max(work.X, x), Math.Max(work.Y, y), w, h);
    }

    private static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
}
