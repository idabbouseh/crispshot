using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using CrispShot.Core.Hotkeys;
using CrispShot.Core.Settings;
using CrispShot.Platform;

namespace CrispShot.Shell;

/// <summary>
/// The app's service locator, built once at startup by <see cref="AppHost"/>. Feature modules
/// receive it in <see cref="IFeatureModule.Initialize"/> and may replace the settable services.
/// Use from the UI thread unless a member says otherwise.
/// </summary>
public sealed class AppServices
{
    private readonly HashSet<string> _invalidHotkeys = new HashSet<string>(StringComparer.Ordinal);
    private IReadOnlyList<AppAction> _actions = new AppAction[0];

    internal AppServices(Dispatcher dispatcher, SettingsStore store)
    {
        Dispatcher = dispatcher;
        Store = store;
        Hotkeys = new HotkeyManager();
        Tray = new TrayIcon(this);
        Capture = new CaptureCoordinator(this);
        var unavailable = new UnavailableFeatures(this);
        RegionSelector = new MonitorRegionSelector(this);
        Toasts = new TrayToastService(this);
        Editor = unavailable;
        Pins = unavailable;
        SettingsUi = unavailable;
        MainWindow = new TrayOnlyMainWindow(this);
        GuideWorkspace = new SavingGuideWorkspace(this);
        Current = this;
    }

    /// <summary>The running instance (null before startup).</summary>
    public static AppServices? Current { get; private set; }

    public Dispatcher Dispatcher { get; }
    public SettingsStore Store { get; }
    /// <summary>The live settings. Change a value, then call <c>Store.Save()</c>.</summary>
    public AppSettings Settings => Store.Current;
    public HotkeyManager Hotkeys { get; }
    public CaptureCoordinator Capture { get; }
    public TrayIcon Tray { get; }

    /// <summary>Every action, built-in and from modules (the settings hotkey page lists these).</summary>
    public IReadOnlyList<AppAction> Actions => _actions;

    public IRegionSelector RegionSelector { get; set; }
    public IToastService Toasts { get; set; }
    public IEditorService Editor { get; set; }
    public IPinService Pins { get; set; }
    public ISettingsUi SettingsUi { get; set; }
    public IMainWindowService MainWindow { get; set; }
    public IGuideWorkspace GuideWorkspace { get; set; }

    /// <summary>True while the self-test harness runs the app.</summary>
    public bool IsSelfTest { get; internal set; }

    /// <summary>Raised after hotkeys were re-registered (settings change, rebind, conflict retry).</summary>
    public event EventHandler? HotkeysChanged;

    public AppAction? FindAction(string id) => _actions.FirstOrDefault(a => a.Id == id);

    /// <summary>Runs an action by id inside the error guard. Safe from any thread.</summary>
    public void Execute(string actionId)
    {
        RunOnUi(() =>
        {
            var action = FindAction(actionId);
            if (action == null)
            {
                Log.Warn("Unknown action " + actionId);
                return;
            }
            Guard(action.Title, action.Execute);
        });
    }

    /// <summary>Runs on the UI thread: immediately when already there, else queued. Exceptions go
    /// through the guard.</summary>
    public void RunOnUi(Action action)
    {
        if (Dispatcher.CheckAccess()) Guard("An action", action);
        else ErrorGuard.Post(Dispatcher, "An action", action);
    }

    public void Guard(string what, Action action) => ErrorGuard.Run(what, action);

    /// <summary>The effective hotkey of an action: the user's override, else its default.</summary>
    public HotkeyGesture? GetHotkey(string actionId)
    {
        var action = FindAction(actionId);
        if (action == null) return null;
        string text = Settings.Hotkeys.Resolve(actionId, action.DefaultHotkey);
        return HotkeyGesture.TryParse(text, out var g) ? g : null;
    }

    public HotkeyStatus GetHotkeyStatus(string actionId) =>
        _invalidHotkeys.Contains(actionId) ? HotkeyStatus.Invalid : Hotkeys.GetStatus(actionId);

    /// <summary>Rebinds an action (null clears it), saves the setting and re-registers. Returns
    /// the resulting status.</summary>
    public HotkeyStatus SetHotkey(string actionId, HotkeyGesture? gesture)
    {
        var action = FindAction(actionId) ?? throw new ArgumentException("Unknown action " + actionId, nameof(actionId));
        Store.Update(s =>
        {
            bool isDefault = gesture != null && HotkeyGesture.TryParse(action.DefaultHotkey, out var d) && d.Equals(gesture);
            if (isDefault) s.Hotkeys.Bindings.Remove(actionId);
            else s.Hotkeys.Bindings[actionId] = gesture?.ToString() ?? "";
        });
        return GetHotkeyStatus(actionId);
    }

    /// <summary>Restores every default hotkey.</summary>
    public void ResetHotkeys() => Store.Update(s => s.Hotkeys.Bindings.Clear());

    /// <summary>Registers every action's hotkey from settings and defaults. Called at startup and
    /// whenever settings change; only changed bindings are touched.</summary>
    internal void SyncHotkeys()
    {
        _invalidHotkeys.Clear();
        foreach (var action in _actions)
        {
            if (!action.AllowHotkey) continue;
            string text = Settings.Hotkeys.Resolve(action.Id, action.DefaultHotkey);
            if (string.IsNullOrWhiteSpace(text))
            {
                Hotkeys.Unregister(action.Id);
                continue;
            }
            if (!HotkeyGesture.TryParse(text, out var gesture))
            {
                Log.Warn("Hotkey setting for " + action.Id + " is not a valid hotkey.");
                _invalidHotkeys.Add(action.Id);
                Hotkeys.Unregister(action.Id);
                continue;
            }
            if (gesture.Equals(Hotkeys.GetGesture(action.Id)) && Hotkeys.GetStatus(action.Id) == HotkeyStatus.Registered) continue;
            string id = action.Id;
            Hotkeys.Register(id, gesture, () => Execute(id));
        }
        foreach (var id in Hotkeys.RegisteredActionIds.ToList())
        {
            if (FindAction(id) == null) Hotkeys.Unregister(id);
        }
        HotkeysChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void SetActions(IEnumerable<AppAction> builtIn, IEnumerable<AppAction> fromModules)
    {
        var byId = new Dictionary<string, AppAction>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var a in builtIn.Concat(fromModules))
        {
            if (!byId.ContainsKey(a.Id)) order.Add(a.Id);
            else Log.Info("Action " + a.Id + " is provided by a feature module.");
            byId[a.Id] = a;
        }
        _actions = order.Select(id => byId[id]).ToList();
    }

    internal static void ClearCurrent() => Current = null;
}
