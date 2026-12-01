using System;
using System.Collections.Generic;
using System.Windows.Threading;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Overlay;

/// <summary>The capture overlay (PLAN 5.2): replaces the shell's monitor-only region selector.</summary>
public sealed class OverlayModule : IFeatureModule, IDisposable
{
    private OverlayRegionSelector? _selector;
    private DispatcherTimer? _warmUp;

    public string Name => "Overlay";

    public void Initialize(AppServices services)
    {
        _selector = new OverlayRegionSelector(services);
        services.RegionSelector = _selector;

        // Warm up once the app is idle after startup, so startup itself stays fast and the first
        // hotkey press does not pay for JIT and GDI+ initialisation.
        _warmUp = new DispatcherTimer(DispatcherPriority.ApplicationIdle, services.Dispatcher) { Interval = TimeSpan.FromSeconds(1.5) };
        _warmUp.Tick += (_, _) =>
        {
            _warmUp?.Stop();
            _warmUp = null;
            var selector = _selector;
            if (selector != null) services.Guard("Preparing the capture overlay", selector.WarmUp);
        };
        _warmUp.Start();
    }

    public IEnumerable<AppAction> Actions => Array.Empty<AppAction>();

    public IEnumerable<ISelectionHandler> SelectionHandlers => Array.Empty<ISelectionHandler>();

    public void Dispose()
    {
        _warmUp?.Stop();
        _warmUp = null;
        _selector?.Dispose();
        _selector = null;
        Log.Info("Overlay module stopped.");
    }
}
