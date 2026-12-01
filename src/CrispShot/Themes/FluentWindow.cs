using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace CrispShot.Themes;

/// <summary>
/// Base class for every normal app window: custom title bar (icon, title, caption buttons) drawn on
/// WindowChrome, theme-aware, rounded corners and DWM shadow. TitleBarContent lets a window place a
/// toolbar inside the title bar area (its interactive elements receive the mouse; empty space drags).
/// </summary>
public class FluentWindow : Window
{
    public static readonly DependencyProperty TitleBarContentProperty = DependencyProperty.Register(
        nameof(TitleBarContent), typeof(object), typeof(FluentWindow));

    public static readonly DependencyProperty TitleBarHeightProperty = DependencyProperty.Register(
        nameof(TitleBarHeight), typeof(double), typeof(FluentWindow),
        new FrameworkPropertyMetadata(32.0, OnTitleBarHeightChanged), v => v is double d && d >= 0 && !double.IsInfinity(d));

    public static readonly DependencyProperty ShowIconProperty = DependencyProperty.Register(
        nameof(ShowIcon), typeof(bool), typeof(FluentWindow), new FrameworkPropertyMetadata(true));

    public static readonly DependencyProperty ShowTitleProperty = DependencyProperty.Register(
        nameof(ShowTitle), typeof(bool), typeof(FluentWindow), new FrameworkPropertyMetadata(true));

    private static readonly DependencyPropertyKey ChromePaddingPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(ChromePadding), typeof(Thickness), typeof(FluentWindow), new FrameworkPropertyMetadata(default(Thickness)));

    public static readonly DependencyProperty ChromePaddingProperty = ChromePaddingPropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey EffectiveIconPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(EffectiveIcon), typeof(ImageSource), typeof(FluentWindow), new FrameworkPropertyMetadata(null));

    public static readonly DependencyProperty EffectiveIconProperty = EffectiveIconPropertyKey.DependencyProperty;

    private static BitmapDecoder? _appIconDecoder;
    private static bool _appIconLoadFailed;
    private readonly WindowChrome _chrome;

    static FluentWindow()
    {
        IconProperty.OverrideMetadata(typeof(FluentWindow), new FrameworkPropertyMetadata((d, _) => ((FluentWindow)d).UpdateEffectiveIcon()));
    }

    public FluentWindow()
    {
        // Implicit styles match the exact type only; a resource reference makes subclasses use it too.
        SetResourceReference(StyleProperty, typeof(FluentWindow));

        _chrome = new WindowChrome
        {
            CaptionHeight = TitleBarHeight,
            ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
            // A 1 px glass strip keeps the DWM shadow and (on Windows 11) the rounded corners.
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        };
        WindowChrome.SetWindowChrome(this, _chrome);

        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand,
            (_, _) => SystemCommands.MinimizeWindow(this),
            (_, e) => e.CanExecute = ResizeMode != ResizeMode.NoResize));
        CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand,
            (_, _) => SystemCommands.MaximizeWindow(this),
            (_, e) => e.CanExecute = ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip));
        CommandBindings.Add(new CommandBinding(SystemCommands.RestoreWindowCommand,
            (_, _) => SystemCommands.RestoreWindow(this),
            (_, e) => e.CanExecute = ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip));

        UpdateEffectiveIcon();
    }

    public object? TitleBarContent
    {
        get => GetValue(TitleBarContentProperty);
        set => SetValue(TitleBarContentProperty, value);
    }

    /// <summary>Height of the title bar and its drag area in DIPs (default 32; use 48 with a toolbar).</summary>
    public double TitleBarHeight
    {
        get => (double)GetValue(TitleBarHeightProperty);
        set => SetValue(TitleBarHeightProperty, value);
    }

    public bool ShowIcon
    {
        get => (bool)GetValue(ShowIconProperty);
        set => SetValue(ShowIconProperty, value);
    }

    public bool ShowTitle
    {
        get => (bool)GetValue(ShowTitleProperty);
        set => SetValue(ShowTitleProperty, value);
    }

    /// <summary>Padding that keeps a maximised window inside the monitor work area (WindowChrome
    /// windows overflow the screen by the resize border when maximised).</summary>
    public Thickness ChromePadding => (Thickness)GetValue(ChromePaddingProperty);

    /// <summary>Icon shown in the title bar: Icon, or the application icon when Icon is null.</summary>
    public ImageSource? EffectiveIcon => (ImageSource?)GetValue(EffectiveIconProperty);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ThemeManager.ApplyWindowChrome(this);
        UpdateEffectiveIcon();
        UpdateChromePadding();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        UpdateChromePadding();
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        if (WindowState == WindowState.Maximized) UpdateChromePadding();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (WindowState == WindowState.Maximized) UpdateChromePadding();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _chrome.ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness;
        UpdateEffectiveIcon();
        UpdateChromePadding();
    }

    private static void OnTitleBarHeightChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var window = (FluentWindow)d;
        window._chrome.CaptionHeight = (double)e.NewValue;
    }

    private void UpdateChromePadding()
    {
        var padding = default(Thickness);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (WindowState == WindowState.Maximized && hwnd != IntPtr.Zero)
        {
            try
            {
                var info = new ThemeNative.MONITORINFO { cbSize = Marshal.SizeOf(typeof(ThemeNative.MONITORINFO)) };
                var monitor = ThemeNative.MonitorFromWindow(hwnd, ThemeNative.MONITOR_DEFAULTTONEAREST);
                if (ThemeNative.GetWindowRect(hwnd, out var rect) && monitor != IntPtr.Zero && ThemeNative.GetMonitorInfo(monitor, ref info))
                {
                    var dpi = VisualTreeHelper.GetDpi(this);
                    var work = info.rcWork;
                    padding = new Thickness(
                        Math.Max(0, work.Left - rect.Left) / dpi.DpiScaleX,
                        Math.Max(0, work.Top - rect.Top) / dpi.DpiScaleY,
                        Math.Max(0, rect.Right - work.Right) / dpi.DpiScaleX,
                        Math.Max(0, rect.Bottom - work.Bottom) / dpi.DpiScaleY);
                }
                else
                {
                    Trace.WriteLine("FluentWindow: cannot read window or monitor bounds, error " + Marshal.GetLastWin32Error());
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("FluentWindow: maximised padding failed: " + ex.Message);
            }
        }
        if (ChromePadding != padding) SetValue(ChromePaddingPropertyKey, padding);
    }

    private void UpdateEffectiveIcon()
    {
        SetValue(EffectiveIconPropertyKey, Icon ?? AppIconFrame(VisualTreeHelper.GetDpi(this).DpiScaleX));
    }

    /// <summary>The frame of the embedded app icon that best fits 16 DIPs at the given scale.</summary>
    private static ImageSource? AppIconFrame(double scale)
    {
        if (_appIconDecoder is null && !_appIconLoadFailed)
        {
            try
            {
                _appIconDecoder = BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute),
                    BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            catch (Exception ex)
            {
                _appIconLoadFailed = true;
                Trace.WriteLine("FluentWindow: cannot load the app icon: " + ex.Message);
            }
        }
        if (_appIconDecoder is null || _appIconDecoder.Frames.Count == 0) return null;

        int wanted = (int)Math.Ceiling(16 * Math.Max(1.0, scale));
        BitmapFrame? best = null;
        foreach (var frame in _appIconDecoder.Frames)
        {
            int size = frame.PixelWidth;
            if (best is null) { best = frame; continue; }
            int bestSize = best.PixelWidth;
            bool fits = size >= wanted, bestFits = bestSize >= wanted;
            if ((fits && (!bestFits || size < bestSize)) || (!fits && !bestFits && size > bestSize)) best = frame;
        }
        return best;
    }
}
