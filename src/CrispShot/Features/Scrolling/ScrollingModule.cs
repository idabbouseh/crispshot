using System;
using System.Collections.Generic;
using CrispShot.Shell;

namespace CrispShot.Features.Scrolling;

// WP5 replaces this stub: add the Scroll selection handler.
// Until then the shell's fallback stays in place (see Shell/Fallbacks.cs).
public sealed class ScrollingModule : IFeatureModule
{
    public string Name => "Scrolling";

    public void Initialize(AppServices services)
    {
    }

    public IEnumerable<AppAction> Actions => Array.Empty<AppAction>();

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();
}
