using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace CrispShot.Core.Hotkeys;

/// <summary>A global hotkey: modifiers plus one virtual key. Text form "Ctrl+Shift+PrintScreen".</summary>
public sealed class HotkeyGesture : IEquatable<HotkeyGesture>
{
    public HotkeyGesture(HotkeyModifiers modifiers, int virtualKey)
    {
        if (!VirtualKeys.IsSupported(virtualKey) || VirtualKeys.IsModifierKey(virtualKey))
            throw new ArgumentOutOfRangeException(nameof(virtualKey), "Unsupported hotkey key 0x" + virtualKey.ToString("X2"));
        Modifiers = modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift | HotkeyModifiers.Win);
        VirtualKey = virtualKey;
    }

    public HotkeyModifiers Modifiers { get; }
    public int VirtualKey { get; }

    /// <summary>Parses "Ctrl+Shift+PrintScreen", case-insensitive, with common aliases
    /// (Control, PrtScn, Windows, Esc, ...). Exactly one non-modifier key is required.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out HotkeyGesture? gesture)
    {
        gesture = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var modifiers = HotkeyModifiers.None;
        int? key = null;
        foreach (var token in SplitTokens(text!))
        {
            var mod = ParseModifier(token);
            if (mod != HotkeyModifiers.None)
            {
                if (key != null) return false; // modifiers must come before the key
                modifiers |= mod;
                continue;
            }
            if (key != null || !VirtualKeys.TryParse(token, out int vk) || VirtualKeys.IsModifierKey(vk)) return false;
            key = vk;
        }
        if (key == null) return false;
        gesture = new HotkeyGesture(modifiers, key.Value);
        return true;
    }

    public static HotkeyGesture Parse(string text) =>
        TryParse(text, out var g) ? g : throw new FormatException("Not a valid hotkey: " + text);

    /// <summary>Canonical text stored in settings, for example "Ctrl+Shift+PrintScreen".</summary>
    public override string ToString() => Join(VirtualKeys.GetName(VirtualKey));

    /// <summary>Text for the UI, for example "Ctrl+Shift+PrtScn".</summary>
    public string ToDisplayString() => Join(VirtualKeys.GetDisplayName(VirtualKey));

    private string Join(string key)
    {
        var parts = new List<string>(5);
        if ((Modifiers & HotkeyModifiers.Ctrl) != 0) parts.Add("Ctrl");
        if ((Modifiers & HotkeyModifiers.Alt) != 0) parts.Add("Alt");
        if ((Modifiers & HotkeyModifiers.Shift) != 0) parts.Add("Shift");
        if ((Modifiers & HotkeyModifiers.Win) != 0) parts.Add("Win");
        parts.Add(key);
        return string.Join("+", parts);
    }

    private static IEnumerable<string> SplitTokens(string text)
    {
        // "Ctrl++" and "Ctrl+Plus" both mean the plus key; a bare '+' token is the key itself.
        var parts = text.Split('+');
        for (int i = 0; i < parts.Length; i++)
        {
            string p = parts[i].Trim();
            if (p.Length > 0) yield return p;
            else if (i == parts.Length - 1 && i > 0) yield return "Plus";
        }
    }

    private static HotkeyModifiers ParseModifier(string token)
    {
        switch (token.ToLowerInvariant())
        {
            case "ctrl":
            case "control":
            case "ctl":
                return HotkeyModifiers.Ctrl;
            case "alt":
            case "menu":
                return HotkeyModifiers.Alt;
            case "shift":
                return HotkeyModifiers.Shift;
            case "win":
            case "windows":
            case "lwin":
            case "meta":
                return HotkeyModifiers.Win;
            default:
                return HotkeyModifiers.None;
        }
    }

    public bool Equals(HotkeyGesture? other) => other != null && other.Modifiers == Modifiers && other.VirtualKey == VirtualKey;
    public override bool Equals(object? obj) => Equals(obj as HotkeyGesture);
    public override int GetHashCode() => ((int)Modifiers << 16) ^ VirtualKey;
}
