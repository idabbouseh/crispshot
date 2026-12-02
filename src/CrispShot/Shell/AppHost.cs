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
        if (store == null && !isSelfTest) ErrorGuard.Run("Importing the portable copy's settings", () => Paths.ImportUnpackagedSettings());
        store ??= SettingsStore.Load();

        // The registry and the shortcut file are the truth for "Start with Windows" and "Show in
        // Start menu"; the settings mirror them. Entries from an older version or for a moved exe
        // are brought up to date (the self-test never writes either).
        if (!isSelfTest && PackageInfo.IsPackaged)
        {
            // The Store copy: Windows owns the Start menu entry (the package) and the sign-in start
            // (the startup task), so there is nothing to repair; a portable copy's shortcut and Run
            // value are left to that copy.
            Log.Info("Running from the Microsoft Store package " + PackageInfo.FamilyName + ".");
            store.Current.General.ShowInStartMenu = false;
        }
        else if (!isSelfTest)
        {
            // After replacing an older copy, entries for it now belong to this exe.
            if (Takeover.TookOver) ErrorGuard.Run("Updating the startup entry", Autostart.PointAtThisExe);
            ErrorGuard.Run("Checking the startup entry", Autostart.RepairIfNeeded);
            ErrorGuard.Run("Checking the Start menu shortcut", StartMenuShortcut.RepairIfNeeded);
            store.Current.General.ShowInStartMenu = StartMenuShortcut.Exists(StartMenuShortcut.DefaultPath);
        }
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
        if (forwarded) Log.Info("A second start was forwarded (" + request.Kind + ").");
        Route(Services, request);
    }

    /// <summary>Answers a newer copy's handover request (it runs inside the sender's call, so it
    /// only decides and schedules). A copy that is recording stays and says why.</summary>
    public bool HandleHandover() => HandleHandover(Services, () => Application.Current?.Shutdown());

    internal static bool HandleHandover(AppServices services, Action shutdown)
    {
        if (services.Tray.IsRecording)
        {
            Log.Info("A newer copy asked to take over during a recording; this copy stays.");
            services.Dispatcher.BeginInvoke(new Action(() => services.Toasts.ShowMessage(
                "A newer version of " + AppInfo.Name + " was started",
                "This copy is recording, so it keeps running. Stop the recording, then start the new version again.",
                ToastKind.Warning)));
            return false;
        }
        Log.Info("A newer copy is taking over; exiting.");
        services.Dispatcher.BeginInvoke(DispatcherPriority.Normal, shutdown);
        return true;
    }

    /// <summary>Carries out <see cref="LaunchPolicy.Decide"/> for a command line.</summary>
    internal static void Route(AppServices services, CommandLineRequest request)
    {
        switch (LaunchPolicy.Decide(request))
        {
            case LaunchAction.ShowMainWindow:
                services.Guard("Opening the main window", services.MainWindow.Show);
                return;
            case LaunchAction.TrayOnly:
                return;
        }
        switch (request.Kind)
        {
            case CommandKind.Action:
                services.Execute(request.ActionId!);
                break;
            case CommandKind.Edit:
                services.Guard("Opening the image", () => services.Editor.OpenFile(request.FilePath!));
                break;
            case CommandKind.Invalid:
                Log.Warn("Invalid command line: " + request.Error);
                services.Toasts.ShowMessage("Unknown command", request.Error ?? CommandLineParser.Usage, ToastKind.Warning);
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
        if (Services.IsSelfTest) return;
        ApplySystemSetting(s.General.StartWithWindows, Autostart.IsEnabled, Autostart.Set,
            () => s.General.StartWithWindows = Autostart.IsEnabled, "Start with Windows", "the startup entry", () => Autostart.LastBlockedReason);
        if (PackageInfo.IsPackaged) return;
        ApplySystemSetting(s.General.ShowInStartMenu, StartMenuShortcut.Exists(StartMenuShortcut.DefaultPath), StartMenuShortcut.Set,
            () => s.General.ShowInStartMenu = StartMenuShortcut.Exists(StartMenuShortcut.DefaultPath), "Show in Start menu", "the Start menu shortcut");
    }

    /// <summary>Makes a setting that mirrors something in Windows (the Run value, the Start menu
    /// shortcut) true. When Windows refuses, the setting goes back to the real state.</summary>
    private void ApplySystemSetting(bool wanted, bool actual, Func<bool, bool> set, Action revert, string title, string what,
        Func<string?>? reason = null)
    {
        if (wanted == actual || set(wanted)) return;
        string message = reason?.Invoke() ?? "Windows did not allow the change to " + what + ". Details are in the log.";
        // Put the setting back to the real state and raise Changed (after this handler returns) so
        // an open settings page corrects its toggle, then tell the user.
        revert();
        Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
        {
            Services.Guard("Saving settings", Services.Store.Save);
            Services.Guard("Showing a message", () => Services.Toasts.ShowMessage(
                (wanted ? "Could not turn on " : "Could not turn off ") + title,
                message, ToastKind.Warning));
        }));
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
