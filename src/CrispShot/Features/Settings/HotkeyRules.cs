using System.Collections.Generic;
using System.Windows.Input;
using CrispShot.Core.Hotkeys;

namespace CrispShot.Features.Settings;

/// <summary>Which key combinations the hotkey box accepts, and conversions from WPF input.</summary>
internal static class HotkeyRules
{
    private const int VkPause = 0x13;
    private const int VkScrollLock = 0x91;
    private const int VkF1 = 0x70;
    private const int VkF24 = 0x87;

    public static HotkeyModifiers FromWpf(ModifierKeys modifiers)
    {
        var result = HotkeyModifiers.None;
        if ((modifiers & ModifierKeys.Control) != 0) result |= HotkeyModifiers.Ctrl;
        if ((modifiers & ModifierKeys.Alt) != 0) result |= HotkeyModifiers.Alt;
        if ((modifiers & ModifierKeys.Shift) != 0) result |= HotkeyModifiers.Shift;
        if ((modifiers & ModifierKeys.Windows) != 0) result |= HotkeyModifiers.Win;
        return result;
    }

    /// <summary>The real key behind WPF's wrappers: Alt combinations arrive as Key.System, IME
    /// and dead keys as their own placeholders.</summary>
    public static Key RealKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key,
    };

    public static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    /// <summary>Null when the combination can be a global hotkey, otherwise a short reason.</summary>
    public static string? Check(HotkeyModifiers modifiers, int virtualKey)
    {
        if (!VirtualKeys.IsSupported(virtualKey) || VirtualKeys.IsModifierKey(virtualKey))
            return "That key cannot be used in a shortcut.";
        bool standalone = virtualKey == VirtualKeys.PrintScreen || virtualKey == VkPause || virtualKey == VkScrollLock ||
                          (virtualKey >= VkF1 && virtualKey <= VkF24);
        // A plain or Shift-only letter would fire while typing in every app.
        if (!standalone && (modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Win)) == 0)
            return "Add Ctrl, Alt or Win to this key.";
        return null;
    }

    /// <summary>Display text for the modifiers held so far, for example "Ctrl+Shift".</summary>
    public static string ModifierText(HotkeyModifiers modifiers)
    {
        var parts = new List<string>(4);
        if ((modifiers & HotkeyModifiers.Ctrl) != 0) parts.Add("Ctrl");
        if ((modifiers & HotkeyModifiers.Alt) != 0) parts.Add("Alt");
        if ((modifiers & HotkeyModifiers.Shift) != 0) parts.Add("Shift");
        if ((modifiers & HotkeyModifiers.Win) != 0) parts.Add("Win");
        return string.Join("+", parts);
    }

    /// <summary>True for a bare PrtScn, which Windows 11 may reserve for Snipping Tool.</summary>
    public static bool IsBarePrintScreen(HotkeyGesture? gesture) =>
        gesture != null && gesture.Modifiers == HotkeyModifiers.None && gesture.VirtualKey == VirtualKeys.PrintScreen;
}
