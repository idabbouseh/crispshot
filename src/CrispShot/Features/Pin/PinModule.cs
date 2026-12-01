using System;
using System.Collections.Generic;
using CrispShot.Shell;

namespace CrispShot.Features.Pin;

// WP2 replaces this stub: set services.Pins to the pin window service.
// Until then the shell's fallback stays in place (see Shell/Fallbacks.cs).
public sealed class PinModule : IFeatureModule
{
    public string Name => "Pin";

    public void Initialize(AppServices services)
    {
    }

    public IEnumerable<AppAction> Actions => Array.Empty<AppAction>();

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();
}
