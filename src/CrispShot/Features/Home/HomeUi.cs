using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Workspace;
using CrispShot.Features.Guides;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Home;

/// <summary>
/// Owns the main window and the workspace of captures. Every image the app opens (a capture, an
/// opened or dropped file, the clipboard, the preview's Edit) loads here and brings the window to
/// the front. Closing the window leaves the app in the tray (the first time, a message says so)
/// and keeps the captures; the next Show builds a fresh window around them.
/// </summary>
internal sealed class HomeUi : IMainWindowService, IEditorService, IDisposable
{
    private readonly AppServices _services;

    public HomeUi(AppServices services)
    {
        _services = services;
        Workspace = new Workspace(services);
        // Opening or switching to an image shows it instead of the guide (the guide stays open).
        Workspace.Changed += (_, _) =>
        {
            if (ReferenceEquals(Workspace.Current, _lastCurrent)) return;
            _lastCurrent = Workspace.Current;
            if (Workspace.Current != null) Guides?.Hide();
        };
    }

    private WorkspaceItem? _lastCurrent;

    /// <summary>The open guide's host (the Guide module installs it).</summary>
    public GuideHost? Guides => _services.GuideWorkspace as GuideHost;

    public Workspace Workspace { get; }

    /// <summary>The main window while it exists (it may be hidden after a capture button).</summary>
    public HomeWindow? Window { get; private set; }

    public void Show()
    {
        if (Window == null)
        {
            var window = new HomeWindow(_services, Workspace);
            window.Closed += (_, _) => OnClosed(window);
            Place(window);
            Window = window;
            Log.Info("Main window opened.");
        }
        Window.BringToFront();
    }

    public void Open(CaptureResult capture)
    {
        if (capture == null) throw new ArgumentNullException(nameof(capture));
        Workspace.AddCapture(capture);
        Log.Info("Opened an image of " + capture.Image.Width + "x" + capture.Image.Height + " in the main window.");
        Show();
    }

    public void OpenFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("No file given.", nameof(path));
        string full = Path.GetFullPath(path);
        if (string.Equals(Path.GetExtension(full), Core.Guides.GuidePackage.Extension, StringComparison.OrdinalIgnoreCase) && Guides is { } guides)
        {
            _ = guides.OpenFileAsync(full);
            return;
        }
        var existing = Workspace.Find(full);
        if (existing != null && !existing.IsRecording)
        {
            Workspace.Select(existing);
            Show();
            return;
        }
        PixelBuffer image;
        try
        {
            image = ImageCodec.Load(full);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException ||
                                   ex is FileFormatException || ex is InvalidDataException || ex is ArgumentException)
        {
            Log.Warn("Could not open an image file (" + ex.GetType().Name + ").");
            _services.Toasts.ShowMessage("Could not open the image", "The file is missing, locked or not an image " + AppInfo.Name + " can read.", ToastKind.Error);
            return;
        }
        Workspace.AddImage(image, full, ownsFile: Workspace.IsCaptureFile(full));
        Show();
    }

    public Task HideAsync()
    {
        var window = Window;
        return window != null && window.IsVisible ? window.HideCompletelyAsync() : Task.FromResult(true);
    }

    public void ShowRecording(string path, PixelBuffer? firstFrame)
    {
        Workspace.AddRecording(path, firstFrame);
        Show();
    }

    /// <summary>Exit: write every marked-up image to its file and remember the window's place.</summary>
    public void Dispose()
    {
        SaveBounds(Window);
        ErrorGuard.Run("Saving your changes", Workspace.FlushAll);
    }

    /// <summary>Opens the window where it was last time, or centred on the primary monitor when
    /// that place is no longer on a screen.</summary>
    private void Place(HomeWindow window)
    {
        var general = _services.Settings.General;
        var monitors = Monitors.All();
        var primary = Monitors.Primary;
        double s = primary.Scale <= 0 ? 1 : primary.Scale;
        var bounds = WindowPlacement.Restore(WindowPlacement.Parse(general.MainWindowBounds),
            monitors.Select(m => m.WorkArea).ToList(), primary.WorkArea,
            new SizeI((int)Math.Round(HomeWindow.DefaultWidth * s), (int)Math.Round(HomeWindow.DefaultHeight * s)),
            new SizeI((int)Math.Round(HomeWindow.MinimumWidth * s), (int)Math.Round(HomeWindow.MinimumHeight * s)));
        // Place in physical pixels before and after showing, so it opens on its monitor at that
        // monitor's scale (SetBoundsPhysical handles the DPI change on the way).
        WindowUtil.SetBoundsPhysical(window, bounds);
        window.Show();
        WindowUtil.SetBoundsPhysical(window, bounds);
        if (general.MainWindowMaximized) window.WindowState = WindowState.Maximized;
    }

    private void SaveBounds(HomeWindow? window)
    {
        if (window == null) return;
        window.RememberBounds();
        string bounds = window.NormalBounds is RectI r ? WindowPlacement.Format(r) : _services.Settings.General.MainWindowBounds;
        bool maximized = window.WindowState == WindowState.Maximized;
        var general = _services.Settings.General;
        if (bounds == general.MainWindowBounds && maximized == general.MainWindowMaximized) return;
        _services.Store.Update(s =>
        {
            s.General.MainWindowBounds = bounds;
            s.General.MainWindowMaximized = maximized;
        });
    }

    private void OnClosed(HomeWindow window)
    {
        SaveBounds(window);
        if (Window == window) Window = null;
        Log.Info("Main window closed.");
        var app = Application.Current;
        if (app == null || app.Dispatcher.HasShutdownStarted) return;
        var general = _services.Settings.General;
        if (general.CloseToTrayHintShown) return;
        _services.Store.Update(s => s.General.CloseToTrayHintShown = true);
        _services.Toasts.ShowMessage(AppInfo.Name + " is still running",
            "It stays in the notification area of the taskbar, ready for your shortcuts. Exit it from the tray icon's menu.");
    }
}
