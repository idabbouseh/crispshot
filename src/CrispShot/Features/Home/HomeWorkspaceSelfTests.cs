using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;
using CrispShot.Features.Editor;
using CrispShot.Features.Settings;
using CrispShot.Features.Toast;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.SelfTest.Foundation;
using CrispShot.Shell;

namespace CrispShot.Features.Home;

/// <summary>"After a capture": Open in CrispShot loads the capture into the main window with no
/// toast; Show a preview shows the toast, and clicking its preview loads it into the main window.
/// A quick capture never opens the window.</summary>
[SelfTestTimeout(90)]
internal sealed class HomeAfterCaptureSelfTest : ISelfTest
{
    public string Name => "Home.AfterCapture";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var ui = HomeTestKit.Ui(ctx);
        var toasts = services.Toasts as ToastService;
        ctx.Require(toasts != null, "the toast service is installed");
        var capture = services.Settings.Capture;
        var (oldAfter, oldToast) = (capture.AfterCapture, capture.ShowToast);
        var added = new List<WorkspaceItem>();
        try
        {
            capture.ShowToast = true;
            capture.AfterCapture = AfterCapture.OpenInApp;
            services.Settings.General.CloseToTrayHintShown = true;
            HomeTestKit.Close(ctx, ui);
            foreach (var t in toasts!.Open.ToList()) t.Close();
            ctx.DoEvents();

            var image = EditorTestKit.Screenshot(640, 400, seed: 11);
            var result = new CaptureResult(image, CaptureKind.Region, new RectI(0, 0, 640, 400));
            services.Capture.Complete(result);
            ctx.DoEvents();
            var item = ui.Workspace.Current;
            if (item != null) added.Add(item);
            ctx.Check(ui.Window != null && ui.Window.IsVisible, "a finished capture opens the main window");
            ctx.Check(item?.Session != null && ImageOps.ImagesEqual(item.Session.Controller.Image, image), "the capture is loaded, ready to mark up");
            ctx.Check(ui.Window?.Editor.Session == item?.Session, "the editor pane shows it");
            ctx.Check(toasts.Open.Count == 0, "no preview toast in Open in " + AppInfo.Name + " mode");
            var pasted = ClipboardService.GetImage();
            ctx.Check(pasted != null && ImageOps.ImagesEqual(pasted, image), "the capture is still copied to the clipboard");
            ctx.Require(ctx.WaitUntil(() => item?.FilePath != null, TimeSpan.FromSeconds(10)), "the capture is still saved, and the item learns its file");
            ctx.Check(File.Exists(item!.FilePath!), "the saved file exists");

            ctx.Check(!CaptureCoordinator.OpensWindow(capture, openEditor: false, quick: true), "a quick capture never opens the window");
            ctx.Check(CaptureCoordinator.OpensWindow(capture, openEditor: false, quick: false), "a normal capture opens it in this mode");

            capture.AfterCapture = AfterCapture.ShowPreview;
            ctx.Check(!CaptureCoordinator.OpensWindow(capture, openEditor: false, quick: false), "in preview mode a capture does not open the window");
            HomeTestKit.Close(ctx, ui);
            var second = EditorTestKit.Screenshot(500, 300, seed: 12);
            services.Capture.Complete(new CaptureResult(second, CaptureKind.Region, new RectI(0, 0, 500, 300)));
            ctx.DoEvents();
            ctx.Check(ui.Window == null, "in preview mode the window stays closed");
            ctx.Require(toasts.Open.Count == 1, "in preview mode the toast appears");
            toasts.Open[0].ClickPreview();
            ctx.DoEvents();
            var fromToast = ui.Workspace.Current;
            if (fromToast != null) added.Add(fromToast);
            ctx.Check(ui.Window != null && ui.Window.IsVisible && fromToast?.Session != null && ImageOps.ImagesEqual(fromToast.Session.Controller.Image, second),
                "clicking the preview loads the capture into the main window");
        }
        finally
        {
            capture.AfterCapture = oldAfter;
            capture.ShowToast = oldToast;
            foreach (var t in toasts!.Open.ToList()) t.Close();
            foreach (var i in added) ui.Workspace.Remove(i);
            HomeTestKit.Close(ctx, ui);
        }
    }
}

/// <summary>Capture sessions: item A is marked up, item B arrives, A's file holds the markup and A
/// stays editable; back on A the annotation can be changed and undone. Eviction flattens the
/// oldest item to its file. Nothing but the flattened images reaches the disk.</summary>
[SelfTestTimeout(120)]
internal sealed class HomeSessionsSelfTest : ISelfTest
{
    public string Name => "Home.Sessions";

    public void Run(SelfTestContext ctx)
    {
        var ui = HomeTestKit.Ui(ctx);
        var ws = ui.Workspace;
        string dir = Path.Combine(ctx.WorkDir, "sessions");
        Directory.CreateDirectory(dir);
        var added = new List<WorkspaceItem>();
        int oldMax = ws.MaxItems;
        try
        {
            string pathA = Path.Combine(dir, "A.png"), pathB = Path.Combine(dir, "B.png");
            var imageA = EditorTestKit.Screenshot(600, 400, seed: 21);
            ImageCodec.SavePng(imageA, pathA);
            ImageCodec.SavePng(EditorTestKit.Screenshot(600, 400, seed: 22), pathB);
            var before = Snapshot(dir).Concat(Snapshot(Paths.TempDir)).ToList();

            var a = ws.AddImage(imageA.Clone(), pathA);
            added.Add(a);
            ui.Show();
            ctx.DoEvents();
            var redact = new RedactAnnotation { Rect = new RectD(220, 60, 200, 80), Mode = RedactMode.Solid, Color = AnnotationMetrics.Black };
            a.Session!.Controller.Add(redact);
            var thumbBefore = a.Thumbnail;

            var b = ws.AddImage(ImageCodec.Load(pathB), pathB);
            added.Add(b);
            ctx.DoEvents();
            ctx.Check(ws.Current == b && ui.Window!.Editor.Session == b.Session, "the new item is shown");
            ctx.Require(a.Writing.Wait(TimeSpan.FromSeconds(10)), "A's file is written when the user switches away");
            var onDisk = ImageCodec.Load(pathA);
            var area = new RectI(230, 70, 180, 60);
            ctx.Check(EditorTestKit.Changed(imageA, onDisk, area) > 9000 && (onDisk.GetPixel(300, 100) & 0xFFFFFF) == 0x1B1B1B,
                "A's file on disk contains the redaction (it is final on disk)");
            ctx.Check(EditorTestKit.Changed(imageA, onDisk, new RectI(0, 300, 600, 100)) == 0, "the rest of A's file is unchanged");
            ctx.Check(a.Session != null && a.Session.Controller.Document.Items.Count == 1, "A keeps its annotation in memory");
            ctx.Check(!ReferenceEquals(a.Thumbnail, thumbBefore), "A's thumbnail was redrawn with the markup");

            ws.Select(a);
            ctx.DoEvents();
            ctx.Check(ui.Window!.Editor.Session == a.Session, "back on A, the editor shows A");
            var c = a.Session!.Controller;
            c.Select(redact.Id);
            ctx.Check(c.Selected == redact, "A's annotation can be selected again");
            c.SetColor(AnnotationMetrics.Red);
            ctx.Check((((RedactAnnotation)c.Document.Find(redact.Id)!).Color & 0xFFFFFF) == (AnnotationMetrics.Red & 0xFFFFFF), "and changed");
            c.Undo();
            ctx.Check(c.Stack.CanUndo, "A's undo history survived the switch");

            var after = Snapshot(dir).Concat(Snapshot(Paths.TempDir)).ToList();
            var created = after.Except(before, StringComparer.OrdinalIgnoreCase).ToList();
            ctx.Check(created.Count == 0, "no base image, sidecar or temp file was written (" + string.Join(", ", created.Select(Path.GetFileName)) + ")");

            // ---- eviction
            ws.MaxItems = 2;
            string pathC = Path.Combine(dir, "C.png");
            ImageCodec.SavePng(EditorTestKit.Screenshot(400, 300, seed: 23), pathC);
            b.Session!.Controller.Add(new StepAnnotation { Center = new PointD(100, 100) });
            var cItem = ws.AddImage(ImageCodec.Load(pathC), pathC);
            added.Add(cItem);
            ctx.DoEvents();
            ctx.Check(b.Session == null && a.Session != null && cItem.Session != null, "over the budget the least recently used item (B) is evicted");
            ctx.Require(b.Writing.Wait(TimeSpan.FromSeconds(10)), "the evicted item is written");
            ctx.Check(EditorTestKit.Changed(ImageCodec.Load(pathB), EditorTestKit.Screenshot(600, 400, seed: 22), new RectI(80, 80, 40, 40)) > 300,
                "the evicted item was flattened to its file with its markup");
            ctx.Check(ws.Items.Contains(b), "the evicted item stays in the Recent row");
            ws.MaxItems = oldMax;
            ws.Select(b);
            ctx.Check(b.Session != null && b.Session.Controller.Document.Items.Count == 0, "opening it again loads the flattened file as a plain image");
        }
        finally
        {
            ws.MaxItems = oldMax;
            foreach (var i in added) ws.Remove(i);
            HomeTestKit.Close(ctx, ui);
        }
    }

    private static IEnumerable<string> Snapshot(string dir) =>
        Directory.Exists(dir) ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories) : new string[0];
}

/// <summary>Keys: Enter copies and minimises, Esc minimises, tool keys work only in the editor pane
/// and never while typing.</summary>
[SelfTestTimeout(60)]
internal sealed class HomeKeysSelfTest : ISelfTest
{
    public string Name => "Home.Keys";

    public void Run(SelfTestContext ctx)
    {
        var ui = HomeTestKit.Ui(ctx);
        var editor = ctx.Services.Settings.Editor;
        bool oldClose = editor.CloseAfterCopy;
        var item = ui.Workspace.AddImage(EditorTestKit.Screenshot(500, 320, seed: 31), null);
        try
        {
            editor.CloseAfterCopy = true;
            ui.Show();
            ctx.DoEvents();
            var window = ui.Window!;
            var view = window.Editor;
            var c = item.Session!.Controller;
            c.Add(new ArrowAnnotation { Start = new PointD(20, 20), End = new PointD(200, 150) });
            c.Select(0);
            c.SetTool(EditorTool.Arrow);

            // A tool key with focus in the sidebar does nothing.
            var sidebarButton = window.Tiles.First();
            Press(ctx, sidebarButton, Key.R);
            ctx.Check(c.Tool == EditorTool.Arrow, "the R key in the sidebar does not switch tools");
            // ...in the editor pane it does.
            Press(ctx, item.Session.Surface, Key.R);
            ctx.Check(c.Tool == EditorTool.Rectangle, "the R key on the canvas picks the rectangle tool");
            c.SetTool(EditorTool.Arrow);
            // ...and never while typing.
            var hex = FindHexBox(view);
            if (hex != null)
            {
                hex.Focus();
                Press(ctx, hex, Key.R);
                ctx.Check(c.Tool == EditorTool.Arrow, "the R key does not switch tools while typing a colour");
            }
            else ctx.Check(false, "the colour box was found");

            item.Session.Surface.Focus();
            Press(ctx, item.Session.Surface, Key.Enter);
            var pasted = ClipboardService.GetImage();
            ctx.Check(pasted != null && ImageOps.ImagesEqual(pasted, item.Session.Export()), "Enter copies the marked-up image");
            ctx.Check(window.WindowState == WindowState.Minimized, "with Minimise after copy, Enter then minimises the window");

            window.BringToFront();
            ctx.DoEvents();
            ctx.Check(window.WindowState == WindowState.Normal, "the window comes back");
            Press(ctx, item.Session.Surface, Key.Escape);
            ctx.Check(window.WindowState == WindowState.Minimized, "Esc minimises the window");
            window.BringToFront();
            ctx.DoEvents();
        }
        finally
        {
            editor.CloseAfterCopy = oldClose;
            ui.Workspace.Remove(item);
            HomeTestKit.Close(ctx, ui);
        }
    }

    private static System.Windows.Controls.TextBox? FindHexBox(EditorView view) => view.FindName("HexBox") as System.Windows.Controls.TextBox;

    /// <summary>Raises the key the way the keyboard does (preview, then bubbling) on an element.</summary>
    private static void Press(SelfTestContext ctx, UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target);
        if (source == null) return;
        var preview = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(preview);
        if (!preview.Handled)
        {
            var down = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent };
            target.RaiseEvent(down);
        }
        ctx.DoEvents();
    }
}

/// <summary>The menu on the open capture: Copy, Save as, Pin, Show in folder, a separator and
/// Delete, in that order, with their shortcuts; Show in folder only for a saved capture. Delete
/// removes the file and the Recent entry and shows the next capture.</summary>
[SelfTestTimeout(60)]
internal sealed class HomeCaptureMenuSelfTest : ISelfTest
{
    public string Name => "Home.CaptureMenu";

    public void Run(SelfTestContext ctx)
    {
        var ui = HomeTestKit.Ui(ctx);
        var unsaved = ui.Workspace.AddImage(EditorTestKit.Screenshot(400, 260, seed: 41), null);
        string file = Path.Combine(ctx.WorkDir, "capture-menu.png");
        ImageCodec.Save(EditorTestKit.Screenshot(420, 280, seed: 42), file, 90);
        WorkspaceItem? saved = null;
        try
        {
            ui.Show();
            ctx.DoEvents();
            var window = ui.Window!;
            ctx.Check(window.Editor.ImageMenuProvider != null, "right-clicking the image opens the capture menu");

            var menu = window.CaptureMenu();
            ctx.Require(menu != null, "an open capture has a menu");
            Expect(ctx, menu!, showInFolder: false, "an unsaved capture");

            saved = ui.Workspace.AddImage(ImageCodec.Load(file), file, ownsFile: false);
            ctx.DoEvents();
            menu = window.CaptureMenu();
            ctx.Require(menu != null, "a saved capture has a menu");
            Expect(ctx, menu!, showInFolder: true, "a saved capture");

            var delete = menu!.Items.OfType<MenuItem>().Last();
            delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            ctx.DoEvents();
            ctx.Check(!File.Exists(file), "Delete removes the file");
            ctx.Check(!ui.Workspace.Items.Contains(saved), "Delete removes the Recent entry");
            ctx.Check(!window.RecentEntries().Any(e => string.Equals(e.Path, file, StringComparison.OrdinalIgnoreCase)), "the deleted file is not in Recent");
            ctx.Check(ReferenceEquals(ui.Workspace.Current, unsaved) && window.Editor.Session == unsaved.Session, "the next capture is shown");
            saved = null;
        }
        finally
        {
            if (saved != null) ui.Workspace.Remove(saved);
            ui.Workspace.Remove(unsaved);
            HomeTestKit.Close(ctx, ui);
        }
    }

    private static void Expect(SelfTestContext ctx, ContextMenu menu, bool showInFolder, string what)
    {
        var items = menu.Items.Cast<object>().ToList();
        string[] headers = { "Copy", "Save as\u2026", "Pin", "Show in folder", "", "Delete" };
        bool[] enabled = { true, true, true, showInFolder, true, true };
        string[] gestures = { "Ctrl+C", "Ctrl+Shift+S", "", "", "", "" };
        ctx.Check(items.Count == headers.Length, what + ": the menu has six items (" + items.Count + ")");
        for (int i = 0; i < Math.Min(items.Count, headers.Length); i++)
        {
            if (headers[i].Length == 0)
            {
                ctx.Check(items[i] is Separator, what + ": item " + (i + 1) + " is a separator");
                continue;
            }
            var mi = items[i] as MenuItem;
            ctx.Check(mi != null && (string)mi.Header == headers[i], what + ": item " + (i + 1) + " is " + headers[i]);
            if (mi == null) continue;
            ctx.Check(mi.IsEnabled == enabled[i], what + ": " + headers[i] + (enabled[i] ? " is enabled" : " is disabled"));
            ctx.Check((mi.InputGestureText ?? "") == gestures[i], what + ": " + headers[i] + " shows the shortcut '" + gestures[i] + "'");
        }
    }
}

/// <summary>Takeover: the handover request over the single-instance channel, and the handler that
/// makes a running copy begin a clean exit (refused while recording). No second process runs.</summary>
internal sealed class HomeHandoverSelfTest : ISelfTest
{
    public string Name => "Home.Handover";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        int exits = 0;
        ctx.Check(AppHost.HandleHandover(services, () => exits++), "an idle copy accepts the handover");
        ctx.PumpFor(TimeSpan.FromMilliseconds(200));
        ctx.Check(exits == 1, "accepting schedules the exit");

        services.Tray.SetRecording(true, null);
        try
        {
            ctx.Check(!AppHost.HandleHandover(services, () => exits++), "a copy that is recording refuses");
            ctx.PumpFor(TimeSpan.FromMilliseconds(200));
            ctx.Check(exits == 1, "and does not exit");
        }
        finally
        {
            services.Tray.SetRecording(false, null);
        }

        string name = AppInfo.Name + ".SelfTest.Ipc." + Guid.NewGuid().ToString("N");
        bool asked = false;
        using (SingleInstance.CreateListener(name, _ => { }, () => { asked = true; return true; }))
        {
            var reply = SingleInstance.RequestHandover(SingleInstance.FindRunning(name));
            ctx.Check(asked && reply == HandoverReply.Accepted, "the request travels over the channel and the answer comes back (" + reply + ")");
        }
        using (SingleInstance.CreateListener(name, _ => { }, () => false))
            ctx.Check(SingleInstance.RequestHandover(SingleInstance.FindRunning(name)) == HandoverReply.Refused, "a refusal comes back as Refused");
        using (SingleInstance.CreateListener(name, _ => { }, null))
            ctx.Check(SingleInstance.RequestHandover(SingleInstance.FindRunning(name)) == HandoverReply.NotUnderstood,
                "a copy that does not know the request (as before 0.3) answers NotUnderstood");
        ctx.Check(SingleInstance.FindRunning(name) == IntPtr.Zero, "the test listener is gone");
    }
}

/// <summary>A Recent row wider than the window: its horizontal scroll bar shows, whole and inside
/// the window, under the thumbnails, in both themes and at the minimum size; the mouse wheel
/// (and Shift+wheel) scrolls the row sideways, and a row that fits leaves the wheel alone.</summary>
[SelfTestTimeout(120)]
internal sealed class HomeRecentScrollSelfTest : ISelfTest
{
    public string Name => "Home.RecentScroll";

    public void Run(SelfTestContext ctx)
    {
        var ui = HomeTestKit.Ui(ctx);
        string captures = Path.Combine(ctx.WorkDir, "recent-scroll");
        Directory.CreateDirectory(captures);
        var start = DateTime.UtcNow.AddHours(-1);
        for (int i = 0; i < 8; i++)
        {
            var image = new PixelBuffer(640, 360);
            image.Fill(0xFF000000u | (uint)(0x304050 + i * 0x0A0B0C));
            string path = Path.Combine(captures, "Wide " + i.ToString("00") + ".png");
            ImageCodec.SavePng(image, path);
            File.SetLastWriteTimeUtc(path, start.AddMinutes(i));
        }
        var area = TestWindows.CentredRect(1240, 860);
        Window? backdrop = null;
        try
        {
            backdrop = TestWindows.ShowSolid(ctx, area, HomeTestKit.Backdrop, topmost: false);
            HomeTestKit.Close(ctx, ui);
            using (HomeTestKit.UseCapturesFolder(ctx, captures))
            {
                ui.Workspace.Select(null);
                var window = HomeTestKit.Open(ctx, ui, new PointI(area.X + 70, area.Y + 70));
                int loads = window.RecentLoads;
                window.RefreshRecent();
                ctx.Require(ctx.WaitUntil(() => window.RecentLoads > loads && window.RecentItems.Count >= 8, TimeSpan.FromSeconds(10)), "the 8 captures load into Recent");
                ctx.PumpFor(TimeSpan.FromMilliseconds(300));

                SettingsSelfTestSupport.ForEachTheme(ctx, theme =>
                {
                    ctx.PumpFor(TimeSpan.FromMilliseconds(200));
                    CheckBar(ctx, window, "default size, " + theme);
                });
                CheckWheel(ctx, window);

                double width = window.Width, height = window.Height;
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                ctx.PumpFor(TimeSpan.FromMilliseconds(300));
                CheckBar(ctx, window, "minimum size");
                ctx.SaveSnapshot("home-recent-scroll-minimum", ScreenCapturer.Capture(WindowUtil.GetBoundsPhysical(window)));

                window.Width = width;
                window.Height = height;
                foreach (var f in Directory.GetFiles(captures).OrderBy(f => f).Skip(1)) File.Delete(f);
                loads = window.RecentLoads;
                window.RefreshRecent();
                ctx.Require(ctx.WaitUntil(() => window.RecentLoads > loads && window.RecentItems.Count(b => ((RecentEntry)b.Tag).Item == null) == 1, TimeSpan.FromSeconds(10)),
                    "one capture from the folder is left in Recent");
                ctx.PumpFor(TimeSpan.FromMilliseconds(300));
                // Items another test left in this run's workspace could still fill the row.
                if (window.RecentScroll.ScrollableWidth <= 0)
                {
                    var fits = Wheel(-120);
                    window.RecentRow.RaiseEvent(fits);
                    ctx.Check(!fits.Handled, "when the row fits, the wheel is left for others");
                }
            }
        }
        finally
        {
            HomeTestKit.Close(ctx, ui);
            backdrop?.Close();
            ctx.DoEvents();
        }
    }

    private static void CheckBar(SelfTestContext ctx, HomeWindow window, string state)
    {
        var scroll = window.RecentScroll;
        ctx.Check(scroll.ScrollableWidth > 0, "the Recent row overflows the window (" + state + ", scrollable " + scroll.ScrollableWidth + ")");
        var bar = scroll.Template?.FindName("PART_HorizontalScrollBar", scroll) as ScrollBar;
        ctx.Require(bar != null, "the Recent row has a horizontal scroll bar part");
        ctx.Check(scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible && bar!.IsVisible, "the horizontal scroll bar is shown (" + state + ")");
        ctx.Check(bar!.ActualHeight > 0 && bar.ActualWidth > 0, "the scroll bar has a size (" + state + ", " + bar.ActualWidth + " x " + bar.ActualHeight + ")");
        var thumb = bar.Template?.FindName("Thumb", bar) as Thumb;
        ctx.Check(thumb != null && thumb.IsVisible && !bar.IsMouseOver && thumb.ActualHeight >= 8,
            "the thumb is clearly visible without hover (" + state + ", " + thumb?.ActualHeight + " px)");
        var root = (FrameworkElement)window.Content;
        var bounds = bar.TransformToAncestor(root).TransformBounds(new Rect(bar.RenderSize));
        var client = new Rect(root.RenderSize);
        ctx.Check(client.Contains(bounds.TopLeft) && client.Contains(bounds.BottomRight),
            "the scroll bar lies inside the window (" + state + ", bar " + bounds + ", client " + client + ")");
        var row = window.RecentRow;
        var rowBounds = row.TransformToAncestor(root).TransformBounds(new Rect(new Size(Math.Min(row.ActualWidth, scroll.ViewportWidth), row.ActualHeight)));
        ctx.Check(bounds.Top >= rowBounds.Bottom - 0.5, "the scroll bar sits under the thumbnails, not over them (" + state + ")");
    }

    private static void CheckWheel(SelfTestContext ctx, HomeWindow window)
    {
        var scroll = window.RecentScroll;
        scroll.ScrollToHorizontalOffset(0);
        ctx.DoEvents();
        var down = Wheel(-120);
        window.RecentRow.RaiseEvent(down);
        ctx.DoEvents();
        double first = scroll.HorizontalOffset;
        ctx.Check(down.Handled, "the wheel over a row that can scroll is handled");
        ctx.Check(first > 0, "wheel down scrolls the Recent row to the right (offset " + first + ")");
        double thumb = window.RecentItems[0].ActualWidth;
        ctx.Check(first >= thumb * 0.5 && first <= thumb * 2.5, "one notch moves about one thumbnail (" + first + " px, thumbnail " + thumb + " px)");
        window.RecentRow.RaiseEvent(Wheel(120));
        ctx.DoEvents();
        ctx.Check(scroll.HorizontalOffset < first, "wheel up scrolls it back to the left");
        // Shift+wheel is read the same way: the handler does not depend on the modifier keys.
        scroll.ScrollToHorizontalOffset(0);
        ctx.DoEvents();
        for (int i = 0; i < 50; i++) window.RecentRow.RaiseEvent(Wheel(-120));
        ctx.DoEvents();
        ctx.Check(Math.Abs(scroll.HorizontalOffset - scroll.ScrollableWidth) < 1, "the wheel stops at the end of the row");
        scroll.ScrollToHorizontalOffset(0);
        ctx.DoEvents();
    }

    private static MouseWheelEventArgs Wheel(int delta) =>
        new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
}
