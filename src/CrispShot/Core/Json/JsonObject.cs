using System;
using System.Collections;
using System.Collections.Generic;

namespace CrispShot.Core.Json;

/// <summary>A JSON object that keeps member order. Lookups are exact first, then
/// case-insensitive, so hand-edited settings files with different casing still load.</summary>
public sealed class JsonObject : IEnumerable<KeyValuePair<string, object?>>
{
    private readonly List<KeyValuePair<string, object?>> _members = new List<KeyValuePair<string, object?>>();

    public int Count => _members.Count;

    public object? this[string name]
    {
        get => TryGetValue(name, out var value) ? value : null;
        set => Set(name, value);
    }

    public void Set(string name, object? value)
    {
        if (name == null) throw new ArgumentNullException(nameof(name));
        for (int i = 0; i < _members.Count; i++)
        {
            if (string.Equals(_members[i].Key, name, StringComparison.Ordinal))
            {
                _members[i] = new KeyValuePair<string, object?>(name, value);
                return;
            }
        }
        _members.Add(new KeyValuePair<string, object?>(name, value));
    }

    public bool TryGetValue(string name, out object? value)
    {
        foreach (var m in _members)
        {
            if (string.Equals(m.Key, name, StringComparison.Ordinal)) { value = m.Value; return true; }
        }
        foreach (var m in _members)
        {
            if (string.Equals(m.Key, name, StringComparison.OrdinalIgnoreCase)) { value = m.Value; return true; }
        }
        value = null;
        return false;
    }

    public bool ContainsKey(string name) => TryGetValue(name, out _);

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => _members.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
