using System;
using System.Collections.Generic;
using CrispShot.Shell;

namespace CrispShot.Features.Settings;

// WP6 replaces this stub: set services.SettingsUi to the settings window and welcome flyout.
// Until then the shell's fallback stays in place (see Shell/Fallbacks.cs).
public sealed class SettingsModule : IFeatureModule
{
    public string Name => "Settings";

    public void Initialize(AppServices services)
    {
    }

    public IEnumerable<AppAction> Actions => Array.Empty<AppAction>();

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();
}
