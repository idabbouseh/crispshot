using System;

namespace CrispShot.Core.Hotkeys;

/// <summary>Hotkey modifiers. Values equal the Win32 MOD_* flags used by RegisterHotKey.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Ctrl = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>Registration state of one action's hotkey.</summary>
public enum HotkeyStatus
{
    /// <summary>No hotkey assigned.</summary>
    Unassigned,
    /// <summary>Registered with Windows and working.</summary>
    Registered,
    /// <summary>Windows refused it, usually because another app owns the combination.</summary>
    Conflict,
    /// <summary>The stored text is not a valid hotkey.</summary>
    Invalid,
}
