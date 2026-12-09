using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using CrispShot.Core.Settings;

namespace CrispShot.Platform;

/// <summary>
/// Owns the live <see cref="AppSettings"/>. Code changes <see cref="Current"/> and calls
/// <see cref="Save"/>; that raises <see cref="Changed"/> immediately (settings apply live) and
/// writes the file shortly after, atomically. Use on the UI thread.
/// </summary>
public sealed class SettingsStore : IDisposable
{
    private const int DebounceMs = 400;
    private readonly object _gate = new object();
    private readonly Timer _timer;
    private string? _pendingJson;

    public SettingsStore(string filePath, AppSettings settings)
    {
        FilePath = filePath;
        Current = settings;
        _timer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public string FilePath { get; }
    public AppSettings Current { get; private set; }

    /// <summary>Raised on the caller's thread after <see cref="Save"/> or <see cref="Replace"/>.</summary>
    public event EventHandler? Changed;

    /// <summary>Loads settings. A missing file gives defaults; a corrupt file is kept as
    /// "settings.json.bad" and defaults are used.</summary>
    public static SettingsStore Load(string? filePath = null)
    {
        string path = filePath ?? Paths.SettingsFile;
        var settings = new AppSettings();
        try
        {
            if (File.Exists(path))
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                if (!SettingsSerializer.TryFromJson(text, out settings, out string? error))
                {
                    string backup = path + ".bad";
                    File.Copy(path, backup, true);
                    Log.Warn("Settings file was not valid (" + error + "); kept a copy at " + backup + " and using defaults.");
                }
                else Log.Info("Settings loaded from " + path);
            }
            else Log.Info("No settings file at " + path + "; using defaults.");
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Log.Error("Could not read settings from " + path + "; using defaults.", ex);
            settings = new AppSettings();
        }
        return new SettingsStore(path, settings);
    }

    /// <summary>Applies a change, raises <see cref="Changed"/> and schedules a write.</summary>
    public void Update(Action<AppSettings> change)
    {
        if (change == null) throw new ArgumentNullException(nameof(change));
        change(Current);
        Save();
    }

    /// <summary>Applies a change to app state that no listener reacts to (for example the editor's
    /// last tool) and schedules a write, without raising <see cref="Changed"/>: the shell would
    /// otherwise re-apply hotkeys, autostart and every open page on each tool switch.</summary>
    public void UpdateQuietly(Action<AppSettings> change)
    {
        if (change == null) throw new ArgumentNullException(nameof(change));
        change(Current);
        SettingsSchema.Normalize(Current);
        string json = SettingsSerializer.ToJson(Current);
        lock (_gate) _pendingJson = json;
        _timer.Change(DebounceMs, Timeout.Infinite);
    }

    /// <summary>Replaces the whole document (for example "reset all").</summary>
    public void Replace(AppSettings settings)
    {
        Current = settings ?? throw new ArgumentNullException(nameof(settings));
        Save();
    }

    /// <summary>Normalises, raises <see cref="Changed"/>, and writes the file after a short
    /// debounce so a slider drag does not write on every tick.</summary>
    public void Save()
    {
        SettingsSchema.Normalize(Current);
        // Serialise now, on the thread that owns the settings; only the file write is deferred.
        string json = SettingsSerializer.ToJson(Current);
        lock (_gate) _pendingJson = json;
        _timer.Change(DebounceMs, Timeout.Infinite);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Writes pending changes now (called on exit).</summary>
    public void Flush()
    {
        string? json;
        lock (_gate)
        {
            json = _pendingJson;
            _pendingJson = null;
            if (json == null) return;
            try
            {
                WriteAtomically(FilePath, json);
            }
            catch (Exception ex)
            {
                Log.Error("Could not save settings to " + FilePath, ex);
            }
        }
    }

    public void Dispose()
    {
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        Flush();
        _timer.Dispose();
    }

    private static void WriteAtomically(string path, string json)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        string temp = path + "." + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture) + ".tmp";
        File.WriteAllText(temp, json, new UTF8Encoding(false));
        if (File.Exists(path))
        {
            try
            {
                File.Replace(temp, path, null, true);
                return;
            }
            catch (IOException)
            {
                // File.Replace is not supported on some network shares; fall back to delete + move.
            }
            File.Delete(path);
        }
        File.Move(temp, path);
    }
}
