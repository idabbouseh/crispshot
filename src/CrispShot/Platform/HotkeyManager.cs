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
        public bool Temporary { get; set; }
    }

    private readonly MessageWindow _window;
    private readonly Dispatcher _dispatcher;
    private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
    private int _nextId = 1;
    private int _suspendCount;

    public HotkeyManager()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _window = new MessageWindow(AppInfo.Name + ".Hotkeys");
        _window.Message += OnMessage;
    }

    /// <summary>Raised after any status change (register, unregister, suspend, resume).</summary>
    public event EventHandler? StatusChanged;

    public bool IsSuspended => _suspendCount > 0;

    internal IntPtr WindowHandle => _window.Handle;

    /// <summary>Registers (or re-registers) the action's hotkey. Returns true when Windows accepted
    /// it (while suspended: provisionally true).</summary>
    public bool Register(string actionId, HotkeyGesture gesture, Action callback)
    {
        if (actionId == null) throw new ArgumentNullException(nameof(actionId));
        if (_entries.TryGetValue(actionId, out var existing) && existing.Temporary)
            throw new InvalidOperationException("Hotkey id " + actionId + " is held by a temporary registration.");
        return Add(actionId, gesture, callback, temporary: false);
    }

    /// <summary>
    /// Registers a hotkey only for the duration of a flow (for example Esc while a scrolling capture
    /// runs); dispose the result to release it. Temporary ids are not in <see cref="RegisteredActionIds"/>,
    /// so the settings sync never touches them. Use an id that is not an action id.
    /// Returns a handle whose <see cref="TemporaryHotkey.IsRegistered"/> says whether Windows accepted it.
    /// </summary>
    public TemporaryHotkey RegisterTemporary(string id, HotkeyGesture gesture, Action callback)
    {
        if (id == null) throw new ArgumentNullException(nameof(id));
        if (_entries.TryGetValue(id, out var existing) && !existing.Temporary)
            throw new InvalidOperationException("Hotkey id " + id + " is already used by an action.");
        bool ok = Add(id, gesture, callback, temporary: true);
        var entry = _entries[id];
        return new TemporaryHotkey(this, id, entry, ok);
    }

    internal void ReleaseTemporary(string id, object entry)
    {
        // Only the registration this handle created: a later RegisterTemporary with the same id survives.
        if (_entries.TryGetValue(id, out var current) && ReferenceEquals(current, entry) && RemoveEntry(id)) OnStatusChanged();
    }

    private bool Add(string actionId, HotkeyGesture gesture, Action callback, bool temporary)
    {
        if (gesture == null) throw new ArgumentNullException(nameof(gesture));
        if (callback == null) throw new ArgumentNullException(nameof(callback));
        RemoveEntry(actionId);
        var entry = new Entry(_nextId++, gesture, callback) { Temporary = temporary };
        _entries[actionId] = entry;
        // While suspended the registration is provisional; Resume registers it for real.
        if (IsSuspended) entry.Status = HotkeyStatus.Registered;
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

    /// <summary>Ids of action hotkeys (temporary registrations excluded).</summary>
    public IReadOnlyCollection<string> RegisteredActionIds
    {
        get
        {
            var ids = new List<string>();
            foreach (var pair in _entries)
                if (!pair.Value.Temporary) ids.Add(pair.Key);
            return ids;
        }
    }

    /// <summary>Releases every hotkey with Windows but keeps the bindings, so a hotkey box can
    /// record a combination that is currently bound. Reference-counted: each Suspend needs its own
    /// Resume, and hotkeys come back with the last Resume.</summary>
    public void Suspend()
    {
        _suspendCount++;
        if (_suspendCount > 1) return;
        foreach (var e in _entries.Values)
        {
            if (e.Status == HotkeyStatus.Registered) User32.UnregisterHotKey(_window.Handle, e.Id);
        }
        OnStatusChanged();
    }

    /// <summary>Undoes one <see cref="Suspend"/>. Extra calls are ignored.</summary>
    public void Resume()
    {
        if (_suspendCount == 0) return;
        _suspendCount--;
        if (_suspendCount > 0) return;
        foreach (var pair in _entries) RegisterWithWindows(pair.Key, pair.Value);
        OnStatusChanged();
    }

    /// <summary>Tries again to register hotkeys that another app held.</summary>
    public void RetryConflicts()
    {
        if (IsSuspended) return;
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
            if (e.Status == HotkeyStatus.Registered && !IsSuspended) User32.UnregisterHotKey(_window.Handle, e.Id);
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
        if (e.Status == HotkeyStatus.Registered && !IsSuspended) User32.UnregisterHotKey(_window.Handle, e.Id);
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

/// <summary>A hotkey registered for the duration of a flow; dispose to release it.</summary>
public sealed class TemporaryHotkey : IDisposable
{
    private readonly HotkeyManager _owner;
    private readonly string _id;
    private readonly object _entry;
    private bool _disposed;

    internal TemporaryHotkey(HotkeyManager owner, string id, object entry, bool registered)
    {
        _owner = owner;
        _id = id;
        _entry = entry;
        IsRegistered = registered;
    }

    /// <summary>False when another app holds the combination (or, while suspended, provisionally true).</summary>
    public bool IsRegistered { get; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _owner.ReleaseTemporary(_id, _entry);
    }
}
