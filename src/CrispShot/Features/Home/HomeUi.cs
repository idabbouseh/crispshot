using System;
using System.Windows;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Home;

/// <summary>Owns the one main window. Closing it leaves the app in the tray (the first time,
/// a message says so); the next Show builds a fresh window.</summary>
internal sealed class HomeUi : IMainWindowService
{
    private readonly AppServices _services;

    public HomeUi(AppServices services) => _services = services;

    /// <summary>The main window while it exists (it may be hidden after a tile click).</summary>
    public HomeWindow? Window { get; private set; }

    public void Show()
    {
        if (Window == null)
        {
            var window = new HomeWindow(_services);
            window.Closed += (_, _) => OnClosed(window);
            Window = window;
            Log.Info("Main window opened.");
        }
        Window.BringToFront();
    }

    private void OnClosed(HomeWindow window)
    {
        if (Window == window) Window = null;
        Log.Info("Main window closed.");
        var app = Application.Current;
        if (app == null || app.Dispatcher.HasShutdownStarted) return;
        var general = _services.Settings.General;
        if (general.CloseToTrayHintShown) return;
        _services.Store.Update(s => s.General.CloseToTrayHintShown = true);
        _services.Toasts.ShowMessage(AppInfo.Name + " is still running",
            "It stays in the notification area of the taskbar, ready for your shortcuts. Exit it from the tray icon's menu.");
    }
}
