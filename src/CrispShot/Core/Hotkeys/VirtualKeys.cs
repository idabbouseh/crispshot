using System;
using System.Collections.Generic;
using System.Globalization;

namespace CrispShot.Core.Hotkeys;

/// <summary>Names for the Win32 virtual-key codes that can be used in a hotkey. The canonical
/// name is what settings store; the display name is what the UI shows. Aliases include the WPF
/// and WinForms Key enum names so their ToString() parses.</summary>
public static class VirtualKeys
{
    public const int PrintScreen = 0x2C;

    private sealed class KeyName
    {
        public KeyName(int vk, string name, string display)
        {
            Vk = vk;
            Name = name;
            Display = display;
        }

        public int Vk { get; }
        public string Name { get; }
        public string Display { get; }
    }

    private static readonly Dictionary<int, KeyName> ByVk = new Dictionary<int, KeyName>();
    private static readonly Dictionary<string, int> ByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    static VirtualKeys()
    {
        Add(0x08, "Backspace", "Backspace", "Back");
        Add(0x09, "Tab", "Tab");
        Add(0x0D, "Enter", "Enter", "Return");
        Add(0x13, "Pause", "Pause");
        Add(0x1B, "Escape", "Esc", "Esc");
        Add(0x20, "Space", "Space", "Spacebar");
        Add(0x21, "PageUp", "Page Up", "PgUp", "Prior");
        Add(0x22, "PageDown", "Page Down", "PgDn", "Next");
        Add(0x23, "End", "End");
        Add(0x24, "Home", "Home");
        Add(0x25, "Left", "Left");
        Add(0x26, "Up", "Up");
        Add(0x27, "Right", "Right");
        Add(0x28, "Down", "Down");
        Add(PrintScreen, "PrintScreen", "PrtScn", "PrtScn", "PrtSc", "PrintScrn", "Print", "Snapshot");
        Add(0x2D, "Insert", "Insert", "Ins");
        Add(0x2E, "Delete", "Delete", "Del");
        for (int d = 0; d <= 9; d++)
        {
            string s = d.ToString(CultureInfo.InvariantCulture);
            Add(0x30 + d, s, s, "D" + s);
            Add(0x60 + d, "NumPad" + s, "Num " + s, "Num" + s);
        }
        for (char c = 'A'; c <= 'Z'; c++) Add(c, c.ToString(), c.ToString());
        Add(0x6A, "Multiply", "Num *", "NumMultiply");
        Add(0x6B, "Add", "Num +", "NumAdd");
        Add(0x6D, "Subtract", "Num -", "NumSubtract");
        Add(0x6E, "Decimal", "Num .", "NumDecimal");
        Add(0x6F, "Divide", "Num /", "NumDivide");
        for (int f = 1; f <= 24; f++)
        {
            string s = "F" + f.ToString(CultureInfo.InvariantCulture);
            Add(0x6F + f, s, s);
        }
        Add(0x91, "ScrollLock", "Scroll Lock", "Scroll");
        Add(0xBA, "Semicolon", ";", "OemSemicolon", "Oem1");
        Add(0xBB, "Plus", "=", "OemPlus");
        Add(0xBC, "Comma", ",", "OemComma");
        Add(0xBD, "Minus", "-", "OemMinus");
        Add(0xBE, "Period", ".", "OemPeriod");
        Add(0xBF, "Slash", "/", "OemQuestion", "Oem2");
        Add(0xC0, "Backquote", "`", "OemTilde", "Oem3");
        Add(0xDB, "OpenBracket", "[", "OemOpenBrackets", "Oem4");
        Add(0xDC, "Backslash", "\\", "OemPipe", "Oem5");
        Add(0xDD, "CloseBracket", "]", "OemCloseBrackets", "Oem6");
        Add(0xDE, "Quote", "'", "OemQuotes", "Oem7");
    }

    private static void Add(int vk, string name, string display, params string[] aliases)
    {
        var key = new KeyName(vk, name, display);
        ByVk[vk] = key;
        ByName[name] = vk;
        ByName[display] = vk;
        foreach (var a in aliases) ByName[a] = vk;
    }

    public static bool IsSupported(int vk) => ByVk.ContainsKey(vk);

    /// <summary>Shift, Ctrl, Alt (generic and left/right) and the Windows keys. A hotkey box
    /// waits for a non-modifier key before it records a gesture.</summary>
    public static bool IsModifierKey(int vk) =>
        vk == 0x10 || vk == 0x11 || vk == 0x12 || vk == 0x5B || vk == 0x5C || (vk >= 0xA0 && vk <= 0xA5);

    public static bool TryParse(string? name, out int vk)
    {
        vk = 0;
        return name != null && ByName.TryGetValue(name.Trim(), out vk);
    }

    public static string GetName(int vk) =>
        ByVk.TryGetValue(vk, out var k) ? k.Name : "0x" + vk.ToString("X2", CultureInfo.InvariantCulture);

    public static string GetDisplayName(int vk) =>
        ByVk.TryGetValue(vk, out var k) ? k.Display : "0x" + vk.ToString("X2", CultureInfo.InvariantCulture);
}
