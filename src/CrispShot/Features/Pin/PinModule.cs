using System.Collections.Generic;
using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Pin;

/// <summary>Opens pin windows (PLAN 5.4).</summary>
internal sealed class PinService : IPinService
{
    private readonly AppServices _services;
    private readonly List<PinWindow> _open = new List<PinWindow>();

    public PinService(AppServices services) => _services = services;

    internal IReadOnlyList<PinWindow> Open => _open;

    public void Pin(PixelBuffer image, PointI? at = null) => PinWindow(image, at);

    internal PinWindow PinWindow(PixelBuffer image, PointI? at)
    {
        var window = new PinWindow(_services, image);
        window.Closed += (_, _) => _open.Remove(window);
        _open.Add(window);
        window.ShowAt(at);
        Log.Info("Pinned an image " + image.Width + "x" + image.Height + "; " + _open.Count + " open.");
        return window;
    }

    internal void CloseAll()
    {
        foreach (var w in _open.ToList()) w.Close();
    }
}

/// <summary>The pin feature: replaces the fallback pin service and owns "Pin clipboard image".</summary>
public sealed class PinModule : IFeatureModule
{
    private AppServices _services = null!;

    public string Name => "Pin";

    public void Initialize(AppServices services)
    {
        _services = services;
        services.Pins = new PinService(services);
    }

    public IEnumerable<AppAction> Actions => new[]
    {
        new AppAction(ActionIds.PinClipboard, "Pin clipboard image", Glyphs.Pin, ActionGroups.Tools, 20, PinClipboard),
    };

    public IEnumerable<ISelectionHandler> SelectionHandlers => new ISelectionHandler[0];

    private void PinClipboard()
    {
        var image = ClipboardService.GetImage();
        if (image == null)
        {
            _services.Toasts.ShowMessage("No image on the clipboard", "Copy an image first, then try again.", ToastKind.Info);
            return;
        }
        _services.Pins.Pin(image);
    }
}
