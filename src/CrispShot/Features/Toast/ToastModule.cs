using System;
using System.Collections.Generic;
using CrispShot.Shell;

namespace CrispShot.Features.Toast;

// WP2 replaces this stub: set services.Toasts to the toast window service.
// Until then the shell's fallback stays in place (see Shell/Fallbacks.cs).
public sealed class ToastModule : IFeatureModule
{
    public string Name => "Toast";

    public void Initialize(AppServices services)
    {
    }

    public IEnumerable<AppAction> Actions => Array.Empty<AppAction>();

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();
}
