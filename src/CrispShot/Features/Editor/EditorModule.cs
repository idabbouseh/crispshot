using System;
using System.Collections.Generic;
using CrispShot.Shell;

namespace CrispShot.Features.Editor;

// WP3 replaces this stub: set services.Editor to the annotation editor.
// Until then the shell's fallback stays in place (see Shell/Fallbacks.cs).
public sealed class EditorModule : IFeatureModule
{
    public string Name => "Editor";

    public void Initialize(AppServices services)
    {
    }

    public IEnumerable<AppAction> Actions => Array.Empty<AppAction>();

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();
}
