using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Naming;
using CrispShot.Core.Settings;
using CrispShot.Platform;

namespace CrispShot.Shell;

/// <summary>
/// Starts captures and runs the after-capture pipeline (PLAN 5.3): clipboard first (fast), then
/// the file save on a background thread, then either the main window with the capture loaded or
/// the preview toast, as "After a capture" says.
/// Only one capture flow runs at a time; features hold <see cref="EnterBusy"/> for their own
/// flows (recording, scrolling) so hotkeys cannot start a second one.
/// </summary>
public sealed class CaptureCoordinator
{
    private readonly AppServices _services;
    private readonly Dictionary<SelectionMode, ISelectionHandler> _handlers = new Dictionary<SelectionMode, ISelectionHandler>();
    private readonly HashSet<string> _pendingSaves = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _busyReasons = new List<string>();

    internal CaptureCoordinator(AppServices services) => _services = services;

    /// <summary>Raised on the UI thread after <see cref="Complete"/> ran its synchronous steps.</summary>
    public event EventHandler<CaptureResult>? Completed;

    public bool IsBusy => _busyReasons.Count > 0;

    /// <summary>While a guide is being recorded, finished captures are offered here first. When
    /// it returns true the capture became a guide step: no clipboard, file, window or preview.</summary>
    public Func<CaptureResult, bool>? StepSink { get; set; }

    /// <summary>What holds the coordinator, for logs (null when idle).</summary>
    public string? BusyReason => _busyReasons.Count > 0 ? _busyReasons[_busyReasons.Count - 1] : null;

    /// <summary>Capture and CaptureAndEdit always; other modes when a feature registered a handler.</summary>
    public IReadOnlyCollection<SelectionMode> AvailableModes =>
        new[] { SelectionMode.Capture, SelectionMode.CaptureAndEdit }.Concat(_handlers.Keys).Distinct().ToList();

    /// <summary>Marks the coordinator busy until the token is disposed. Tokens nest.</summary>
    public IDisposable EnterBusy(string reason)
    {
        _busyReasons.Add(reason);
        return new BusyToken(this, reason);
    }

    public ISelectionHandler? GetHandler(SelectionMode mode) => _handlers.TryGetValue(mode, out var h) ? h : null;

    internal void SetHandlers(IEnumerable<ISelectionHandler> handlers)
    {
        _handlers.Clear();
        foreach (var h in handlers)
        {
            if (h.Mode == SelectionMode.Capture || h.Mode == SelectionMode.CaptureAndEdit)
            {
                Log.Warn("Ignoring a selection handler for built-in mode " + h.Mode + ".");
                continue;
            }
            _handlers[h.Mode] = h;
        }
    }

    public void StartSelection(SelectionMode mode) => StartSelection(new SelectionRequest(mode));

    /// <summary>Freezes the screen and lets the user select (after the configured delay), then
    /// routes the result: Capture and CaptureAndEdit go to <see cref="Complete"/>, other modes to
    /// their handler.</summary>
    public void StartSelection(SelectionRequest request)
    {
        if (!AvailableModes.Contains(request.Mode))
        {
            ShowNotAvailable(request.Mode);
            return;
        }
        RunCaptureFlow("Region capture", () =>
        {
            SelectionResult? selection;
            var sw = Stopwatch.StartNew();
            using (CaptureExclusion.HideFallbackWindows())
                selection = _services.RegionSelector.Select(request);
            if (selection == null)
            {
                Log.Info("Selection cancelled after " + sw.ElapsedMilliseconds + " ms.");
                return;
            }
            Route(selection, request.Quick);
        });
    }

    /// <summary>Captures the foreground window (or, when the app itself is in front, the topmost
    /// window of another app).</summary>
    public void CaptureActiveWindow()
    {
        RunCaptureFlow("Window capture", () =>
        {
            var window = WindowFinder.Foreground() ?? WindowFinder.TopLevelWindows().FirstOrDefault(w => !w.IsTaskbar);
            if (window == null)
            {
                Log.Info("No window to capture; capturing the screen under the cursor instead.");
                CaptureMonitorNow();
                return;
            }
            var rect = window.Bounds.Intersect(Monitors.VirtualScreen);
            if (rect.IsEmpty) throw new InvalidOperationException("The window is outside the visible screen.");
            var image = CaptureScreen(rect);
            Complete(new CaptureResult(image, CaptureKind.Window, rect) { WindowTitle = window.Title, ProcessName = window.ProcessName });
        });
    }

    /// <summary>Captures the monitor under the cursor.</summary>
    public void CaptureFullScreen() => RunCaptureFlow("Full screen capture", CaptureMonitorNow);

    /// <summary>Screen capture that honours IncludeCursor and hides fallback-registered transient windows.</summary>
    public PixelBuffer CaptureScreen(RectI rect) => CaptureScreen(rect, _services.Settings.Capture.IncludeCursor);

    /// <summary>Same, with the cursor forced on or off regardless of the setting (scrolling capture
    /// needs it off: the parked cursor would be stitched into every frame).</summary>
    public PixelBuffer CaptureScreen(RectI rect, bool includeCursor)
    {
        using (CaptureExclusion.HideFallbackWindows())
            return ScreenCapturer.Capture(rect, includeCursor);
    }

    /// <summary>Whether a capture opens in the main window: always with <paramref name="openEditor"/>
    /// (the overlay's edit mode), never for a quick capture, else when "After a capture" says so.</summary>
    public static bool OpensWindow(CaptureSettings settings, bool openEditor, bool quick) =>
        !quick && (openEditor || settings.AfterCapture == AfterCapture.OpenInApp);

    /// <summary>
    /// The after-capture pipeline. Each step follows its setting: copy, save, then the main window
    /// with the capture loaded (<see cref="OpensWindow"/>) or, when it does not open, the preview.
    /// </summary>
    public void Complete(CaptureResult result, bool openEditor = false, bool quick = false)
    {
        if (result == null) throw new ArgumentNullException(nameof(result));
        if (StepSink is { } sink && sink(result))
        {
            Log.Info("Capture " + result.Kind + " " + result.Image.Width + "x" + result.Image.Height + " became a guide step.");
            result.MarkNotSaved();
            return;
        }
        var settings = _services.Settings.Capture;
        bool open = OpensWindow(settings, openEditor, quick);
        Log.Info("Capture " + result.Kind + " " + result.Image.Width + "x" + result.Image.Height + (quick ? " (quick)" : open ? " (open)" : "") + ".");

        if (settings.CopyToClipboard)
            _services.Guard("Copying to the clipboard", () => ClipboardService.SetImage(result.Image));

        if (settings.SaveToFile) StartSave(result, settings);
        else result.MarkNotSaved();

        if (open)
            _services.Guard("Opening the capture", () => _services.Editor.Open(result));
        else if (settings.ShowToast)
            _services.Guard("Showing the preview", () => _services.Toasts.ShowCapture(result));

        Completed?.Invoke(this, result);
    }

    private void CaptureMonitorNow()
    {
        var monitor = Monitors.UnderCursor();
        var image = CaptureScreen(monitor.Bounds);
        Complete(new CaptureResult(image, CaptureKind.FullScreen, monitor.Bounds));
    }

    private void Route(SelectionResult selection, bool quick)
    {
        switch (selection.Mode)
        {
            case SelectionMode.Capture:
            case SelectionMode.CaptureAndEdit:
            {
                var window = selection.Window;
                bool isWindow = window != null && selection.Rect == window.Bounds.Intersect(selection.FrozenBounds);
                var result = new CaptureResult(selection.CropImage(), isWindow ? CaptureKind.Window : CaptureKind.Region, selection.Rect)
                {
                    WindowTitle = window?.Title,
                    ProcessName = window?.ProcessName,
                };
                bool edit = selection.Mode == SelectionMode.CaptureAndEdit;
                Complete(result, openEditor: edit, quick: quick && !edit);
                break;
            }
            default:
                var handler = GetHandler(selection.Mode);
                if (handler == null) ShowNotAvailable(selection.Mode);
                else handler.Handle(selection);
                break;
        }
    }

    // Holds the busy flag across the optional delay so a second hotkey press is ignored.
    private async void RunCaptureFlow(string what, Action flow)
    {
        if (IsBusy)
        {
            Log.Info(what + " ignored: busy with " + BusyReason + ".");
            return;
        }
        using (EnterBusy(what))
        {
            try
            {
                int delay = _services.Settings.Capture.DelaySeconds;
                if (delay > 0) await Task.Delay(TimeSpan.FromSeconds(delay));
                flow();
            }
            catch (Exception ex)
            {
                ErrorGuard.Report(what, ex);
            }
        }
    }

    private async void StartSave(CaptureResult result, CaptureSettings settings)
    {
        string? path = null;
        try
        {
            var context = new FileNameContext
            {
                Time = result.Timestamp,
                Title = result.WindowTitle,
                Process = result.ProcessName,
                Width = result.Image.Width,
                Height = result.Image.Height,
            };
            path = Paths.ResolveSavePath(settings, context, Paths.ImageExtension(settings), null, _pendingSaves.Contains);
            _pendingSaves.Add(path);
            string target = path;
            int quality = settings.JpegQuality;
            var image = result.Image;
            var sw = Stopwatch.StartNew();
            await Task.Run(() => ImageCodec.Save(image, target, quality));
            Log.Info("Saved capture to " + target + " in " + sw.ElapsedMilliseconds + " ms.");
            result.SavedPath = target;
        }
        catch (Exception ex)
        {
            result.MarkNotSaved();
            Log.Error("Saving the capture failed" + (path != null ? " (" + path + ")" : "") + ".", ex);
            _services.Toasts.ShowMessage("Could not save the screenshot", ex.Message, ToastKind.Error);
        }
        finally
        {
            if (path != null) _pendingSaves.Remove(path);
        }
    }

    private void ShowNotAvailable(SelectionMode mode)
    {
        string name = mode switch
        {
            SelectionMode.Ocr => "Text grab",
            SelectionMode.Record => "Screen recording",
            SelectionMode.Scroll => "Scrolling capture",
            _ => mode.ToString(),
        };
        _services.Toasts.ShowMessage(name + " is not available", name + " is not available in this build yet.", ToastKind.Warning);
    }

    private sealed class BusyToken : IDisposable
    {
        private CaptureCoordinator? _owner;
        private readonly string _reason;

        public BusyToken(CaptureCoordinator owner, string reason)
        {
            _owner = owner;
            _reason = reason;
        }

        public void Dispose()
        {
            _owner?._busyReasons.Remove(_reason);
            _owner = null;
        }
    }
}
