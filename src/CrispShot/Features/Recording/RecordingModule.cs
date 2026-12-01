using System;
using System.Collections.Generic;
using CrispShot.Shell;

namespace CrispShot.Features.Recording;

// WP4 replaces this stub: add the Record selection handler (and replace the tools.record action to stop a running recording).
// Until then the shell's fallback stays in place (see Shell/Fallbacks.cs).
public sealed class RecordingModule : IFeatureModule
{
    public string Name => "Recording";

    public void Initialize(AppServices services)
    {
    }

    public IEnumerable<AppAction> Actions => Array.Empty<AppAction>();

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();
}
