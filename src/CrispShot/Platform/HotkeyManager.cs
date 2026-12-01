using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using CrispShot.Core.Hotkeys;
using CrispShot.Native;

namespace CrispShot.Platform;

/// <summary>
/// Global hotkeys through RegisterHotKey on a message-only window (no keyboard hooks, PLAN rule 3).
/// One registration per action id. A failed registration is kept as <see cref="HotkeyStatus.Conflict"/>
/// (never a popup) and retried on <see cref="Resume"/> or <see cref="RetryConflicts"/>.
/// Must be created and used on the UI thread.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private sealed class Entry
    {
        public Entry(int id, HotkeyGesture gesture, Action callback)
        {
            Id = id;
            Gesture = gesture;
            Callback = callback;
        }

        public int Id { get; }
        public HotkeyGesture Gesture { get; }
        public Action Callback { get; }
        public HotkeyStatus Status { get; set; }
        public int LastError { get; set; }
    }

    private readonly MessageWindow _window;
    private readonly Dispatcher _dispatcher;
    private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
    private int _nextId = 1;
    private bool _suspended;

    public HotkeyManager()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _window = new MessageWindow(AppInfo.Name + ".Hotkeys");
        _window.Message += OnMessage;
    }

    /// <summary>Raised after any status change (register, unregister, suspend, resume).</summary>
    public event EventHandler? StatusChanged;

    public bool IsSuspended => _suspended;

    internal IntPtr WindowHandle => _window.Handle;

    /// <summary>Registers (or re-registers) the action's hotkey. Returns true when Windows accepted
    /// it (while suspended: provisionally true).</summary>
    public bool Register(string actionId, HotkeyGesture gesture, Action callback)
    {
        if (actionId == null) throw new ArgumentNullException(nameof(actionId));
        if (gesture == null) throw new ArgumentNullException(nameof(gesture));
        if (callback == null) throw new ArgumentNullException(nameof(callback));
        RemoveEntry(actionId);
        var entry = new Entry(_nextId++, gesture, callback);
        _entries[actionId] = entry;
        // While suspended the registration is provisional; Resume registers it for real.
        if (_suspended) entry.Status = HotkeyStatus.Registered;
        else RegisterWithWindows(actionId, entry);
        OnStatusChanged();
        return entry.Status == HotkeyStatus.Registered;
    }

    public void Unregister(string actionId)
    {
        if (RemoveEntry(actionId)) OnStatusChanged();
    }

    public HotkeyStatus GetStatus(string actionId)
    {
        // While suspended this is the status from before the suspension.
        return _entries.TryGetValue(actionId, out var e) ? e.Status : HotkeyStatus.Unassigned;
    }

    public HotkeyGesture? GetGesture(string actionId) => _entries.TryGetValue(actionId, out var e) ? e.Gesture : null;

    /// <summary>The Win32 error of the last failed registration (1409 = owned by another app), or 0.</summary>
    public int GetLastError(string actionId) => _entries.TryGetValue(actionId, out var e) ? e.LastError : 0;

    public IReadOnlyCollection<string> RegisteredActionIds => _entries.Keys;

    /// <summary>Releases every hotkey with Windows but keeps the bindings, so a hotkey box can
    /// record a combination that is currently bound.</summary>
    public void Suspend()
    {
        if (_suspended) return;
        foreach (var e in _entries.Values)
        {
            if (e.Status == HotkeyStatus.Registered) User32.UnregisterHotKey(_window.Handle, e.Id);
        }
        _suspended = true;
        OnStatusChanged();
    }

    public void Resume()
    {
        if (!_suspended) return;
        _suspended = false;
        foreach (var pair in _entries) RegisterWithWindows(pair.Key, pair.Value);
        OnStatusChanged();
    }

    /// <summary>Tries again to register hotkeys that another app held.</summary>
    public void RetryConflicts()
    {
        if (_suspended) return;
        bool changed = false;
        foreach (var pair in _entries)
        {
            if (pair.Value.Status != HotkeyStatus.Conflict) continue;
            RegisterWithWindows(pair.Key, pair.Value);
            changed |= pair.Value.Status == HotkeyStatus.Registered;
        }
        if (changed) OnStatusChanged();
    }

    public void Dispose()
    {
        foreach (var e in _entries.Values)
        {
            if (e.Status == HotkeyStatus.Registered && !_suspended) User32.UnregisterHotKey(_window.Handle, e.Id);
        }
        _entries.Clear();
        _window.Message -= OnMessage;
        _window.Dispose();
    }

    private void RegisterWithWindows(string actionId, Entry entry)
    {
        uint mods = (uint)entry.Gesture.Modifiers | NativeConstants.MOD_NOREPEAT;
        if (User32.RegisterHotKey(_window.Handle, entry.Id, mods, (uint)entry.Gesture.VirtualKey))
        {
            entry.Status = HotkeyStatus.Registered;
            entry.LastError = 0;
            return;
        }
        entry.LastError = Marshal.GetLastWin32Error();
        entry.Status = HotkeyStatus.Conflict;
        Log.Warn("Hotkey " + entry.Gesture + " for " + actionId + " was not registered, error " + entry.LastError +
                 (entry.LastError == NativeConstants.ERROR_HOTKEY_ALREADY_REGISTERED ? " (in use by another app)." : "."));
    }

    private bool RemoveEntry(string actionId)
    {
        if (!_entries.TryGetValue(actionId, out var e)) return false;
        if (e.Status == HotkeyStatus.Registered && !_suspended) User32.UnregisterHotKey(_window.Handle, e.Id);
        _entries.Remove(actionId);
        return true;
    }

    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != NativeConstants.WM_HOTKEY) return IntPtr.Zero;
        handled = true;
        int id = wParam.ToInt32();
        foreach (var e in _entries.Values)
        {
            if (e.Id != id) continue;
            // Leave the window procedure first: actions open modal UI.
            var callback = e.Callback;
            _dispatcher.BeginInvoke(DispatcherPriority.Send, callback);
            break;
        }
        return IntPtr.Zero;
    }

    private void OnStatusChanged() => StatusChanged?.Invoke(this, EventArgs.Empty);
}
