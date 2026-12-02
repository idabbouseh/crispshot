using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Imaging;
using CrispShot.Features.Editor;
using CrispShot.Features.Ocr;
using CrispShot.Features.Scrolling;
using CrispShot.Features.Toast;
using CrispShot.Native;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.SelfTest.Foundation;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Guides;

/// <summary>Shared pieces of the guide self-tests.</summary>
internal static class GuideTestKit
{
    public static GuideController Controller(SelfTestContext ctx)
    {
        var controller = GuideController.Current;
        ctx.Require(controller != null, "the guide module is initialised");
        ctx.Require(controller!.Session == null, "no guide is being recorded when the test starts");
        return controller;
    }

    /// <summary>Stands in for the Guide view: keeps what Finish hands over.</summary>
    public sealed class RecordingWorkspace : IGuideWorkspace
    {
        public Guide? Guide { get; private set; }
        public IStepContent? Content { get; private set; }

        public void Open(Guide guide, IStepContent content)
        {
            Guide = guide;
            Content = content;
        }
    }

    public static ClickMarkerAnnotation? MarkerOf(IStepContent content, GuideStep step)
    {
        string? json = content.GetAnnotationsJson(step.Id);
        return json == null ? null : AnnotationSerializer.FromJson(json).Items.OfType<ClickMarkerAnnotation>().SingleOrDefault();
    }

    public static PixelBuffer? ImageOf(IStepContent content, GuideStep step)
    {
        var png = content.GetPng(step.Id);
        if (png == null) return null;
        using var ms = new MemoryStream(png);
        return ImageCodec.Load(ms);
    }

    public static void MoveCursor(PointI p) => ScrollNative.SetCursorPos(p.X, p.Y);

    public static PointI Cursor()
    {
        User32.GetCursorPos(out POINT p);
        return new PointI(p.X, p.Y);
    }

    public const uint LeftDown = 0x0002, LeftUp = 0x0004, RightDown = 0x0008, RightUp = 0x0010;

    /// <summary>A real click through SendInput at the current pointer position.</summary>
    public static bool Click(SelfTestContext ctx, uint down, uint up)
    {
        var inputs = new[]
        {
            new INPUT { type = ScrollNative.INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = down } } },
            new INPUT { type = ScrollNative.INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = up } } },
        };
        uint sent = ScrollNative.SendInput((uint)inputs.Length, inputs, ScrollNative.InputSize);
        return sent == inputs.Length;
    }

    public static PointI CentreOnScreen(FrameworkElement element)
    {
        var p = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        return new PointI((int)Math.Round(p.X), (int)Math.Round(p.Y));
    }
}

/// <summary>
/// The session through the same handlers the shortcut and the HUD use: steps with the right image
/// size and a marker at the pointer, a normal capture turned into a step, pause, undo, notes,
/// Finish handing over to the workspace, and the fallback workspace's saved package read back.
/// </summary>
[SelfTestTimeout(120)]
internal sealed class GuideSessionSelfTest : ISelfTest
{
    public string Name => "Guide.Session";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var controller = GuideTestKit.Controller(ctx);
        var stepAction = services.FindAction(ActionIds.GuideStep);
        ctx.Require(stepAction != null, "the guide.step action exists");
        ctx.Check(stepAction!.DefaultHotkey == "Ctrl+Alt+PrintScreen", "guide.step defaults to Ctrl+Alt+PrintScreen");
        ctx.Check(services.FindAction(ActionIds.GuideStart)?.Title == "New guide", "the guide.start action is New guide");

        var savedWorkspace = services.GuideWorkspace;
        var workspace = new GuideTestKit.RecordingWorkspace();
        var toasts = services.Toasts as ToastService;
        var cursor = GuideTestKit.Cursor();
        var rect = TestWindows.CentredRect(640, 400);
        var fill = Color.FromRgb(0x2E, 0x8B, 0x57);
        var window = TestWindows.ShowSolid(ctx, rect, fill);
        Window? backdrop = null;
        try
        {
            services.GuideWorkspace = workspace;
            foreach (var t in toasts?.Open.ToList() ?? new List<ToastWindow>()) t.Close();
            ctx.Check(ctx.WaitUntil(() => TestWindows.Near(ScreenCapturer.Capture(new RectI(rect.X + 5, rect.Y + 5, 1, 1)).GetPixel(0, 0), fill),
                TimeSpan.FromSeconds(5)), "the test window painted");

            controller.Start(new GuideStartOptions { Title = "Session test", Scope = StepScope.Region, Region = rect });
            var session = controller.Session;
            ctx.Require(session != null && session.State == GuideSessionState.Running, "the session runs");
            ctx.Check(controller.Hud != null && controller.Hud.IsVisible, "the HUD shows");
            ctx.Check(!controller.CapturesClicks, "no raw input without the switch");

            // Step 1: pointer inside the region.
            var inside = new PointI(rect.X + 200, rect.Y + 150);
            GuideTestKit.MoveCursor(inside);
            stepAction.Execute();
            var s1 = session!.LastStep;
            ctx.Require(s1 != null, "the shortcut handler added a step");
            ctx.Check(s1!.ImageWidth == rect.Width && s1.ImageHeight == rect.Height, "the step image is the region (" + s1.ImageWidth + "x" + s1.ImageHeight + ")");
            ctx.Check(s1.Click == new PointI(200, 150), "the click is at the pointer, in image pixels (" + s1.Click + ")");
            ctx.Check(s1.Title == "Step 1", "a shortcut step is titled Step 1 (" + s1.Title + ")");
            var marker = GuideTestKit.MarkerOf(session.Content, s1);
            ctx.Check(marker != null && Math.Abs(marker.Center.X - 200.5) < 0.01 && Math.Abs(marker.Center.Y - 150.5) < 0.01, "a click marker sits at the pointer");
            var image = GuideTestKit.ImageOf(session.Content, s1);
            ctx.Check(image != null && image.Width == rect.Width && TestWindows.Near(image.GetPixel(20, 20), fill), "the PNG holds the region's pixels");
            ctx.Check(controller.Hud!.CountLine == "Guide · 1 step", "the HUD counts one step (" + controller.Hud.CountLine + ")");
            if (image != null) ctx.SaveSnapshot("guide-step-1", image);

            // Step 2: pointer outside the region: no marker.
            GuideTestKit.MoveCursor(new PointI(rect.X - 40, rect.Y - 40));
            var s2 = controller.StepNow();
            ctx.Check(s2 != null && s2.Click == null && session.Content.GetAnnotationsJson(s2.Id) == null, "no marker when the pointer is outside");
            ctx.Check(s2?.Title == "Step 2", "the second step is Step 2");

            // A normal capture becomes a step instead of a preview.
            int toastsBefore = toasts?.Open.Count ?? 0;
            var other = new PixelBuffer(300, 200);
            other.Fill(0xFF336699);
            services.Capture.Complete(new CaptureResult(other, CaptureKind.Region, new RectI(0, 0, 300, 200)));
            ctx.DoEvents();
            var s3 = session.LastStep;
            ctx.Check(session.StepCount == 3 && s3 != null && s3.ImageWidth == 300 && s3.ImageHeight == 200, "a region capture became step 3");
            ctx.Check((toasts?.Open.Count ?? 0) == toastsBefore, "no preview toast for it");
            GuideTestKit.MoveCursor(inside);
            // A known colour behind the HUD shows whether the HUD made it into the capture.
            var hudBounds = WindowUtil.GetBoundsPhysical(controller.Hud);
            var behind = Color.FromRgb(0xC0, 0x30, 0xC0);
            backdrop = TestWindows.ShowSolid(ctx, hudBounds.Inflate(16, 16).Intersect(Monitors.VirtualScreen), behind, topmost: false);
            services.Capture.CaptureFullScreen();
            ctx.WaitUntil(() => session.StepCount == 4, TimeSpan.FromSeconds(5));
            var s4 = session.LastStep;
            var monitor = Monitors.FromPoint(inside).Bounds;
            ctx.Check(session.StepCount == 4 && s4!.ImageWidth == monitor.Width && s4.ImageHeight == monitor.Height, "a full screen capture became step 4");
            ctx.Check(s4?.Click == new PointI(inside.X - monitor.X, inside.Y - monitor.Y), "a full screen step marks the pointer");
            var fullImage = s4 != null ? GuideTestKit.ImageOf(session.Content, s4) : null;
            if (fullImage != null && monitor.Contains(new PointI(hudBounds.X + 6, hudBounds.Y + hudBounds.Height / 2)))
            {
                uint px = fullImage.GetPixel(hudBounds.X + 6 - monitor.X, hudBounds.Y + hudBounds.Height / 2 - monitor.Y);
                // The hosted runner can stack its own windows over the backdrop, so the check is that the
                // HUD's own dark fill (#1A1A1A) is absent, not that the backdrop colour is present.
                ctx.Check(!TestWindows.Near(px, Color.FromRgb(0x1A, 0x1A, 0x1A), 12), "the HUD is not in the captured step (" + px.ToString("X8") + ")");
            }
            backdrop.Close();

            // Pause stops capture.
            controller.TogglePause();
            ctx.Check(session.State == GuideSessionState.Paused && controller.Hud.DetailLine == "Paused", "pause shows Paused");
            ctx.Check(controller.StepNow() == null && session.StepCount == 4, "no step while paused");
            ctx.Check(services.Capture.StepSink?.Invoke(new CaptureResult(other, CaptureKind.Region, new RectI(0, 0, 300, 200))) == false,
                "while paused a normal capture stays a normal capture");
            controller.TogglePause();
            ctx.Check(session.State == GuideSessionState.Running, "resume");

            // Notes and undo.
            controller.AddNote("Check the total");
            ctx.Check(session.Guide.Steps.Last().IsNote && session.Guide.Steps.Last().Title == "Check the total" && session.StepCount == 4, "a note is a text-only step");
            controller.UndoLast();
            ctx.Check(session.Guide.Steps.Count == 4, "undo removes the note");
            string lastId = session.Guide.Steps.Last().Id;
            controller.UndoLast();
            ctx.Check(session.StepCount == 3 && session.Content.GetPng(lastId) == null, "undo removes the last step and its image");
            controller.AddNote("Done");

            var finish = controller.FinishAsync();
            ctx.Require(ctx.WaitUntil(() => finish.IsCompleted, TimeSpan.FromSeconds(20)), "Finish completes");
            ctx.Check(controller.Session == null && controller.Hud == null && services.Capture.StepSink == null, "Finish ends the session, closes the HUD and stops diverting captures");
            ctx.Require(workspace.Guide != null && workspace.Content != null, "Finish hands the guide to the workspace");
            var guide = workspace.Guide!;
            ctx.Check(guide.Title == "Session test" && guide.Steps.Count == 4 && guide.Steps.Count(s => s.IsNote) == 1, "the guide has three steps and a note");
            ctx.Check(guide.Steps.Where(s => !s.IsNote).All(s => workspace.Content!.GetPng(s.Id) != null), "every step has its PNG");

            // The fallback workspace writes a package that loads back.
            var saver = new SavingGuideWorkspace(services);
            var save = saver.SaveAsync(guide, workspace.Content!);
            ctx.Require(ctx.WaitUntil(() => save.IsCompleted, TimeSpan.FromSeconds(20)), "the fallback saves");
            string? path = save.Result;
            ctx.Require(path != null && File.Exists(path), "the .crispguide file exists");
            ctx.Check(Path.GetDirectoryName(path) == saver.Folder && saver.Folder.EndsWith(Path.DirectorySeparatorChar + "Guides", StringComparison.Ordinal),
                "it is in the Guides folder of the captures folder");
            ctx.Check(toasts == null || toasts.Open.Count > 0, "a toast offers to show the file");
            using (var stream = File.OpenRead(path!))
            {
                var loaded = GuidePackage.Load(stream, out var content);
                ctx.Check(loaded.Title == guide.Title && loaded.Steps.Count == guide.Steps.Count, "GuidePackage.Load reads the guide back");
                var first = loaded.Steps[0];
                var m = GuideTestKit.MarkerOf(content, first);
                ctx.Check(m != null && Math.Abs(m.Center.X - 200.5) < 0.01, "the click marker survives the package");
                ctx.Check(content.GetPng(first.Id)?.SequenceEqual(workspace.Content!.GetPng(first.Id)!) == true, "the step PNG survives the package");
            }
        }
        finally
        {
            if (controller.Session != null) controller.FinishAsync().Wait(0);
            services.GuideWorkspace = savedWorkspace;
            GuideTestKit.MoveCursor(cursor);
            window.Close();
            backdrop?.Close();
            foreach (var t in toasts?.Open.ToList() ?? new List<ToastWindow>()) t.Close();
        }
    }
}

/// <summary>
/// Automatic click capture end to end: a test window with named controls, real clicks through
/// SendInput, one step per click titled after the control, a double-click as one step, the HUD
/// ignored, and raw input registered only while the session runs.
/// </summary>
[SelfTestTimeout(180)]
internal sealed class GuideClickCaptureSelfTest : ISelfTest
{
    public string Name => "Guide.Clicks";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var controller = GuideTestKit.Controller(ctx);
        ctx.Check(!HasMouse(), "no raw input is registered before a guide starts");
        var savedWorkspace = services.GuideWorkspace;
        var workspace = new GuideTestKit.RecordingWorkspace();
        var cursor = GuideTestKit.Cursor();

        var save = new Button { Content = "Save draft", Width = 160, Height = 36, Margin = new Thickness(0, 0, 0, 16), HorizontalAlignment = HorizontalAlignment.Left };
        var remember = new CheckBox { Content = "Remember me", Margin = new Thickness(0, 0, 0, 16), HorizontalAlignment = HorizontalAlignment.Left };
        var linkText = new TextBlock { Margin = new Thickness(0, 0, 0, 16), FontSize = 16, HorizontalAlignment = HorizontalAlignment.Left };
        linkText.Inlines.Add(new Hyperlink(new Run("Privacy policy")));
        var email = new TextBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(email, "Email address");
        var panel = new StackPanel { Margin = new Thickness(32) };
        foreach (var e in new UIElement[] { save, remember, linkText, email }) panel.Children.Add(e);
        var window = new Window
        {
            Title = "Guide click test",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            Content = panel,
            Background = Brushes.White,
        };
        var rect = TestWindows.CentredRect(WindowUtil.ToPhysical(420, Monitors.Primary.Scale), WindowUtil.ToPhysical(300, Monitors.Primary.Scale));
        WindowUtil.SetBoundsPhysical(window, rect, topmost: true);
        window.Show();
        WindowUtil.SetBoundsPhysical(window, rect, topmost: true);
        window.Activate();
        IntPtr hwnd = WindowUtil.EnsureHandle(window);
        try
        {
            services.GuideWorkspace = workspace;
            ctx.DoEvents();
            ctx.PumpFor(TimeSpan.FromMilliseconds(400));
            var bounds = WindowFinder.GetBounds(hwnd);
            controller.TreatAsForeign = h => h == hwnd;
            controller.Start(new GuideStartOptions { Title = "Clicks", CaptureClicks = true });
            var session = controller.Session!;
            ctx.Check(controller.CapturesClicks, "raw input is on while the session runs");
            var devices = GuidePairs();
            ctx.Note("Registered raw input devices: " + devices + ".");
            ctx.Check(HasMouse() && GuideRawMouse.RegisteredDevices().All(d => d.Page == 1 && d.Usage == 2), "only the mouse is registered (page 1, usage 2)");
            // Let the UI Automation warm-up finish so the first title does not depend on it.
            ctx.PumpFor(TimeSpan.FromMilliseconds(1500));

            ClickOn(ctx, controller, session, save, bounds, GuideTestKit.LeftDown, GuideTestKit.LeftUp, "Save draft", "Click **Save draft**.");
            ClickOn(ctx, controller, session, remember, bounds, GuideTestKit.LeftDown, GuideTestKit.LeftUp, "Remember me", "Select the **Remember me** check box.");
            ClickOn(ctx, controller, session, linkText, bounds, GuideTestKit.LeftDown, GuideTestKit.LeftUp, "Privacy policy", null);
            ClickOn(ctx, controller, session, email, bounds, GuideTestKit.LeftDown, GuideTestKit.LeftUp, "Email address", "Click the **Email address** field.");
            ClickOn(ctx, controller, session, save, bounds, GuideTestKit.RightDown, GuideTestKit.RightUp, "Save draft", "Right-click **Save draft**.");

            // A double-click is one step.
            int before = session.StepCount;
            var at = GuideTestKit.CentreOnScreen(save);
            GuideTestKit.MoveCursor(at);
            ctx.PumpFor(TimeSpan.FromMilliseconds(100));
            GuideTestKit.Click(ctx, GuideTestKit.LeftDown, GuideTestKit.LeftUp);
            ctx.PumpFor(TimeSpan.FromMilliseconds(80));
            GuideTestKit.Click(ctx, GuideTestKit.LeftDown, GuideTestKit.LeftUp);
            ctx.WaitUntil(() => session.StepCount > before && controller.PendingTitles == 0, TimeSpan.FromSeconds(5));
            ctx.PumpFor(TimeSpan.FromMilliseconds(600));
            ctx.WaitUntil(() => controller.PendingTitles == 0, TimeSpan.FromSeconds(5));
            ctx.Check(session.StepCount == before + 1, "a double-click is one step (" + (session.StepCount - before) + ")");
            ctx.Note("Double-click title: " + session.LastStep?.Title);
            ctx.Check(session.LastStep?.Title.StartsWith("Double-click", StringComparison.Ordinal) == true, "the step says Double-click");
            var dm = GuideTestKit.MarkerOf(session.Content, session.LastStep!);
            ctx.Check(dm?.Button == ClickMarkerButton.Double, "the marker shows a double-click");

            // Clicks on the HUD are ignored.
            before = session.StepCount;
            GuideTestKit.MoveCursor(GuideTestKit.CentreOnScreen(controller.Hud!.StatusArea));
            ctx.PumpFor(TimeSpan.FromMilliseconds(400));
            GuideTestKit.Click(ctx, GuideTestKit.LeftDown, GuideTestKit.LeftUp);
            ctx.PumpFor(TimeSpan.FromMilliseconds(800));
            ctx.Check(session.StepCount == before, "a click on the HUD is not a step");

            // Paused: unregistered, clicks ignored; resumed: registered again.
            controller.TogglePause();
            ctx.Check(!controller.CapturesClicks && !HasMouse(), "pausing removes the raw input registration");
            GuideTestKit.MoveCursor(GuideTestKit.CentreOnScreen(remember));
            ctx.PumpFor(TimeSpan.FromMilliseconds(300));
            GuideTestKit.Click(ctx, GuideTestKit.LeftDown, GuideTestKit.LeftUp);
            ctx.PumpFor(TimeSpan.FromMilliseconds(800));
            ctx.Check(session.StepCount == before, "no step from a click while paused");
            controller.TogglePause();
            ctx.Check(controller.CapturesClicks && HasMouse(), "resuming registers the mouse again");

            var finish = controller.FinishAsync();
            ctx.Require(ctx.WaitUntil(() => finish.IsCompleted, TimeSpan.FromSeconds(20)), "Finish completes");
            ctx.Check(!HasMouse(), "finishing removes the raw input registration");
            ctx.Check(workspace.Guide?.Steps.Count == 6, "the guide has six steps (" + workspace.Guide?.Steps.Count + ")");
        }
        finally
        {
            controller.TreatAsForeign = null;
            if (controller.Session != null) controller.FinishAsync().Wait(0);
            services.GuideWorkspace = savedWorkspace;
            GuideTestKit.MoveCursor(cursor);
            window.Close();
        }
    }

    private static void ClickOn(SelfTestContext ctx, GuideController controller, GuideSession session, FrameworkElement element, RectI bounds,
        uint down, uint up, string name, string? expected)
    {
        int before = session.StepCount;
        var at = GuideTestKit.CentreOnScreen(element);
        GuideTestKit.MoveCursor(at);
        ctx.PumpFor(TimeSpan.FromMilliseconds(150));
        ctx.Check(GuideTestKit.Click(ctx, down, up), name + ": SendInput sent the click");
        bool added = ctx.WaitUntil(() => session.StepCount > before, TimeSpan.FromSeconds(3));
        ctx.Check(added && session.StepCount == before + 1, name + ": one click, one step");
        ctx.WaitUntil(() => controller.PendingTitles == 0, TimeSpan.FromSeconds(8));
        var step = session.LastStep;
        if (added && step != null)
        {
            ctx.Note(name + ": " + step.Title);
            ctx.Check(step.Title.Contains("**" + name + "**"), name + ": the title names the control (" + step.Title + ")");
            // WPF exposes a Hyperlink inside a TextBlock as text at its point, so the link's wording is not checked.
            if (expected != null) ctx.Check(step.Title == expected, name + ": the title is \"" + expected + "\"");
            ctx.Check(step.ImageWidth == bounds.Width && step.ImageHeight == bounds.Height, name + ": the step shows the clicked window (" + step.ImageWidth + "x" + step.ImageHeight + ")");
            ctx.Check(step.Click == new PointI(at.X - bounds.X, at.Y - bounds.Y), name + ": the marker is where the click was");
        }
        // Past the double-click time and the rate limit before the next click.
        ctx.PumpFor(TimeSpan.FromMilliseconds(700));
    }

    private static bool HasMouse() => GuideRawMouse.RegisteredDevices().Any(d => d.Page == 1 && d.Usage == 2);

    private static string GuidePairs() => string.Join(", ", GuideRawMouse.RegisteredDevices().Select(d => d.Page + "/" + d.Usage));
}

/// <summary>The HUD and the start panel in both themes, rendered and captured from the screen,
/// and the click marker on light and dark content.</summary>
internal sealed class GuideSnapshotSelfTest : ISelfTest
{
    public string Name => "Guide.Snapshots";

    public void Run(SelfTestContext ctx)
    {
        var before = ThemeManager.Preference;
        var work = Monitors.Primary.WorkArea;
        try
        {
            foreach (bool dark in new[] { true, false })
            {
                string theme = dark ? "dark" : "light";
                ThemeManager.SetPreference(dark);
                ctx.DoEvents();
                Hud(ctx, work, theme, dark);
                StartPanel(ctx, theme);
            }
        }
        finally
        {
            ThemeManager.SetPreference(before);
        }
        Marker(ctx);
    }

    private static void Hud(SelfTestContext ctx, RectI work, string theme, bool dark)
    {
        var backdrop = FlyoutScreenshots.ShowBackdrop(ctx, new RectI(work.X, work.Y, work.Width, 160), dark);
        var hud = new GuideHud("Ctrl+Alt+PrtScn");
        try
        {
            hud.SetState(3, paused: false, capturesClicks: true, canUndo: true);
            hud.ShowOn(Monitors.Primary, excludeFromCapture: false);
            hud.Flash("3. Click Save draft.");
            ctx.DoEvents();
            var placed = WindowUtil.GetBoundsPhysical(hud);
            ctx.Check(work.Contains(placed), "the HUD is inside the work area (" + theme + ")");
            ctx.Check(hud.CountLine == "Guide · 3 steps", "the HUD counts steps (" + theme + ")");
            var fill = (((Border)hud.Visual).Background as SolidColorBrush)?.Color;
            ctx.Check(fill is Color c && c.A == 255 && c.R < 0x30 && c.G < 0x30 && c.B < 0x30, "the HUD is opaque and near-black (" + theme + ")");
            FlyoutScreenshots.CaptureShown(ctx, hud, "guide-hud-" + theme + "-screen");
            ctx.SaveSnapshot("guide-hud-" + theme, hud.Visual);
            hud.SetState(3, paused: true, capturesClicks: true, canUndo: true);
            ctx.DoEvents();
            ctx.SaveSnapshot("guide-hud-paused-" + theme, hud.Visual);
        }
        finally
        {
            hud.Close();
            backdrop.Close();
        }
    }

    private static void StartPanel(SelfTestContext ctx, string theme)
    {
        var panel = new GuideStartPanel("Ctrl+Alt+PrtScn")
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 80,
            Top = 80,
            ShowActivated = false,
        };
        try
        {
            panel.Show();
            ctx.DoEvents();
            var options = panel.Options;
            ctx.Check(!options.CaptureClicks, "automatic capture is off by default (" + theme + ")");
            ctx.Check(options.Scope == StepScope.ActiveWindow && options.Mode == GuideMode.HowTo, "defaults: active window, How-to (" + theme + ")");
            FlyoutScreenshots.CaptureShown(ctx, panel, "guide-start-panel-" + theme + "-screen");
            ctx.SaveSnapshot("guide-start-panel-" + theme, (Visual)panel.Content);
        }
        finally
        {
            panel.Close();
        }
    }

    /// <summary>The renderer's click marker: accent ring and dot, light halo, on white and black.</summary>
    private static void Marker(SelfTestContext ctx)
    {
        foreach (var (name, background) in new[] { ("white", Colors.White), ("black", Colors.Black) })
        {
            const int size = 120;
            var accent = Color.FromRgb(0x00, 0x5F, 0xB8);
            var marker = new ClickMarkerAnnotation { Center = new PointD(60.5, 60.5), Color = 0xFF005FB8 };
            var drawing = AnnotationRenderer.Render(marker, new SizeI(size, size), _ => null, out _);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, size, size));
                dc.DrawDrawing(drawing);
            }
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = ImageCodec.FromBitmapSource(bitmap);
            double r = marker.Radius;
            ctx.Check(TestWindows.Near(pixels.GetPixel(60, 60), accent, 24), "the centre dot is the accent colour (" + name + ")");
            ctx.Check(TestWindows.Near(pixels.GetPixel(60 + (int)r, 60), accent, 48), "the ring is the accent colour (" + name + ")");
            uint halo = pixels.GetPixel(60 + (int)r + 2, 60);
            ctx.Check(((halo >> 16) & 0xFF) > 170 && ((halo >> 8) & 0xFF) > 170 && (halo & 0xFF) > 170, "a light halo surrounds the ring (" + name + ", " + halo.ToString("X8") + ")");
            ctx.Check(TestWindows.Near(pixels.GetPixel(5, 5), background, 2), "nothing is drawn far from the marker (" + name + ")");
            ctx.SaveSnapshot("guide-click-marker-" + name, pixels);
        }
        var doubled = new ClickMarkerAnnotation { Center = new PointD(40, 40), Button = ClickMarkerButton.Double, Size = 2 };
        AnnotationRenderer.Render(doubled, new SizeI(80, 80), _ => null, out bool complete);
        ctx.Check(complete, "a double-click marker renders");
    }
}
