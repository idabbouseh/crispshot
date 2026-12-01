using System;
using System.Collections.Generic;
using CrispShot.Shell;

namespace CrispShot.Features.Settings;

/// <summary>The settings window, hotkeys page, welcome flyout and About page (PLAN 5.9).</summary>
public sealed class SettingsModule : IFeatureModule
{
    public string Name => "Settings";

    public void Initialize(AppServices services) => services.SettingsUi = new SettingsUi(services);

    public IEnumerable<AppAction> Actions => Array.Empty<AppAction>();

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();
}
