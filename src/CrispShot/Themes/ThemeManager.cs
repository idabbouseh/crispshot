using System;
using System.Windows;
using System.Windows.Media;

namespace CrispShot.Themes;

public enum AppTheme { Light, Dark }

// CONTRACT STUB (see docs/PLAN.md section 6). The design-system work package replaces the bodies;
// the public signatures below are what the rest of the app calls and must not change.
public static class ThemeManager
{
    public static AppTheme Current { get; private set; } = AppTheme.Dark;

    /// <summary>The Windows accent colour (theme-appropriate shade), or the fallback token.</summary>
    public static Color Accent { get; private set; } = Color.FromRgb(0x60, 0xCD, 0xFF);

    /// <summary>Raised on the UI thread after the theme or accent changed and resources were swapped.</summary>
    public static event EventHandler? Changed;

    /// <summary>Merges the design-system resources into the application and starts following
    /// Windows light/dark + accent changes. forceDark: null = follow Windows.</summary>
    public static void Initialize(Application app, bool? forceDark = null) { }

    public static void SetPreference(bool? forceDark) { }

    /// <summary>Best-effort DWM polish for a window: dark title bar, rounded corners, and for
    /// flyouts a transient backdrop. Must be safe to call on Windows 10.</summary>
    public static void ApplyWindowChrome(Window window, bool isFlyout = false) { }

    internal static void RaiseChanged() => Changed?.Invoke(null, EventArgs.Empty);
}
