using System.Diagnostics;
using System.Windows.Media;
using Microsoft.Win32;

namespace CrispShot.Themes;

/// <summary>
/// The accent colours for one theme, chosen from the Windows accent palette so that the accent fill and
/// accent text both keep 4.5:1 against the window and surface colours, and text on the accent keeps
/// 4.5:1 against the fill.
/// </summary>
internal sealed class AccentShades
{
    private static readonly Color DarkFallback = Color.FromRgb(0x60, 0xCD, 0xFF);
    private static readonly Color LightFallback = Color.FromRgb(0x00, 0x5F, 0xB8);
    private static readonly Color[] DarkBackgrounds = { Color.FromRgb(0x20, 0x20, 0x20), Color.FromRgb(0x2B, 0x2B, 0x2B), Color.FromRgb(0x32, 0x32, 0x32) };
    private static readonly Color[] LightBackgrounds = { Color.FromRgb(0xF3, 0xF3, 0xF3), Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xF9, 0xF9, 0xF9) };

    private AccentShades(Color accent, Color accentText, Color textOnAccent)
    {
        Accent = accent;
        AccentText = accentText;
        TextOnAccent = textOnAccent;
    }

    public Color Accent { get; }
    public Color AccentText { get; }
    public Color TextOnAccent { get; }

    public static AccentShades Resolve(bool dark)
    {
        var palette = ReadPalette();
        Color? baseColor = palette is null ? ReadDwmAccent() : null;
        return Choose(dark, palette, baseColor);
    }

    /// <summary>Pure choice, separated from the registry so it can be reasoned about (and tested) alone.
    /// palette: the 8 AccentPalette entries, lightest first; baseColor: the DWM accent when there is no palette.</summary>
    public static AccentShades Choose(bool dark, Color[]? palette, Color? baseColor)
    {
        var backgrounds = dark ? DarkBackgrounds : LightBackgrounds;
        Color accent, accentText;
        if (palette is { Length: >= 8 })
        {
            // Windows itself uses Light2 (dark theme) and Dark1 (light theme) for accent fills.
            accent = FirstPassing(palette, dark ? new[] { 1, 2, 0 } : new[] { 4, 5, 6 }, backgrounds)
                     ?? ColorMath.EnsureContrast(palette[dark ? 1 : 4], 4.5, dark, backgrounds);
            accentText = FirstPassing(palette, dark ? new[] { 0, 1 } : new[] { 5, 6, 4 }, backgrounds)
                         ?? ColorMath.EnsureContrast(palette[dark ? 0 : 5], 4.5, dark, backgrounds);
        }
        else if (baseColor.HasValue)
        {
            accent = ColorMath.EnsureContrast(baseColor.Value, 4.5, dark, backgrounds);
            accentText = ColorMath.EnsureContrast(ColorMath.Mix(accent, dark ? ColorMath.White : ColorMath.Black, 0.25), 4.5, dark, backgrounds);
        }
        else
        {
            accent = dark ? DarkFallback : LightFallback;
            accentText = dark ? Color.FromRgb(0x99, 0xEB, 0xFF) : Color.FromRgb(0x00, 0x3E, 0x92);
        }

        var textOnAccent = ColorMath.TextOn(accent, dark ? ColorMath.Black : ColorMath.White);
        return new AccentShades(accent, accentText, textOnAccent);
    }

    private static Color? FirstPassing(Color[] palette, int[] order, Color[] backgrounds)
    {
        foreach (int i in order)
            if (ColorMath.Passes(palette[i], 4.5, backgrounds)) return palette[i];
        return null;
    }

    private static Color[]? ReadPalette()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            if (key?.GetValue("AccentPalette") is not byte[] bytes || bytes.Length < 32) return null;
            var colors = new Color[8];
            for (int i = 0; i < 8; i++)
                colors[i] = Color.FromRgb(bytes[i * 4], bytes[i * 4 + 1], bytes[i * 4 + 2]); // RGBA
            return colors;
        }
        catch (System.Exception ex)
        {
            Trace.WriteLine("ThemeManager: cannot read AccentPalette: " + ex.Message);
            return null;
        }
    }

    private static Color? ReadDwmAccent()
    {
        var value = ThemeManager.ReadDword(@"Software\Microsoft\Windows\DWM", "AccentColor");
        if (value is null) return null;
        uint abgr = unchecked((uint)value.Value);
        return Color.FromRgb((byte)(abgr & 0xFF), (byte)((abgr >> 8) & 0xFF), (byte)((abgr >> 16) & 0xFF));
    }
}
