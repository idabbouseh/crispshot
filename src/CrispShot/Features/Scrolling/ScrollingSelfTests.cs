using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Features.Ocr;
using CrispShot.Native;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.Shell;
using CrispShot.Themes;
using SelectionMode = CrispShot.Shell.SelectionMode;

namespace CrispShot.Features.Scrolling;

/// <summary>
/// A tall deterministic page (numbered, coloured rows) with a header, built the same way for the
/// on-screen test window and for the off-screen reference render. Plain: the header sits above
/// the scroller. Sticky: the header is drawn over the top of the scroller (content scrolls under
/// it, like a sticky web header) and a long run of rows repeats every three rows.
/// </summary>
internal sealed class ScrollTestPage
{
    public const double WidthDip = 480;
    public const double HeaderDip = 48;
    public const double RowDip = 40;
    public const double WindowHeightDip = 432;
    public const double ScrollBarDip = 12;   // the theme's overlay scroll bar
    public const int Rows = 60;
    private const int RepeatFrom = 12, RepeatTo = 42;

    public ScrollTestPage(bool sticky) => Sticky = sticky;

    public bool Sticky { get; }

    public static Color HeaderColour => Color.FromRgb(0x1F, 0x3A, 0x68);

    public FrameworkElement Header()
    {
        var text = new TextBlock { Text = Sticky ? "Sticky header" : "Fixed header", FontSize = 16, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        return new Border { Height = HeaderDip, Background = new SolidColorBrush(HeaderColour), Child = text, VerticalAlignment = VerticalAlignment.Top };
    }

    public StackPanel Content()
    {
        var panel = new StackPanel { Width = WidthDip };
        for (int i = 0; i < Rows; i++)
        {
            bool repeated = Sticky && i >= RepeatFrom && i < RepeatTo;
            int k = repeated ? (i - RepeatFrom) % 3 : i;
            var colour = repeated
                ? Color.FromRgb((byte)(200 - k * 30), (byte)(210 - k * 20), 230)
                : Color.FromRgb((byte)(60 + i * 37 % 180), (byte)(90 + i * 53 % 150), (byte)(70 + i * 71 % 170));
            var grid = new Grid { Height = RowDip, Background = new SolidColorBrush(colour) };
            grid.Children.Add(new TextBlock
            {
                Text = repeated ? "Repeated item " + (char)('A' + k) : "Row " + (i + 1),
                FontSize = 16,
                Foreground = Brushes.Black,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
            });
            // A marker at a different place in every unique row, so no two of them look alike.
            grid.Children.Add(new Rectangle
            {
                Width = 24,
                Height = 8 + k % 5 * 4,
                Fill = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(160 + k * 37 % 260, 0, 0, 0),
            });
            grid.Children.Add(new Rectangle { Height = 1, Fill = Brushes.Black, VerticalAlignment = VerticalAlignment.Bottom });
            panel.Children.Add(grid);
        }
        return panel;
    }

    /// <summary>What a perfect capture gives: the header once, then every row.</summary>
    public PixelBuffer RenderReference(double scale)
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

    /// <summary>The window's root (the capture region) and its scroller.</summary>
    public (Grid Root, ScrollViewer Viewer) BuildWindowContent()
    {
        var content = Content();
        // Sticky: the first rows start below the header, which is drawn over the scroller.
        if (Sticky) content.Margin = new Thickness(0, HeaderDip, 0, 0);
        var viewer = new ScrollViewer
        {
            CanContentScroll = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = content,
        };
        var grid = new Grid { Background = Brushes.White };
        TextOptions.SetTextRenderingMode(grid, TextRenderingMode.Grayscale);
        if (Sticky)
        {
            grid.Children.Add(viewer);
            grid.Children.Add(Header());
        }
        else
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderDip) });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.Children.Add(Header());
            Grid.SetRow(viewer, 1);
            grid.Children.Add(viewer);
        }
        return (grid, viewer);
    }
}

/// <summary>Scrolls the test window's ScrollViewer directly, for sessions that do not accept
/// synthetic input; the capture loop, the step planner and the stitcher are the real ones.</summary>
internal sealed class ViewerScrollDriver : IScrollDriver
{
    private readonly ScrollViewer _viewer;
    private readonly double _stepDip;

    public ViewerScrollDriver(ScrollViewer viewer, double stepDip)
    {
        _viewer = viewer;
        _stepDip = stepDip;
    }

    public int InitialUnits => 3;

    public bool Adaptive => true;

    public void Begin()
    {
    }

    public void Scroll(int units) => _viewer.Dispatcher.Invoke(() => _viewer.ScrollToVerticalOffset(_viewer.VerticalOffset + _stepDip * units));

    public void End()
    {
    }
}

/// <summary>Runs the real scrolling capture over generated tall pages and compares the stitched
/// images with off-screen renders of the same pages (PLAN 7).</summary>
[SelfTestTimeout(300)]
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

        RunScenario(ctx, new ScrollTestPage(sticky: false), "scrolling");
        RunScenario(ctx, new ScrollTestPage(sticky: true), "scrolling-sticky");
    }

    private static void RunScenario(SelfTestContext ctx, ScrollTestPage page, string name)
    {
        var services = ctx.Services;
        string label = page.Sticky ? "sticky header and repeated rows" : "plain page";
        double scale = Monitors.Primary.Scale;
        var work = Monitors.Primary.WorkArea;
        int w = WindowUtil.ToPhysical(ScrollTestPage.WidthDip, scale);
        int h = WindowUtil.ToPhysical(ScrollTestPage.WindowHeightDip, scale);
        var bounds = new RectI(work.X + (work.Width - w) / 2, work.Y + Math.Max(0, (work.Height - h) / 2 - h / 3), w, h);

        var (grid, viewer) = page.BuildWindowContent();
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
        var probe = new RectI(bounds.X + 4, bounds.Y + 4, 1, 1);
        ctx.Check(ctx.WaitUntil(() => Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), ScrollTestPage.HeaderColour), TimeSpan.FromSeconds(5)),
            label + ": the test page painted");
        User32.GetCursorPos(out POINT cursorBefore);
        try
        {
            var topLeft = grid.PointToScreen(new Point(0, 0));
            var region = new RectI((int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y), WindowUtil.ToPhysical(grid.ActualWidth, scale), WindowUtil.ToPhysical(grid.ActualHeight, scale));
            ctx.Note(label + ": scale " + scale + ", capture region " + region + ".");

            var outcome = RunCapture(ctx, region, new WheelScrollDriver(region, 3), label);
            User32.GetCursorPos(out POINT cursorAfter);
            ctx.Check(cursorAfter.X == cursorBefore.X && cursorAfter.Y == cursorBefore.Y, label + ": the cursor is put back after the wheel capture");
            ctx.Check(!(outcome.Reason == ScrollStopReason.Error && (outcome.Error ?? "").Contains("error 87")), label + ": SendInput accepts the INPUT array (no error 87)");
            if (outcome.Reason == ScrollStopReason.NothingMoved || outcome.Reason == ScrollStopReason.Error)
            {
                ctx.Note(label + ": wheel input did not scroll the page (" + outcome.Reason + (outcome.Error != null ? ": " + outcome.Error : "") +
                         "); this session may not accept synthetic input. Repeating with a direct scroll driver.");
                viewer.ScrollToTop();
                ctx.DoEvents();
                ctx.PumpFor(TimeSpan.FromMilliseconds(200));
                outcome = RunCapture(ctx, region, new ViewerScrollDriver(viewer, 48), label);
            }

            ctx.Check(outcome.Reason == ScrollStopReason.EndOfPage, label + ": the capture ran to the end of the page (got " + outcome.Reason + ")");
            ctx.Require(outcome.Image != null, label + ": the capture produced an image");
            var stitched = outcome.Image!;
            var expected = page.RenderReference(scale);
            ctx.SaveSnapshot(name + "-stitched", stitched);
            ctx.SaveSnapshot(name + "-expected", expected);
            double pagePx = (ScrollTestPage.Rows * ScrollTestPage.RowDip + ScrollTestPage.HeaderDip) * scale;
            ctx.Note(label + ": " + outcome.Detail + "; " + (pagePx / Math.Max(1, outcome.Frames)).ToString("0") + " px and " +
                     (outcome.ElapsedMs / Math.Max(1, outcome.Frames)) + " ms per frame (first run of this page: 41 frames, 6.3 s).");
            ctx.Check(outcome.Frames <= 20, label + ": adaptive steps keep the frame count low (" + outcome.Frames + " frames)");

            // The theme's scroll bar floats over the right 12 px of the page, so those columns
            // show its thumb in some frames; the stitcher crops them rather than stitching thumb
            // fragments. Content in a strip without a scroll bar moves with the page and is kept
            // (unit tests cover both).
            int scrollBarPx = WindowUtil.ToPhysical(ScrollTestPage.ScrollBarDip, scale);
            ctx.Note(label + ": " + outcome.CroppedColumns + " columns cropped at the right edge, inside the " + scrollBarPx +
                     " px overlay scroll bar; stitched width " + stitched.Width + " of " + region.Width + ".");
            ctx.Check(outcome.CroppedColumns <= scrollBarPx, label + ": only the scroll bar strip is cropped");

            int slack = (int)Math.Ceiling(2 * scale);
            ctx.Check(Math.Abs(stitched.Height - expected.Height) <= slack,
                label + ": stitched height " + stitched.Height + " matches the page height " + expected.Height + " within " + slack + " px");
            int cw = Math.Min(stitched.Width, expected.Width - scrollBarPx);
            int ch = Math.Min(stitched.Height, expected.Height);
            if (cw > 0 && ch > 0)
            {
                var a = stitched.Crop(new RectI(0, 0, cw, ch));
                var b = expected.Crop(new RectI(0, 0, cw, ch));
                double ratio = ImageOps.CountDifferentPixels(a, b, 48) / (double)(cw * ch);
                ctx.Note(label + ": pixels differing from the reference: " + (ratio * 100).ToString("0.00") + "%.");
                ctx.Check(ratio < 0.03, label + ": stitched image matches the reference render (under 3% differing pixels)");
            }
            ctx.Check(!services.Capture.IsBusy, label + ": the coordinator is no longer busy");
        }
        finally
        {
            window.Close();
        }
    }

    private static bool Near(uint argb, Color c) =>
        Math.Abs((int)((argb >> 16) & 0xFF) - c.R) <= 8 && Math.Abs((int)((argb >> 8) & 0xFF) - c.G) <= 8 && Math.Abs((int)(argb & 0xFF) - c.B) <= 8;

    private static ScrollCaptureOutcome RunCapture(SelfTestContext ctx, RectI region, IScrollDriver driver, string label)
    {
        ScrollCaptureOutcome? outcome = null;
        ScrollingFlow.Start(ctx.Services, region, driver, o => outcome = o);
        ctx.Check(ctx.Services.Capture.IsBusy, label + ": the coordinator is busy during the capture");
        if (!ctx.WaitUntil(() => outcome != null, TimeSpan.FromSeconds(100))) ctx.Require(false, label + ": the scrolling capture finished within 100 s");
        ctx.Note(label + ": " + driver.GetType().Name + " ended with " + outcome!.Reason + ".");
        return outcome;
    }
}

/// <summary>The progress HUD in both themes: rendered, and as captured from the screen.</summary>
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
                string theme = dark ? "dark" : "light";
                ThemeManager.SetPreference(dark);
                ctx.DoEvents();
                var backdrop = FlyoutScreenshots.ShowBackdrop(ctx, region.Inflate(0, region.Height / 2), dark);
                var hud = new ScrollHud();
                try
                {
                    hud.SetEscAvailable(true);
                    hud.SetProgress(6, 4321);
                    // Not excluded from capture here, so the screenshot shows it.
                    hud.ShowNear(region, excludeFromCapture: false);
                    ctx.DoEvents();
                    var placed = WindowUtil.GetBoundsPhysical(hud);
                    ctx.Check(!placed.IntersectsWith(region), "the HUD sits outside the region (" + theme + ")");
                    ctx.Check(work.Contains(placed), "the HUD stays in the work area (" + theme + ")");
                    FlyoutScreenshots.CaptureShown(ctx, hud, "scrolling-hud-" + theme + "-screen");
                    ctx.SaveSnapshot("scrolling-hud-" + theme, hud.Card);
                }
                finally
                {
                    hud.Close();
                    backdrop.Close();
                }
            }
        }
        finally
        {
            ThemeManager.SetPreference(before);
        }
    }
}
