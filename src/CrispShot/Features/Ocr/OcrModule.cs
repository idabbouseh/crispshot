using System;
using System.Collections.Generic;
using CrispShot.Shell;

namespace CrispShot.Features.Ocr;

// WP5 replaces this stub: add the Ocr selection handler.
// Until then the shell's fallback stays in place (see Shell/Fallbacks.cs).
public sealed class OcrModule : IFeatureModule
{
    public string Name => "Ocr";

    public void Initialize(AppServices services)
    {
    }

    public IEnumerable<AppAction> Actions => Array.Empty<AppAction>();

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();
}
