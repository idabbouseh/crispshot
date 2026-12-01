using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CrispShot.Themes;

public enum AppTheme { Light, Dark }

/// <summary>
/// Owns the design-system resources: merges them into the application, follows the Windows
/// light/dark setting and accent colour live, and applies DWM polish to windows.
/// All members must be called on the UI thread.
/// </summary>
public static class ThemeManager
{
    private const string DictionaryRoot = "/CrispShot;component/Themes/";
    private static readonly Color DarkSurface = Color.FromRgb(0x2B, 0x2B, 0x2B);
    private static readonly Color DarkWindow = Color.FromRgb(0x20, 0x20, 0x20);
    private static readonly Color LightSurface = Color.FromRgb(0xFF, 0xFF, 0xFF);
    private static readonly Color LightWindow = Color.FromRgb(0xF3, 0xF3, 0xF3);

    private static Application? _app;
    private static bool? _preference;
    private static ResourceDictionary? _colors;
    private static DispatcherTimer? _refreshTimer;
    private static readonly List<TrackedWindow> Tracked = new();

    public static AppTheme Current { get; private set; } = AppTheme.Dark;

    /// <summary>The Windows accent colour (theme-appropriate shade), or the fallback token.</summary>
    public static Color Accent { get; private set; } = Color.FromRgb(0x60, 0xCD, 0xFF);

    /// <summary>True once Initialize has merged the resources.</summary>
    public static bool IsInitialized => _app != null;

    /// <summary>The forced theme passed to Initialize or SetPreference: null follows Windows.</summary>
    public static bool? Preference => _preference;

    /// <summary>Raised on the UI thread after the theme or accent changed and resources were swapped.</summary>
    public static event EventHandler? Changed;

    /// <summary>Merges the design-system resources into the application and starts following
    /// Windows light/dark + accent changes. forceDark: null = follow Windows.</summary>
    public static void Initialize(Application app, bool? forceDark = null)
    {
        if (app is null) throw new ArgumentNullException(nameof(app));
        if (_app != null)
        {
            SetPreference(forceDark);
            return;
        }

        _app = app;
        _preference = forceDark;

        var structure = (ResourceDictionary)Application.LoadComponent(new Uri(DictionaryRoot + "Theme.xaml", UriKind.Relative));
        var uiFont = ApplyFontFallback(structure);
        ApplyWindowTextDefaults(uiFont);

        var theme = ResolveTheme();
        var palette = AccentShades.Resolve(theme == AppTheme.Dark);
        _colors = BuildColors(theme, palette);
        Current = theme;
        Accent = palette.Accent;

        var merged = app.Resources.MergedDictionaries;
        merged.Insert(0, _colors);
        merged.Insert(1, structure);

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background, app.Dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
        _refreshTimer.Tick += (_, _) =>
        {
            _refreshTimer.Stop();
            Refresh();
        };
        try
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            app.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }
        catch (Exception ex)
        {
            // SystemEvents needs a hidden window; without it ApplyWindowChrome's message hook still
            // catches theme changes for windows that are open.
            Trace.WriteLine("ThemeManager: cannot follow system preference changes: " + ex.Message);
        }
    }

    public static void SetPreference(bool? forceDark)
    {
        _preference = forceDark;
        if (_app is null) return;
        if (!_app.Dispatcher.CheckAccess())
        {
            _app.Dispatcher.BeginInvoke(new Action(Refresh));
            return;
        }
        Refresh();
    }

    /// <summary>Best-effort DWM polish for a window: dark title bar, rounded corners, and for
    /// flyouts a transient backdrop. Must be safe to call on Windows 10.</summary>
    public static void ApplyWindowChrome(Window window, bool isFlyout = false)
    {
        if (window is null) return;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            // Not created yet: apply as soon as the HWND exists (before the first paint).
            EventHandler? handler = null;
            handler = (_, _) =>
            {
                window.SourceInitialized -= handler;
                ApplyWindowChrome(window, isFlyout);
            };
            window.SourceInitialized += handler;
            return;
        }

        var tracked = Track(window, hwnd, isFlyout);
        ApplyDwm(tracked);
    }

    /// <summary>The current colour of a brush token, e.g. GetColor("AccentBrush"), for code that cannot
    /// use resources (GDI, WinForms). Returns transparent for unknown keys.</summary>
    public static Color GetColor(string brushKey)
    {
        if (_colors != null && _colors.Contains(brushKey) && _colors[brushKey] is SolidColorBrush brush)
            return brush.Color;
        return Colors.Transparent;
    }

    internal static void RaiseChanged() => Changed?.Invoke(null, EventArgs.Empty);

    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        // Fires several times per change and not necessarily on the UI thread: debounce on the dispatcher.
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle))
            return;
        ScheduleRefresh();
    }

    private static void ScheduleRefresh()
    {
        var app = _app;
        if (app is null) return;
        app.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_refreshTimer is null) return;
            _refreshTimer.Stop();
            _refreshTimer.Start();
        }));
    }

    private static void Refresh()
    {
        var app = _app;
        if (app is null || _colors is null) return;

        var theme = ResolveTheme();
        var palette = AccentShades.Resolve(theme == AppTheme.Dark);
        if (theme == Current && palette.Accent == Accent) return;

        var colors = BuildColors(theme, palette);
        var merged = app.Resources.MergedDictionaries;
        int index = merged.IndexOf(_colors);
        if (index >= 0) merged[index] = colors;
        else merged.Insert(0, colors);
        _colors = colors;
        Current = theme;
        Accent = palette.Accent;

        foreach (var tracked in LiveWindows())
            ApplyDwm(tracked);
        RaiseChanged();
    }

    private static AppTheme ResolveTheme()
    {
        if (_preference.HasValue) return _preference.Value ? AppTheme.Dark : AppTheme.Light;
        var value = ReadDword(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme");
        return value == 0 ? AppTheme.Dark : AppTheme.Light;
    }

    internal static int? ReadDword(string subKey, string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKey);
            return key?.GetValue(name) is int v ? v : null;
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"ThemeManager: cannot read {subKey}\\{name}: {ex.Message}");
            return null;
        }
    }

    private static ResourceDictionary BuildColors(AppTheme theme, AccentShades palette)
    {
        var file = theme == AppTheme.Dark ? "Colors.Dark.xaml" : "Colors.Light.xaml";
        var dict = (ResourceDictionary)Application.LoadComponent(new Uri(DictionaryRoot + file, UriKind.Relative));
        dict["AccentBrush"] = Frozen(palette.Accent);
        dict["AccentPressedBrush"] = Frozen(ColorMath.WithAlpha(palette.Accent, 0xCC));
        dict["AccentSelectionBrush"] = Frozen(palette.Accent);
        dict["AccentTextBrush"] = Frozen(palette.AccentText);
        dict["InfoBrush"] = Frozen(palette.AccentText);
        dict["TextOnAccentBrush"] = Frozen(palette.TextOnAccent);
        dict["TextOnAccentSecondaryBrush"] = Frozen(ColorMath.WithAlpha(palette.TextOnAccent, palette.TextOnAccent == ColorMath.White ? (byte)0xB3 : (byte)0x80));
        return dict;
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    /// <summary>Segoe UI Variable is missing on Windows 10, and WPF cannot pick weights from a variable
    /// font that lacks named instances (it would fake bold). Fall back to Segoe UI in either case.</summary>
    private static FontFamily ApplyFontFallback(ResourceDictionary structure)
    {
        // Every control dictionary merges its own copy of Typography.xaml (StaticResource only sees
        // merged dictionaries), so the fallback is written into each copy before anything is realised.
        var typographies = DictionariesDefining(structure, "UiFontFamily");
        var plain = new FontFamily("Segoe UI");
        if (typographies.Count == 0) return plain;
        bool textOk = HasRealSemibold("Segoe UI Variable Text");
        bool displayOk = HasRealSemibold("Segoe UI Variable Display");
        foreach (var typography in typographies)
        {
            if (!textOk) typography["UiFontFamily"] = plain;
            if (!displayOk) typography["DisplayFontFamily"] = plain;
        }
        return typographies[0]["UiFontFamily"] as FontFamily ?? plain;
    }

    /// <summary>Every dictionary in the tree (root included) that defines the key itself.</summary>
    private static List<ResourceDictionary> DictionariesDefining(ResourceDictionary root, string key)
    {
        var found = new List<ResourceDictionary>();
        void Visit(ResourceDictionary d)
        {
            foreach (var k in d.Keys)
            {
                if (Equals(k, key))
                {
                    found.Add(d);
                    break;
                }
            }
            foreach (var child in d.MergedDictionaries) Visit(child);
        }
        Visit(root);
        return found;
    }

    private static bool HasRealSemibold(string family)
    {
        try
        {
            var typeface = new Typeface(new FontFamily(family), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            if (!typeface.TryGetGlyphTypeface(out var glyphs) || typeface.IsBoldSimulated) return false;
            foreach (var name in glyphs.Win32FamilyNames.Values)
                if (name.StartsWith("Segoe UI Variable", StringComparison.OrdinalIgnoreCase)) return true;
            foreach (var name in glyphs.FamilyNames.Values)
                if (name.StartsWith("Segoe UI Variable", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        catch (Exception ex)
        {
            Trace.WriteLine("ThemeManager: font probe failed: " + ex.Message);
            return false;
        }
    }

    /// <summary>Every Window (FluentWindow or not, including toasts and flyouts) gets the UI font at
    /// 14 px by default, so text is consistent even where a window sets no font.</summary>
    private static void ApplyWindowTextDefaults(FontFamily uiFont)
    {
        try
        {
            Control.FontFamilyProperty.OverrideMetadata(typeof(Window),
                new FrameworkPropertyMetadata(uiFont, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
            Control.FontSizeProperty.OverrideMetadata(typeof(Window),
                new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
        }
        catch (Exception ex)
        {
            // Throws if a Window was created before Initialize; windows then keep the system font.
            Trace.WriteLine("ThemeManager: cannot set window font defaults: " + ex.Message);
        }
    }

    // ----- DWM -----

    /// <summary>Without a DWM backdrop, a non-layered window with a transparent background shows
    /// black wherever nothing is drawn, such as outside the rounded FlyoutStyle border (Windows 10).
    /// Paint the window itself with the flyout colour instead.</summary>
    private static void UseOpaqueFlyoutBackground(Window window)
    {
        if (window.Background is null || (window.Background is SolidColorBrush b && b.Color.A == 0))
            window.SetResourceReference(Control.BackgroundProperty, "FlyoutBackgroundBrush");
    }

    private sealed class TrackedWindow
    {
        public TrackedWindow(Window window, IntPtr hwnd, bool isFlyout)
        {
            Window = new WeakReference<Window>(window);
            Hwnd = hwnd;
            IsFlyout = isFlyout;
        }

        public WeakReference<Window> Window { get; }
        public IntPtr Hwnd { get; }
        public bool IsFlyout { get; set; }
        public bool BackdropActive { get; set; }
        public bool PaintsTint { get; set; }
    }

    private static TrackedWindow Track(Window window, IntPtr hwnd, bool isFlyout)
    {
        foreach (var t in Tracked)
        {
            if (t.Window.TryGetTarget(out var w) && ReferenceEquals(w, window))
            {
                t.IsFlyout = isFlyout;
                return t;
            }
        }

        var tracked = new TrackedWindow(window, hwnd, isFlyout);
        Tracked.Add(tracked);
        CrispShot.Platform.FirstFrameGuard.Attach(window);
        window.Closed += (_, _) => Tracked.Remove(tracked);
        // Redundant with SystemEvents, but catches theme and accent broadcasts even if that failed.
        HwndSource.FromHwnd(hwnd)?.AddHook(WindowMessageHook);
        return tracked;
    }

    private static IEnumerable<TrackedWindow> LiveWindows()
    {
        Tracked.RemoveAll(t => !t.Window.TryGetTarget(out _));
        return Tracked.ToArray();
    }

    private static IntPtr WindowMessageHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is ThemeNative.WM_SETTINGCHANGE or ThemeNative.WM_THEMECHANGED or ThemeNative.WM_DWMCOLORIZATIONCOLORCHANGED)
            ScheduleRefresh();
        return IntPtr.Zero;
    }

    private static void ApplyDwm(TrackedWindow tracked)
    {
        if (!tracked.Window.TryGetTarget(out var window)) return;
        var hwnd = tracked.Hwnd;
        int dark = Current == AppTheme.Dark ? 1 : 0;
        if (!ThemeNative.TrySetAttribute(hwnd, ThemeNative.DWMWA_USE_IMMERSIVE_DARK_MODE, dark))
            ThemeNative.TrySetAttribute(hwnd, ThemeNative.DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, dark);
        ThemeNative.TrySetAttribute(hwnd, ThemeNative.DWMWA_WINDOW_CORNER_PREFERENCE, ThemeNative.DWMWCP_ROUND);

        if (!tracked.IsFlyout) return;

        var surface = Current == AppTheme.Dark ? DarkSurface : LightSurface;
        var border = ColorMath.Composite(GetColor("StrongStrokeBrush"), surface);
        ThemeNative.TrySetAttribute(hwnd, ThemeNative.DWMWA_BORDER_COLOR, border.R | (border.G << 8) | (border.B << 16));

        // A layered (AllowsTransparency) window never gets a DWM backdrop, and making its
        // background translucent would make it see-through, so leave those alone.
        if (window.AllowsTransparency) return;
        if (!tracked.BackdropActive)
        {
            if (!ThemeNative.TrySetAttribute(hwnd, ThemeNative.DWMWA_SYSTEMBACKDROP_TYPE, ThemeNative.DWMSBT_TRANSIENTWINDOW))
            {
                // Before Windows 11 22H2: keep the opaque FlyoutBackgroundBrush.
                UseOpaqueFlyoutBackground(window);
                return;
            }
            try
            {
                var margins = new ThemeNative.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                if (ThemeNative.DwmExtendFrameIntoClientArea(hwnd, ref margins) != 0)
                {
                    UseOpaqueFlyoutBackground(window);
                    return;
                }
                var source = HwndSource.FromHwnd(hwnd);
                if (source?.CompositionTarget != null) source.CompositionTarget.BackgroundColor = Colors.Transparent;
            }
            catch (Exception ex)
            {
                Trace.WriteLine("ThemeManager: backdrop setup failed: " + ex.Message);
                UseOpaqueFlyoutBackground(window);
                return;
            }
            tracked.BackdropActive = true;
        }

        // Tint over the acrylic so text contrast does not depend on what is behind the window.
        // A transparent window carries the tint itself and the FlyoutStyle card inside stays clear:
        // where DWM does not round the window (Windows 11 without GPU composition, some VMs), the
        // area outside the card's rounded corners then matches the card instead of showing lighter
        // squares of bare backdrop. Where DWM rounds the window, those corners are clipped anyway.
        var tint = Frozen(ColorMath.WithAlpha(surface, 0x99));
        if (tracked.PaintsTint || window.Background is null || (window.Background is SolidColorBrush b && b.Color.A == 0))
        {
            tracked.PaintsTint = true;
            window.Background = tint;
            window.Resources["FlyoutBackgroundBrush"] = Brushes.Transparent;
        }
        else window.Resources["FlyoutBackgroundBrush"] = tint;
    }
}
