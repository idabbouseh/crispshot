using System.Collections.Generic;
using System.Windows;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Home;

/// <summary>The main window with the embedded editor (it is the editor service), the
/// "Open CrispShot" action and the taskbar jump list.</summary>
public sealed class HomeModule : IFeatureModule, System.IDisposable
{
    private HomeUi? _ui;

    public string Name => "Home";

    public void Initialize(AppServices services)
    {
        _ui = new HomeUi(services);
        services.MainWindow = _ui;
        services.Editor = _ui;
        services.Guard("Setting up the jump list", () => AppJumpList.Install(Application.Current, apply: !services.IsSelfTest));
    }

    public IEnumerable<AppAction> Actions
    {
        get
        {
            var ui = _ui;
            if (ui == null) yield break;
            // Leads the tray menu (TrayIcon puts it first); listed under "Other" on the hotkeys page.
            yield return new AppAction(ActionIds.OpenMainWindow, "Open " + AppInfo.Name, Glyphs.Home, ActionGroups.App, -10, ui.Show);
        }
    }

    public IEnumerable<ISelectionHandler> SelectionHandlers => new ISelectionHandler[0];

    public void Dispose() => _ui?.Dispose();
}
