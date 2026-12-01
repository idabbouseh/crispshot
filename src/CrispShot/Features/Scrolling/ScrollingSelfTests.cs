using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Native;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.Shell;
using CrispShot.Themes;
using SelectionMode = CrispShot.Shell.SelectionMode;

namespace CrispShot.Features.Scrolling;

/// <summary>A tall deterministic page (numbered, coloured rows) under a fixed header, built the
/// same way for the on-screen test window and for the off-screen reference render.</summary>
internal static class ScrollTestPage
{
    public const double WidthDip = 480;
    public const double HeaderDip = 48;
    public const double RowDip = 40;
    public const double ViewportDip = 384;
    public const int Rows = 60;

    public static FrameworkElement Header()
    {
        var text = new TextBlock { Text = "Fixed header", FontSize = 16, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        return new Border { Height = HeaderDip, Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x3A, 0x68)), Child = text };
    }

    public static StackPanel Content()
    {
        var panel = new StackPanel { Width = WidthDip };
        for (int i = 0; i < Rows; i++)
        {
            var colour = Color.FromRgb((byte)(60 + i * 37 % 180), (byte)(90 + i * 53 % 150), (byte)(70 + i * 71 % 170));
            var grid = new Grid { Height = RowDip, Background = new SolidColorBrush(colour) };
            grid.Children.Add(new TextBlock
            {
                Text = "Row " + (i + 1),
                FontSize = 16,
                Foreground = Brushes.Black,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
            });
            // A marker at a different place in every row, so no two rows look alike.
            grid.Children.Add(new Rectangle
            {
                Width = 24,
                Height = 8 + i % 5 * 4,
                Fill = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(120 + i * 37 % 300, 0, 0, 0),
            });
            grid.Children.Add(new Rectangle { Height = 1, Fill = Brushes.Black, VerticalAlignment = VerticalAlignment.Bottom });
            panel.Children.Add(grid);
        }
        return panel;
    }

    /// <summary>Header plus the whole page, rendered off-screen at the given scale.</summary>
    public static PixelBuffer RenderReference(double scale)
    {
        var root = new StackPanel { Width = WidthDip, Background = Brushes.White };
        TextOptions.SetTextRenderingMode(root, TextRenderingMode.Grayscale);
        root.Children.Add(Header());
        root.Children.Add(Content());
        root.UseLayoutRounding = true;
        root.Measure(new Size(WidthDip, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
        int w = (int)Math.Round(WidthDip * scale), h = (int)Math.Round((HeaderDip + Rows * RowDip) * scale);
        var rtb = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(root);
        rtb.Freeze();
        return ImageCodec.FromBitmapSource(rtb);
    }
}

/// <summary>Scrolls the test window's ScrollViewer directly, for sessions that do not accept
/// synthetic input; the capture loop and the stitcher are the real ones.</summary>
internal sealed class ViewerScrollDriver : IScrollDriver
{
    private readonly ScrollViewer _viewer;
    private readonly double _stepDip;

    public ViewerScrollDriver(ScrollViewer viewer, double stepDip)
    {
        _viewer = viewer;
        _stepDip = stepDip;
    }

    public void Begin()
    {
    }

    public void Scroll() => _viewer.Dispatcher.Invoke(() => _viewer.ScrollToVerticalOffset(_viewer.VerticalOffset + _stepDip));

    public void End()
    {
    }
}

/// <summary>Runs the real scrolling capture over a generated tall page and compares the stitched
/// image with an off-screen render of the same page (PLAN 7).</summary>
[SelfTestTimeout(240)]
internal sealed class ScrollingCaptureSelfTest : ISelfTest
{
    public string Name => "Scrolling.Capture";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        ctx.Require(services.Capture.AvailableModes.Contains(SelectionMode.Scroll), "the Scroll selection mode is registered");
        ctx.Check(services.FindAction(ActionIds.CaptureScroll)?.Title == "Scrolling capture", "capture.scroll action is provided");
        ctx.Note("INPUT size " + ScrollNative.InputSize + " bytes (" + (IntPtr.Size == 8 ? "64" : "32") + "-bit process).");
        ctx.Check(ScrollNative.InputSize == (IntPtr.Size == 8 ? 40 : 28), "INPUT has the Win32 size for this architecture");

        double scale = Monitors.Primary.Scale;
        var work = Monitors.Primary.WorkArea;
        int w = WindowUtil.ToPhysical(ScrollTestPage.WidthDip, scale);
        int h = WindowUtil.ToPhysical(ScrollTestPage.HeaderDip + ScrollTestPage.ViewportDip, scale);
        var bounds = new RectI(work.X + (work.Width - w) / 2, work.Y + Math.Max(0, (work.Height - h) / 2 - h / 3), w, h);

        var viewer = new ScrollViewer
        {
            CanContentScroll = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = ScrollTestPage.Content(),
        };
        var grid = new Grid { Background = Brushes.White };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(ScrollTestPage.HeaderDip) });
        grid.RowDefinitions.Add(new RowDefinition());
        var header = ScrollTestPage.Header();
        grid.Children.Add(header);
        Grid.SetRow(viewer, 1);
        grid.Children.Add(viewer);
        TextOptions.SetTextRenderingMode(grid, TextRenderingMode.Grayscale);
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            UseLayoutRounding = true,
            Content = grid,
            Title = "Scrolling capture test page",
        };
        WindowUtil.SetBoundsPhysical(window, bounds, topmost: true);
        window.Show();
        WindowUtil.SetBoundsPhysical(window, bounds, topmost: true);
        ctx.DoEvents();
        ctx.PumpFor(TimeSpan.FromMilliseconds(400));
        User32.GetCursorPos(out POINT cursorBefore);
        try
        {
            var topLeft = grid.PointToScreen(new Point(0, 0));
            var region = new RectI((int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y), WindowUtil.ToPhysical(grid.ActualWidth, scale), WindowUtil.ToPhysical(grid.ActualHeight, scale));
            ctx.Note("Scale " + scale + ", window " + WindowUtil.GetBoundsPhysical(window) + ", capture region " + region + ".");

            var outcome = RunCapture(ctx, region, new WheelScrollDriver(region, 3));
            User32.GetCursorPos(out POINT cursorAfter);
            ctx.Check(cursorAfter.X == cursorBefore.X && cursorAfter.Y == cursorBefore.Y, "the cursor is put back after the wheel capture");
            ctx.Check(!(outcome.Reason == ScrollStopReason.Error && (outcome.Error ?? "").Contains("error 87")), "SendInput accepts the INPUT array (no error 87)");
            if (outcome.Reason == ScrollStopReason.NothingMoved || outcome.Reason == ScrollStopReason.Error)
            {
                ctx.Note("Wheel input did not scroll the page (" + outcome.Reason + (outcome.Error != null ? ": " + outcome.Error : "") +
                         "); this session may not accept synthetic input. Repeating with a direct scroll driver.");
                viewer.ScrollToTop();
                ctx.DoEvents();
                ctx.PumpFor(TimeSpan.FromMilliseconds(200));
                outcome = RunCapture(ctx, region, new ViewerScrollDriver(viewer, 144));
            }
            else ctx.Note("Wheel input scrolled the page.");

            ctx.Check(outcome.Reason == ScrollStopReason.EndOfPage, "the capture ran to the end of the page (got " + outcome.Reason + ")");
            ctx.Require(outcome.Image != null, "the capture produced an image");
            var stitched = outcome.Image!;
            var expected = ScrollTestPage.RenderReference(scale);
            ctx.SaveSnapshot("scrolling-stitched", stitched);
            ctx.SaveSnapshot("scrolling-expected", expected);
            ctx.Note("Stitched " + stitched.Width + "x" + stitched.Height + " from " + outcome.Frames + " frames in " + outcome.ElapsedMs +
                     " ms; expected " + expected.Width + "x" + expected.Height + ".");
            int slack = (int)Math.Ceiling(2 * scale);
            ctx.Check(Math.Abs(stitched.Height - expected.Height) <= slack, "stitched height matches the page height within " + slack + " px");
            int cw = Math.Min(stitched.Width, expected.Width) - WindowUtil.ToPhysical(16, scale);
            int ch = Math.Min(stitched.Height, expected.Height);
            ctx.Check(stitched.Width >= expected.Width - WindowUtil.ToPhysical(16, scale), "at most the scroll bar strip was cropped");
            if (cw > 0 && ch > 0)
            {
                var a = stitched.Crop(new RectI(0, 0, cw, ch));
                var b = expected.Crop(new RectI(0, 0, cw, ch));
                double ratio = ImageOps.CountDifferentPixels(a, b, 48) / (double)(cw * ch);
                ctx.Note("Pixels differing from the reference: " + (ratio * 100).ToString("0.00") + "%.");
                ctx.Check(ratio < 0.03, "stitched image matches the reference render (under 3% differing pixels)");
            }
            ctx.Check(!services.Capture.IsBusy, "the coordinator is no longer busy");
        }
        finally
        {
            window.Close();
        }
    }

    private static ScrollCaptureOutcome RunCapture(SelfTestContext ctx, RectI region, IScrollDriver driver)
    {
        ScrollCaptureOutcome? outcome = null;
        ScrollingFlow.Start(ctx.Services, region, driver, o => outcome = o);
        ctx.Check(ctx.Services.Capture.IsBusy, "the coordinator is busy during the capture");
        if (!ctx.WaitUntil(() => outcome != null, TimeSpan.FromSeconds(100))) ctx.Require(false, "the scrolling capture finished within 100 s");
        ctx.Note(driver.GetType().Name + ": " + outcome!.Reason + ", " + outcome.Frames + " frames.");
        return outcome;
    }
}

/// <summary>Snapshots of the progress HUD in both themes, placed next to a region.</summary>
internal sealed class ScrollHudSnapshotSelfTest : ISelfTest
{
    public string Name => "Scrolling.HudSnapshots";

    public void Run(SelfTestContext ctx)
    {
        var before = ThemeManager.Preference;
        var work = Monitors.Primary.WorkArea;
        var region = new RectI(work.X + work.Width / 4, work.Y + work.Height / 4, work.Width / 2, work.Height / 3);
        try
        {
            foreach (bool dark in new[] { true, false })
            {
                ThemeManager.SetPreference(dark);
                ctx.DoEvents();
                var hud = new ScrollHud();
                try
                {
                    hud.SetEscAvailable(true);
                    hud.SetProgress(6, 4321);
                    hud.ShowNear(region);
                    ctx.DoEvents();
                    ctx.PumpFor(TimeSpan.FromMilliseconds(200));
                    var placed = WindowUtil.GetBoundsPhysical(hud);
                    ctx.Check(!placed.IntersectsWith(region), "the HUD sits outside the region (" + (dark ? "dark" : "light") + ")");
                    ctx.Check(work.Contains(placed), "the HUD stays in the work area");
                    ctx.SaveSnapshot("scrolling-hud-" + (dark ? "dark" : "light"), hud.Card);
                }
                finally
                {
                    hud.Close();
                }
            }
        }
        finally
        {
            ThemeManager.SetPreference(before);
        }
    }
}
