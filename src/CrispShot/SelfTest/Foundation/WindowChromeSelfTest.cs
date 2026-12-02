using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Core.Settings;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.SelfTest.Foundation;

/// <summary>
/// What a FluentWindow and a flyout window really look like on screen (DWM frame, rounded corners,
/// backdrop, caption buttons), captured from the screen rather than rendered, plus the maximised
/// bounds of a FluentWindow against the monitor work area.
/// </summary>
internal sealed class WindowChromeSelfTest : ISelfTest
{
    // A soft blue-grey behind the samples, so shadows, corners and a see-through backdrop show up.
    private static readonly Color Backdrop = Color.FromRgb(0x9A, 0xB4, 0xC8);

    public string Name => "Foundation.WindowChrome";

    // Placed directly beneath each sample window once it shows.
    private static Window? _backdrop;

    public void Run(SelfTestContext ctx)
    {
        var area = TestWindows.CentredRect(1000, 560);
        var backdrop = TestWindows.ShowSolid(ctx, area, Backdrop, topmost: false);
        _backdrop = backdrop;
        try
        {
            foreach (bool dark in new[] { true, false })
            {
                ThemeManager.SetPreference(dark);
                ctx.DoEvents();
                string theme = dark ? "dark" : "light";
                FluentSample(ctx, area, theme);
                FlyoutSample(ctx, area, theme);
            }
            Maximised(ctx);
        }
        finally
        {
            backdrop.Close();
            var pref = ctx.Services.Settings.General.Theme;
            ThemeManager.SetPreference(pref == ThemePreference.System ? (bool?)null : pref == ThemePreference.Dark);
        }
    }

    private static void FluentSample(SelfTestContext ctx, RectI area, string theme)
    {
        var body = new StackPanel { Margin = new Thickness(24, 8, 24, 24) };
        body.Children.Add(new TextBlock { Text = "Window chrome", Style = (Style)Application.Current.FindResource("SubtitleTextStyle") });
        body.Children.Add(new TextBlock { Text = "Captured from the screen: frame, corners, caption buttons.", Margin = new Thickness(0, 8, 0, 16), Style = (Style)Application.Current.FindResource("BodySecondaryTextStyle") });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Button { Content = "Save", Style = (Style)Application.Current.FindResource("AccentButtonStyle"), Margin = new Thickness(0, 0, 8, 0) });
        row.Children.Add(new Button { Content = "Cancel" });
        body.Children.Add(row);

        var window = new FluentWindow
        {
            Title = "CrispShot window test",
            Width = 520,
            Height = 280,
            Content = body,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
        };
        var requested = new RectI(area.X + 40, area.Y + 40, 520, 280);
        WindowUtil.SetBoundsPhysical(window, requested);
        try
        {
            window.Show();
            WindowUtil.SetBoundsPhysical(window, requested);
            window.Activate();
            if (_backdrop != null) TestWindows.PlaceBehind(ctx, _backdrop, window);
            ctx.DoEvents();

            // A new window is white until WPF presents its first frame, which can take a while with
            // software rendering on a VM. Wait for it, and report how long it took.
            var bounds = WindowUtil.GetBoundsPhysical(window);
            var background = ThemeManager.GetColor("WindowBackgroundBrush");
            var probe = new RectI(bounds.X + bounds.Width / 2, bounds.Y + 16, 1, 1);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool painted = ctx.WaitUntil(() => TestWindows.Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), background, 8), TimeSpan.FromSeconds(5));
            ctx.Note($"{theme}: first frame on screen after {(painted ? sw.ElapsedMilliseconds + " ms" : "more than 5 s")}.");
            ctx.PumpFor(TimeSpan.FromMilliseconds(300));

            var shot = ScreenCapturer.Capture(bounds.Inflate(24, 24));
            ctx.SaveSnapshot("window-screen-" + theme, shot);

            var titleBar = shot.GetPixel(24 + bounds.Width / 2, 24 + 16);
            var client = shot.GetPixel(24 + bounds.Width - 40, 24 + bounds.Height - 40);
            ctx.Check(TestWindows.Near(titleBar, background, 8), $"{theme}: the title bar shows the window background (got {Hex(titleBar)})");
            ctx.Check(TestWindows.Near(client, background, 8), $"{theme}: the client area shows the window background (got {Hex(client)})");
            ctx.Note($"{theme}: window bounds {bounds}, active {window.IsActive}; top-left corner pixel {Hex(shot.GetPixel(24, 24))} (backdrop {Hex(Backdrop)} means rounded corners).");
        }
        finally
        {
            window.Close();
            ctx.DoEvents();
        }
    }

    /// <summary>The toast/pin recipe from Themes/README.md section 8: borderless, transparent
    /// background, FlyoutStyle root, ApplyWindowChrome(isFlyout: true).</summary>
    private static void FlyoutSample(SelfTestContext ctx, RectI area, string theme)
    {
        var content = new StackPanel { Width = 280 };
        content.Children.Add(new TextBlock { Text = "Flyout window", Style = (Style)Application.Current.FindResource("BodyStrongTextStyle") });
        content.Children.Add(new TextBlock { Text = "Toast and pin recipe: transparent window, FlyoutStyle border.", Margin = new Thickness(0, 4, 0, 12), Style = (Style)Application.Current.FindResource("BodySecondaryTextStyle") });
        content.Children.Add(new Button { Content = "Copy", Style = (Style)Application.Current.FindResource("AccentButtonStyle"), HorizontalAlignment = HorizontalAlignment.Left });
        var root = new Border { Child = content };
        root.SetResourceReference(FrameworkElement.StyleProperty, "FlyoutStyle");

        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Background = Brushes.Transparent,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = root,
        };
        ThemeManager.ApplyWindowChrome(window, isFlyout: true);
        double scale = Monitors.Primary.Scale;
        window.Left = WindowUtil.ToDip(area.X + 620, scale);
        window.Top = WindowUtil.ToDip(area.Y + 60, scale);
        try
        {
            window.Show();
            if (_backdrop != null) TestWindows.PlaceBehind(ctx, _backdrop, window);
            ctx.DoEvents();
            ctx.PumpFor(TimeSpan.FromMilliseconds(500));

            var bounds = WindowUtil.GetBoundsPhysical(window);
            var shot = ScreenCapturer.Capture(bounds.Inflate(24, 24));
            ctx.SaveSnapshot("flyout-screen-" + theme, shot);

            // Inside the border, right of the text: the flyout background. Black there means the
            // transparent window got neither a DWM backdrop nor an opaque fallback.
            var inside = shot.GetPixel(24 + bounds.Width - 12, 24 + bounds.Height / 2);
            bool black = (inside & 0xFFFFFF) == 0 || TestWindows.Near(inside, Colors.Black, 10);
            ctx.Check(!black, $"{theme}: the flyout background is not black (got {Hex(inside)})");
            ctx.Note($"{theme}: flyout bounds {bounds}; background pixel {Hex(inside)}, top-left corner pixel {Hex(shot.GetPixel(24, 24))}.");
        }
        finally
        {
            window.Close();
            ctx.DoEvents();
        }
    }

    private static void Maximised(SelfTestContext ctx)
    {
        var window = new FluentWindow
        {
            Title = "CrispShot maximised test",
            Width = 480,
            Height = 320,
            ShowInTaskbar = false,
            Content = new TextBlock { Text = "Maximised", Margin = new Thickness(24) },
        };
        try
        {
            window.Show();
            window.WindowState = WindowState.Maximized;
            ctx.DoEvents();
            ctx.PumpFor(TimeSpan.FromMilliseconds(500));

            var monitor = WindowUtil.GetMonitor(window);
            var work = monitor.WorkArea;
            if (!(window.Template?.FindName("TitleBar", window) is FrameworkElement titleBar) ||
                !(window.Template?.FindName("ContentHost", window) is FrameworkElement contentHost))
            {
                ctx.Check(false, "the FluentWindow template has TitleBar and ContentHost parts");
                return;
            }
            var topLeft = titleBar.PointToScreen(new Point(0, 0));
            var bottomRight = contentHost.PointToScreen(new Point(contentHost.ActualWidth, contentHost.ActualHeight));
            var visible = RectI.FromLTRB((int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y), (int)Math.Round(bottomRight.X), (int)Math.Round(bottomRight.Y));
            ctx.Note($"Maximised: content {visible}, work area {work}, monitor {monitor.Bounds}.");
            ctx.Check(Math.Abs(visible.X - work.X) <= 1 && Math.Abs(visible.Y - work.Y) <= 1 &&
                      Math.Abs(visible.Right - work.Right) <= 1 && Math.Abs(visible.Bottom - work.Bottom) <= 1,
                "a maximised FluentWindow fills exactly the work area (title bar not cut off, taskbar not covered)");

            var strip = new RectI(work.Right - 400, work.Y, 400, 48);
            ctx.SaveSnapshot("window-maximised-caption", ScreenCapturer.Capture(strip));
        }
        finally
        {
            window.Close();
            ctx.DoEvents();
        }
    }

    private static string Hex(uint argb) => "#" + (argb & 0xFFFFFF).ToString("X6");

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
