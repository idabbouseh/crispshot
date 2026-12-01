using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrispShot.SelfTest;
using CrispShot.Themes;

namespace CrispShot.Features.Settings;

/// <summary>Helpers shared by the settings self-tests.</summary>
internal static class SettingsSelfTestSupport
{
    public static readonly (bool Dark, string Name)[] Themes = { (true, "dark"), (false, "light") };

    /// <summary>Runs <paramref name="body"/> once per theme and restores the user's preference.</summary>
    public static void ForEachTheme(SelfTestContext ctx, Action<string> body)
    {
        var previous = ThemeManager.Preference;
        try
        {
            foreach (var (dark, name) in Themes)
            {
                ThemeManager.SetPreference(dark);
                ctx.DoEvents();
                ctx.Check(ThemeManager.Current == (dark ? AppTheme.Dark : AppTheme.Light), "the " + name + " theme is applied");
                body(name);
            }
        }
        finally
        {
            ThemeManager.SetPreference(previous);
            ctx.DoEvents();
        }
    }

    /// <summary>Renders an element at its own size, including parts scrolled out of view, on the
    /// window background. RenderTargetBitmap on a child directly would shift it by its offset.</summary>
    public static BitmapSource RenderElement(FrameworkElement element)
    {
        element.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(element);
        double w = Math.Max(1, element.ActualWidth), h = Math.Max(1, element.ActualHeight);
        var rect = new Rect(0, 0, w, h);
        // A VisualBrush draws the element at its offset inside its parent, so the view box starts there.
        var offset = VisualTreeHelper.GetOffset(element);
        var viewbox = new Rect(offset.X, offset.Y, w, h);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(element.TryFindResource("WindowBackgroundBrush") as Brush, null, rect);
            dc.DrawRectangle(new VisualBrush(element)
            {
                Stretch = Stretch.Fill,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = viewbox,
            }, null, rect);
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * dpi.DpiScaleX), (int)Math.Ceiling(h * dpi.DpiScaleY),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Last-resort closer for a modal dialog of this thread that a test could not close
    /// through its API (so a broken dialog fails the test instead of hanging the run).</summary>
    public static IDisposable CloseDialogsAfter(TimeSpan delay)
    {
        uint threadId = GetCurrentThreadId();
        var cancel = new System.Threading.ManualResetEventSlim();
        var thread = new System.Threading.Thread(() =>
        {
            if (cancel.Wait(delay)) return;
            var dialogs = new List<IntPtr>();
            EnumThreadWindows(threadId, (hwnd, _) =>
            {
                var sb = new StringBuilder(64);
                if (GetClassName(hwnd, sb, sb.Capacity) > 0 && sb.ToString() == "#32770") dialogs.Add(hwnd);
                return true;
            }, IntPtr.Zero);
            foreach (var hwnd in dialogs) PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }) { IsBackground = true, Name = "SettingsSelfTestDialogCloser" };
        thread.Start();
        return new Disposer(() => cancel.Set());
    }

    /// <summary>Asks a window to close as if its close button were pressed (a dialog cancels).</summary>
    public static bool PostClose(IntPtr hwnd) => PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    public static bool IsWindowVisible(IntPtr hwnd) => IsWindowVisibleNative(hwnd);

    [DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisibleNative(IntPtr hWnd);

    private sealed class Disposer : IDisposable
    {
        private readonly Action _action;

        public Disposer(Action action) => _action = action;

        public void Dispose() => _action();
    }

    private const uint WM_CLOSE = 0x0010;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumThreadWindows(uint dwThreadId, EnumWindowsProc lpfn, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}

/// <summary>IOleWindow, to find the folder picker's window handle for a snapshot.</summary>
[ComImport, Guid("00000114-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOleWindow
{
    [PreserveSig] int GetWindow(out IntPtr phwnd);
    [PreserveSig] int ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool fEnterMode);
}
