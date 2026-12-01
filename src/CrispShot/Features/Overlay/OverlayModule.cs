using System;
using System.Collections.Generic;
using CrispShot.Shell;

namespace CrispShot.Features.Overlay;

// WP2 replaces this stub: set services.RegionSelector to the capture overlay.
// Until then the shell's fallback stays in place (see Shell/Fallbacks.cs).
public sealed class OverlayModule : IFeatureModule
{
    public string Name => "Overlay";

    public void Initialize(AppServices services)
    {
    }

    public IEnumerable<AppAction> Actions => Array.Empty<AppAction>();

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();
}
