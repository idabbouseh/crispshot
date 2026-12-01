using System;
using System.Collections.Generic;
using CrispShot.Shell;

namespace CrispShot.Features.Toast;

/// <summary>Toast cards (PLAN 5.3): replaces the shell's tray-balloon fallback.</summary>
public sealed class ToastModule : IFeatureModule
{
    public string Name => "Toast";

    public void Initialize(AppServices services) => services.Toasts = new ToastService(services);

    public IEnumerable<AppAction> Actions => Array.Empty<AppAction>();

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();
}
