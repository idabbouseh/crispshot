using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Imaging;
using CrispShot.Core.Naming;
using CrispShot.Platform;

namespace CrispShot.Shell;

/// <summary>Fallback region selector until the overlay exists: the monitor under the cursor.</summary>
internal sealed class MonitorRegionSelector : IRegionSelector
{
    private readonly AppServices _services;

    public MonitorRegionSelector(AppServices services) => _services = services;

    public SelectionResult? Select(SelectionRequest request)
    {
        var monitor = Monitors.UnderCursor();
        var frozen = ScreenCapturer.Capture(monitor.Bounds, _services.Settings.Capture.IncludeCursor);
        return new SelectionResult(monitor.Bounds, request.Mode, frozen, monitor.Bounds, null);
    }
}

/// <summary>Fallback toasts until the toast window exists: tray balloons.</summary>
internal sealed class TrayToastService : IToastService
{
    private readonly AppServices _services;

    public TrayToastService(AppServices services) => _services = services;

    public void ShowCapture(CaptureResult capture)
    {
        var settings = _services.Settings.Capture;
        string title = settings.CopyToClipboard ? "Screenshot copied" : "Screenshot taken";
        string size = capture.Image.Width + " \u00D7 " + capture.Image.Height;
        string text = settings.SaveToFile ? size + ". Click to show the file." : size + ".";
        _services.Tray.ShowBalloon(title, text, ToastKind.Success, () =>
        {
            if (capture.SavedPath != null) Paths.RevealInExplorer(capture.SavedPath);
        });
    }

    public void ShowFile(string path, PixelBuffer? thumbnail, string title) =>
        _services.Tray.ShowBalloon(title, Path.GetFileName(path) + ". Click to show the file.", ToastKind.Success,
            () => Paths.RevealInExplorer(path));

    public void ShowMessage(string title, string message, ToastKind kind = ToastKind.Info) =>
        _services.Tray.ShowBalloon(title, message, kind, null);
}

/// <summary>Without the main window feature, a start without arguments says where the app is.</summary>
internal sealed class TrayOnlyMainWindow : IMainWindowService
{
    private readonly AppServices _services;

    public TrayOnlyMainWindow(AppServices services) => _services = services;

    public void Show() => _services.Toasts.ShowMessage(AppInfo.Name + " is running",
        "Find it in the notification area of the taskbar.", ToastKind.Info);

    public void ShowRecording(string path, PixelBuffer? firstFrame) => _services.Toasts.ShowFile(path, firstFrame, "Recording saved");

    public Task HideAsync() => Task.FromResult(true);
}

/// <summary>Fallback editor, pin and settings until those features exist.</summary>
internal sealed class UnavailableFeatures : IEditorService, IPinService, ISettingsUi
{
    private readonly AppServices _services;

    public UnavailableFeatures(AppServices services) => _services = services;

    public void Open(CaptureResult capture) => NotAvailable("The editor");

    public void OpenFile(string path) => NotAvailable("The editor");

    public void Pin(PixelBuffer image, PointI? at = null) => NotAvailable("Pinning");

    public void Show(string? page = null) => NotAvailable("The settings window");

    public void ShowWelcome()
    {
        string hotkey = _services.GetHotkey(ActionIds.CaptureRegion)?.ToDisplayString() ?? "the tray icon";
        _services.Tray.ShowBalloon(AppInfo.Name + " is running",
            "Press " + hotkey + " to capture a region. Right-click the tray icon for more.", ToastKind.Info, null);
    }

    private void NotAvailable(string what) =>
        _services.Toasts.ShowMessage("Not available yet", what + " is not available in this build yet.", ToastKind.Info);
}

/// <summary>
/// Until the Guide view exists: a finished guide is saved as a .crispguide file in the Guides
/// folder of the captures folder, and a toast with the step count offers to show the file.
/// </summary>
internal sealed class SavingGuideWorkspace : IGuideWorkspace
{
    public const string FolderName = "Guides";

    private readonly AppServices _services;

    public SavingGuideWorkspace(AppServices services) => _services = services;

    /// <summary>The folder guides are saved in.</summary>
    public string Folder => Path.Combine(Paths.ResolveCaptureFolder(_services.Settings.Capture), FolderName);

    public void Open(Guide guide, IStepContent content) => _ = SaveAsync(guide, content);

    /// <summary>Saves the guide and returns its path (null when there was nothing to save or saving failed).</summary>
    public async Task<string?> SaveAsync(Guide guide, IStepContent content)
    {
        if (guide.Steps.Count == 0)
        {
            _services.Toasts.ShowMessage("Guide not saved", "No steps were captured.", ToastKind.Info);
            return null;
        }
        try
        {
            string folder = Folder;
            string name = FileNameTemplate.Sanitize(guide.Title.Length > 0 ? guide.Title : "Guide " + guide.Created.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture));
            string path = FileNameTemplate.MakeUnique(Path.Combine(folder, name + GuidePackage.Extension), File.Exists);
            await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                string temp = path + ".tmp";
                using (var stream = File.Create(temp)) GuidePackage.Save(stream, guide, content);
                File.Move(temp, path);
            });
            int steps = guide.Steps.Count(s => !s.IsNote);
            Log.Info("Saved a guide with " + steps + " step(s) to " + path + ".");
            PixelBuffer? thumbnail = null;
            var first = guide.Steps.FirstOrDefault(s => !s.IsNote);
            if (first != null && content.GetPng(first.Id) is { } png)
            {
                using var ms = new MemoryStream(png);
                thumbnail = ImageCodec.Load(ms);
            }
            _services.Toasts.ShowFile(path, thumbnail, "Guide saved · " + steps + (steps == 1 ? " step" : " steps"));
            return path;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is GuidePackageException)
        {
            Log.Error("Saving the guide failed.", ex);
            _services.Toasts.ShowMessage("Could not save the guide", ex.Message, ToastKind.Error);
            return null;
        }
    }
}
