using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using CrispShot.Core.CommandLine;
using CrispShot.Core.Settings;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.Shell;

/// <summary>Startup and shutdown of the running app (PLAN section 4, Startup).</summary>
public sealed class AppHost : IDisposable
{
    private readonly List<IFeatureModule> _modules = new List<IFeatureModule>();
    private ThemePreference _appliedTheme;
    private bool _disposed;

    private AppHost(AppServices services) => Services = services;

    public AppServices Services { get; }

    public IReadOnlyList<IFeatureModule> Modules => _modules;

    /// <summary>Loads settings, initialises the theme, services and feature modules, registers
    /// hotkeys and shows the tray icon. The self-test passes its own settings store.</summary>
    public static AppHost Start(Application app, SettingsStore? store = null, bool isSelfTest = false)
    {
        var sw = Stopwatch.StartNew();
        Log.Info(AppInfo.Name + " " + AppInfo.Version + " starting" + (isSelfTest ? " (self-test)" : "") +
                 (Paths.IsPortable ? " in portable mode" : "") + ".");
        ErrorGuard.InstallDispatcherHandler(app);
        store ??= SettingsStore.Load();

        // The registry is the truth for "Start with Windows"; the setting mirrors it.
        store.Current.General.StartWithWindows = Autostart.IsEnabled;

        ThemeManager.Initialize(app, ToForceDark(store.Current.General.Theme));

        var services = new AppServices(Dispatcher.CurrentDispatcher, store) { IsSelfTest = isSelfTest };
        var host = new AppHost(services) { _appliedTheme = store.Current.General.Theme };
        foreach (var module in FeatureCatalog.CreateAll())
        {
            if (ErrorGuard.Run("Starting the " + module.Name + " feature", () => module.Initialize(services)))
                host._modules.Add(module);
        }
        services.SetActions(BuiltInActions.Create(services), host._modules.SelectMany(SafeActions));
        services.Capture.SetHandlers(host._modules.SelectMany(SafeHandlers));
        services.SyncHotkeys();
        store.Changed += host.OnSettingsChanged;
        services.Tray.Show();
        Paths.CleanTemp(TimeSpan.FromDays(1));
        Log.Info("Ready in " + sw.ElapsedMilliseconds + " ms with " + services.Actions.Count + " actions, modes: " +
                 string.Join(", ", services.Capture.AvailableModes) + ".");

        if (!isSelfTest && !store.Current.General.FirstRunDone)
        {
            services.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                services.Guard("Showing the welcome", services.SettingsUi.ShowWelcome);
                store.Update(s => s.General.FirstRunDone = true);
            }));
        }
        return host;
    }

    /// <summary>Handles a command line from startup or forwarded by a second instance.</summary>
    public void HandleCommand(CommandLineRequest request, bool forwarded)
    {
        switch (request.Kind)
        {
            case CommandKind.Action:
                Services.Execute(request.ActionId!);
                break;
            case CommandKind.Edit:
                Services.Guard("Opening the image", () => Services.Editor.OpenFile(request.FilePath!));
                break;
            case CommandKind.Invalid:
                Log.Warn("Invalid command line: " + request.Error);
                Services.Toasts.ShowMessage("Unknown command", request.Error ?? CommandLineParser.Usage, ToastKind.Warning);
                break;
            case CommandKind.None when forwarded:
                Services.Toasts.ShowMessage(AppInfo.Name + " is already running",
                    "Find it in the notification area of the taskbar.", ToastKind.Info);
                break;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Log.Info("Shutting down.");
        Services.Store.Changed -= OnSettingsChanged;
        foreach (var module in _modules.OfType<IDisposable>())
            ErrorGuard.Run("Stopping a feature", module.Dispose);
        ErrorGuard.Run("Releasing hotkeys", Services.Hotkeys.Dispose);
        ErrorGuard.Run("Removing the tray icon", Services.Tray.Dispose);
        ErrorGuard.Run("Saving settings", Services.Store.Dispose);
        AppServices.ClearCurrent();
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        var s = Services.Settings;
        if (s.General.Theme != _appliedTheme)
        {
            _appliedTheme = s.General.Theme;
            Services.Guard("Applying the theme", () => ThemeManager.SetPreference(ToForceDark(s.General.Theme)));
        }
        Services.Guard("Registering hotkeys", Services.SyncHotkeys);
        if (!Services.IsSelfTest && s.General.StartWithWindows != Autostart.IsEnabled)
        {
            bool wanted = s.General.StartWithWindows;
            if (!Autostart.Set(wanted))
            {
                // Put the setting back to the real registry state and raise Changed (after this handler
                // returns) so an open settings page corrects its toggle, then tell the user.
                s.General.StartWithWindows = Autostart.IsEnabled;
                Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
                {
                    Services.Guard("Saving settings", Services.Store.Save);
                    Services.Guard("Showing a message", () => Services.Toasts.ShowMessage(
                        wanted ? "Could not turn on Start with Windows" : "Could not turn off Start with Windows",
                        "Windows did not allow the change to the startup entry. Details are in the log.", ToastKind.Warning));
                }));
            }
        }
    }

    private static bool? ToForceDark(ThemePreference theme) => theme switch
    {
        ThemePreference.Dark => true,
        ThemePreference.Light => false,
        _ => null,
    };

    private static IEnumerable<AppAction> SafeActions(IFeatureModule module)
    {
        try
        {
            return module.Actions.ToList();
        }
        catch (Exception ex)
        {
            Log.Error("Feature " + module.Name + " failed to list its actions.", ex);
            return new AppAction[0];
        }
    }

    private static IEnumerable<ISelectionHandler> SafeHandlers(IFeatureModule module)
    {
        try
        {
            return module.SelectionHandlers.ToList();
        }
        catch (Exception ex)
        {
            Log.Error("Feature " + module.Name + " failed to list its selection handlers.", ex);
            return new ISelectionHandler[0];
        }
    }
}
