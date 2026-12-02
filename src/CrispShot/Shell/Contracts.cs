using System.Collections.Generic;
using System.Threading.Tasks;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Imaging;

namespace CrispShot.Shell;

/// <summary>Lets the user pick a screen region. Modal; null means cancelled.</summary>
public interface IRegionSelector
{
    SelectionResult? Select(SelectionRequest request);
}

/// <summary>Handles a finished selection for one non-capture mode (Ocr, Record, Scroll).</summary>
public interface ISelectionHandler
{
    SelectionMode Mode { get; }
    void Handle(SelectionResult selection);
}

/// <summary>A feature package. Listed once in <see cref="FeatureCatalog"/>.</summary>
public interface IFeatureModule
{
    string Name { get; }

    /// <summary>Called once at startup on the UI thread, in catalog order, before hotkeys and
    /// the tray are set up. Replace fallback services here.</summary>
    void Initialize(AppServices services);

    /// <summary>Extra actions. An action whose id matches a built-in one replaces it.</summary>
    IEnumerable<AppAction> Actions { get; }

    IEnumerable<ISelectionHandler> SelectionHandlers { get; }
}

public interface IToastService
{
    void ShowCapture(CaptureResult capture);
    void ShowFile(string path, PixelBuffer? thumbnail, string title);
    void ShowMessage(string title, string message, ToastKind kind = ToastKind.Info);
}

/// <summary>Loads an image into the main window's editor and brings the window to the front
/// (there is no separate editor window since 0.3).</summary>
public interface IEditorService
{
    void Open(CaptureResult capture);
    void OpenFile(string path);
}

public interface IPinService
{
    void Pin(PixelBuffer image, PointI? at = null);
}

public interface IMainWindowService
{
    /// <summary>Shows and activates the main window, creating it when needed.</summary>
    void Show();

    /// <summary>Shows a finished recording in the main window (its first frame when known).</summary>
    void ShowRecording(string path, PixelBuffer? firstFrame);

    /// <summary>Hides the main window (when it is open) and completes once it is off the screen,
    /// so a flow that starts next does not capture it.</summary>
    Task HideAsync();
}

/// <summary>Receives a finished guide recording. The fallback saves it as a .crispguide file in
/// the Guides folder; the Guide view replaces it and opens the guide for editing.</summary>
public interface IGuideWorkspace
{
    /// <summary>Called on the UI thread when a recording session finishes. <paramref name="content"/>
    /// holds every step's PNG and annotations, keyed by step id.</summary>
    void Open(Guide guide, IStepContent content);
}

public interface ISettingsUi
{
    /// <summary>Opens (or activates) the settings window, optionally on a page named after a
    /// settings section ("General", "Capture", "Hotkeys", ...) or "About".</summary>
    void Show(string? page = null);

    /// <summary>First-run welcome near the tray. The shell sets General.FirstRunDone afterwards.</summary>
    void ShowWelcome();
}
