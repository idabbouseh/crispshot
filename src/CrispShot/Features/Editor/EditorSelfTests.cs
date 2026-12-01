using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;
using CrispShot.Features.Home;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.Themes;

namespace CrispShot.Features.Editor;

/// <summary>The editor as the tests drive it: the main window, its editor view and the item shown.</summary>
internal sealed class EditorHarness
{
    public EditorHarness(HomeUi ui, WorkspaceItem item)
    {
        Ui = ui;
        Item = item;
    }

    public HomeUi Ui { get; }
    public WorkspaceItem Item { get; }
    public HomeWindow Window => Ui.Window!;
    public EditorView View => Window.Editor;
    public EditorController Controller => Item.Session!.Controller;
    public AnnotationCanvas Surface => Item.Session!.Surface;
    public PixelBuffer Export() => Item.Session!.Export();
}

/// <summary>Shared helpers for the editor self-tests.</summary>
internal static class EditorTestKit
{
    public static HomeUi Service(SelfTestContext ctx)
    {
        if (ctx.Services.Editor is not HomeUi service)
        {
            ctx.Skip("The main window is not the editor service.");
            throw new InvalidOperationException();
        }
        return service;
    }

    /// <summary>Loads an image into the main window (at its default size on the primary monitor)
    /// the way a capture arrives.</summary>
    public static EditorHarness Open(SelfTestContext ctx, PixelBuffer image, string? path = null)
    {
        var ui = Service(ctx);
        var item = ui.Workspace.AddImage(image, path);
        ui.Show();
        var work = Monitors.Primary.WorkArea;
        double scale = Monitors.Primary.Scale;
        int w = (int)Math.Round(HomeWindow.DefaultWidth * scale), h = (int)Math.Round(HomeWindow.DefaultHeight * scale);
        WindowUtil.SetBoundsPhysical(ui.Window!, new RectI(work.X + (work.Width - w) / 2, work.Y + (work.Height - h) / 2, w, h));
        Settle(ctx);
        return new EditorHarness(ui, item);
    }

    /// <summary>A deterministic fake app screenshot: title bar, sidebar, text lines, buttons.</summary>
    public static PixelBuffer Screenshot(int w, int h, int seed = 7)
    {
        var b = new PixelBuffer(w, h);
        b.Fill(0xFFF3F3F3);
        b.Fill(new RectI(0, 0, w, 36), 0xFF202020);
        b.Fill(new RectI(0, 36, Math.Min(180, w), h - 36), 0xFFE6E6E6);
        var rng = new Random(seed);
        for (int y = 56; y + 10 < h; y += 22)
        {
            int x = 200;
            while (x < w - 40)
            {
                int word = 12 + rng.Next(60);
                if (x + word > w - 20) break;
                for (int yy = y; yy < y + 10; yy++)
                    for (int xx = x; xx < x + word; xx++)
                        if (((xx * 7 + yy * 3) % 5) != 0) b.SetPixel(xx, yy, 0xFF3A3A3A);
                x += word + 6 + rng.Next(6);
            }
        }
        for (int i = 0; i < 4 && 60 + i * 44 + 28 < h; i++) b.Fill(new RectI(16, 60 + i * 44, 148, 28), i == 0 ? 0xFF005FB8 : 0xFFFFFFFF);
        return b;
    }

    /// <summary>Pixels that differ between two images inside a rectangle (sizes must match).</summary>
    public static int Changed(PixelBuffer a, PixelBuffer b, RectI r)
    {
        r = r.Intersect(a.Bounds);
        int n = 0;
        for (int y = r.Top; y < r.Bottom; y++)
            for (int x = r.Left; x < r.Right; x++)
                if (a.GetPixel(x, y) != b.GetPixel(x, y)) n++;
        return n;
    }

    /// <summary>Waits until the canvas has rendered (layout, render and effects).</summary>
    public static void Settle(SelfTestContext ctx)
    {
        ctx.DoEvents();
        ctx.PumpFor(TimeSpan.FromMilliseconds(250));
        ctx.DoEvents();
    }

    /// <summary>The window as WPF renders it, in device pixels.</summary>
    public static PixelBuffer Render(Window window)
    {
        window.UpdateLayout();
        var source = PresentationSource.FromVisual(window);
        double s = source?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        int w = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * s)), h = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * s));
        var rtb = new RenderTargetBitmap(w, h, 96 * s, 96 * s, PixelFormats.Pbgra32);
        rtb.Render(window);
        return ImageCodec.FromBitmapSource(rtb);
    }

    /// <summary>Bounding box, in window device pixels, of red text ink (#E5484D-like) inside an
    /// image-pixel area of the editor; null when there is none.</summary>
    public static RectI? RedInk(EditorHarness h, RectD imageArea)
    {
        var window = h.Window;
        var shot = Render(window);
        var source = PresentationSource.FromVisual(window);
        double s = source?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        var a = h.Surface.TranslatePoint(h.Surface.ImageToElement(imageArea.TopLeft), window);
        var b = h.Surface.TranslatePoint(h.Surface.ImageToElement(imageArea.BottomRight), window);
        var r = RectI.FromLTRB((int)(a.X * s), (int)(a.Y * s), (int)Math.Ceiling(b.X * s), (int)Math.Ceiling(b.Y * s)).Intersect(shot.Bounds);
        int l = int.MaxValue, t = int.MaxValue, rr = -1, bb = -1;
        for (int y = r.Top; y < r.Bottom; y++)
            for (int x = r.Left; x < r.Right; x++)
            {
                uint p = shot.GetPixel(x, y);
                int red = (int)((p >> 16) & 0xFF), green = (int)((p >> 8) & 0xFF), blue = (int)(p & 0xFF);
                if (red < 170 || green > 110 || blue > 120) continue;
                l = Math.Min(l, x); t = Math.Min(t, y); rr = Math.Max(rr, x + 1); bb = Math.Max(bb, y + 1);
            }
        return rr < 0 ? (RectI?)null : RectI.FromLTRB(l, t, rr, bb);
    }

    /// <summary>Captures the editor from the screen (real frame and shadow) over a neutral
    /// backdrop, after waiting for its first frame instead of a fixed delay.</summary>
    public static void ScreenShot(SelfTestContext ctx, EditorHarness h, string name)
    {
        var window = h.Window;
        var bounds = WindowUtil.GetBoundsPhysical(window);
        var backdrop = CrispShot.SelfTest.Foundation.TestWindows.ShowSolid(ctx, bounds.Inflate(48, 48),
            System.Windows.Media.Color.FromRgb(0x9A, 0xB4, 0xC8), topmost: false);
        try
        {
            window.Activate();
            var background = ThemeManager.GetColor("SurfaceAltBrush");
            // The sidebar's bottom-left corner is the raised surface in both themes.
            var probe = new RectI(bounds.X + 4, bounds.Bottom - 12, 1, 1);
            var sw = Stopwatch.StartNew();
            bool painted = ctx.WaitUntil(() => CrispShot.SelfTest.Foundation.TestWindows.Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), background, 8),
                TimeSpan.FromSeconds(5));
            ctx.Note(name + ": window on screen after " + (painted ? sw.ElapsedMilliseconds + " ms" : "more than 5 s"));
            ctx.SaveSnapshot(name, ScreenCapturer.Capture(bounds.Inflate(24, 24)));
        }
        finally
        {
            backdrop.Close();
            ctx.DoEvents();
        }
    }

    /// <summary>Removes the test image from the workspace (no write-back) and closes the window.</summary>
    public static void Close(SelfTestContext ctx, EditorHarness h)
    {
        h.Ui.Workspace.Remove(h.Item);
        h.Ui.Window?.Close();
        ctx.DoEvents();
    }
}

/// <summary>Every annotation type on a synthetic screenshot: window snapshots in both themes,
/// export checks (size, changed and untouched pixels, exact redaction), undo to the original,
/// crop, 100% pixel mapping, step renumbering, text editing and key routing, copy.</summary>
[SelfTestTimeout(120)]
internal sealed class EditorAnnotationsSelfTest : ISelfTest
{
    public string Name => "Editor.Annotations";

    public void Run(SelfTestContext ctx)
    {
        var original = EditorTestKit.Screenshot(960, 600);
        var h = EditorTestKit.Open(ctx, original.Clone());
        var preference = ThemeManager.Preference;
        try
        {
            RunChecks(ctx, h, original);
        }
        finally
        {
            ThemeManager.SetPreference(preference);
            EditorTestKit.Close(ctx, h);
        }
        ctx.Check(h.Item.Session == null && !h.Ui.Workspace.Items.Contains(h.Item), "the removed image is released by the workspace");
    }

    private static void RunChecks(SelfTestContext ctx, EditorHarness h, PixelBuffer original)
    {
        var window = h.Window;
        var c = h.Controller;
        var pen = new PenAnnotation { Color = AnnotationMetrics.Purple, Size = 2 };
        for (int i = 0; i <= 40; i++) pen.AddPoint(new PointD(220 + i * 5, 520 + 22 * Math.Sin(i / 4.0)));
        var items = new (string name, Annotation a)[]
        {
            ("arrow", new ArrowAnnotation { Start = new PointD(90, 420), End = new PointD(250, 300), Shadow = true }),
            ("line", new LineAnnotation { Start = new PointD(300, 440), End = new PointD(470, 440), Color = AnnotationMetrics.Blue, Size = 2 }),
            ("rectangle", new RectangleAnnotation { Rect = new RectD(480, 70, 180, 90), Shadow = true }),
            ("ellipse", new EllipseAnnotation { Rect = new RectD(690, 70, 170, 100), Color = AnnotationMetrics.Green }),
            ("text", new TextAnnotation { Position = new PointD(210, 180), Text = "Click Save", FontSize = 24 }),
            ("filled text", new TextAnnotation { Position = new PointD(210, 240), Text = "Customer data", FontSize = 16, Filled = true, Color = AnnotationMetrics.Blue }),
            ("step 1", new StepAnnotation { Center = new PointD(520, 300), Shadow = true }),
            ("step 2", new StepAnnotation { Center = new PointD(580, 300), Size = 2 }),
            ("highlight", new HighlightAnnotation { Rect = new RectD(200, 100, 320, 32) }),
            ("pen", pen),
            ("pixelate", new RedactAnnotation { Rect = new RectD(700, 250, 200, 60), Mode = RedactMode.Pixelate }),
            ("blur", new RedactAnnotation { Rect = new RectD(700, 330, 200, 60), Mode = RedactMode.Blur }),
            ("solid", new RedactAnnotation { Rect = new RectD(700, 410, 200, 40), Mode = RedactMode.Solid, Color = AnnotationMetrics.Black }),
        };
        foreach (var (_, a) in items) c.Add(a);
        ctx.Check(c.Document.Items.Count == items.Length, "every annotation was added");
        ctx.Check(c.Document.Items.OfType<StepAnnotation>().Select(s => s.Number).SequenceEqual(new[] { 1, 2 }), "steps are numbered 1, 2");
        c.Select(items[2].a.Id); // show handles in the window snapshot
        EditorTestKit.Settle(ctx);

        ThemeManager.SetPreference(true);
        EditorTestKit.Settle(ctx);
        ctx.SaveSnapshot("editor-window-dark", window);
        EditorTestKit.ScreenShot(ctx, h, "editor-screen-dark");
        ThemeManager.SetPreference(false);
        EditorTestKit.Settle(ctx);
        ctx.SaveSnapshot("editor-window-light", window);
        EditorTestKit.ScreenShot(ctx, h, "editor-screen-light");

        // ---- export
        var sw = Stopwatch.StartNew();
        var exported = h.Export();
        ctx.Note("export of 960 x 600 with " + items.Length + " annotations: " + sw.ElapsedMilliseconds + " ms");
        ctx.SaveSnapshot("editor-export-all-types", exported);
        ctx.Require(exported.Width == 960 && exported.Height == 600, "export has the image size (got " + exported.Width + " x " + exported.Height + ")");
        foreach (var (name, a) in items)
        {
            // Geometric bounds plus half the stroke: a horizontal line's Bounds has zero height,
            // so the bare Bounds of the line was an empty rectangle and could never see its pixels.
            int n = EditorTestKit.Changed(original, exported, a.Bounds.Inflate(a.StrokeWidth / 2 + 1).ToOuterRectI());
            ctx.Check(n > 20, name + " changed pixels where it is (" + n + ")");
        }
        var untouched = new RectI(20, 470, 170, 120);
        ctx.Check(items.All(i => !i.a.RenderBounds.ToOuterRectI().IntersectsWith(untouched)), "the control area is free of annotations");
        ctx.Check(EditorTestKit.Changed(original, exported, untouched) == 0, "pixels away from annotations are untouched");
        ctx.Check(EditorTestKit.Changed(original, exported, new RectI(0, 0, 960, 36)) == 0, "the title bar strip is untouched");

        // Redaction is exact: the exported area equals the Core pixelation of the original.
        var px = (RedactAnnotation)items[10].a;
        var area = EffectCache.AreaOf(px, original.Size);
        var expected = original.Clone();
        PixelEffects.Apply(expected, PixelEffects.Pixelate(original, area, AnnotationMetrics.PixelateBlock(px.Size))!);
        int diff = ImageOps.CountDifferentPixels(expected.Crop(area), exported.Crop(area), 1);
        ctx.Check(diff == 0, "pixelated area matches the Core effect exactly (" + diff + " pixels differ)");
        ctx.Check(EditorTestKit.Changed(original, exported, EffectCache.AreaOf((RedactAnnotation)items[12].a, original.Size)) > 7000,
            "solid redaction covers its area");
        uint solid = exported.GetPixel(800, 430);
        ctx.Check((solid & 0xFFFFFF) == 0x1B1B1B, "solid redaction has the chosen colour (#" + (solid & 0xFFFFFF).ToString("X6") + ")");

        // Close-up of arrowhead, step badges and text for review.
        ctx.SaveSnapshot("editor-export-closeup-arrow-steps", ImageOps.ScaleNearest(exported.Crop(new RectI(60, 260, 560, 200)), 1120, 400));
        ctx.SaveSnapshot("editor-export-closeup-text-redaction", ImageOps.ScaleNearest(exported.Crop(new RectI(200, 160, 720, 300)), 1440, 600));

        // ---- step renumbering through the editor
        c.Select(items[6].a.Id);
        c.DeleteSelected();
        var steps = c.Document.Items.OfType<StepAnnotation>().ToList();
        ctx.Check(steps.Count == 1 && steps[0].Number == 1, "deleting step 1 renumbers step 2 to 1");
        c.Undo();
        ctx.Check(c.Document.Items.OfType<StepAnnotation>().Select(s => s.Number).SequenceEqual(new[] { 1, 2 }), "undo restores both steps");

        // ---- crop
        c.Crop(new RectI(40, 30, 500, 400));
        EditorTestKit.Settle(ctx);
        var cropped = h.Export();
        ctx.Check(cropped.Width == 500 && cropped.Height == 400, "crop exports 500 x 400 (got " + cropped.Width + " x " + cropped.Height + ")");
        ctx.Check(EditorTestKit.Changed(original.Crop(new RectI(40, 30, 500, 400)), cropped, new RectI(0, 0, 140, 40)) == 0,
            "cropped export starts at the crop origin");
        ctx.SaveSnapshot("editor-export-cropped", cropped);
        ctx.SaveSnapshot("editor-window-cropped", window);
        c.Undo();
        ctx.Check(h.Export().Width == 960, "undoing the crop restores the full image");

        // ---- 100%: one image pixel per device pixel
        h.Surface.ZoomTo(1);
        EditorTestKit.Settle(ctx);
        double dpi = h.Surface.DpiScale;
        var origin = h.Surface.EffectivePan + h.Surface.DeviceOrigin;
        ctx.Check(Math.Abs(h.Surface.ElementScale * dpi - 1) < 1e-9, "at 100% one image pixel is one device pixel (scale " + dpi + ")");
        ctx.Check(Math.Abs(origin.X - Math.Round(origin.X)) < 1e-6 && Math.Abs(origin.Y - Math.Round(origin.Y)) < 1e-6,
            "the image origin is on a device pixel (" + origin.X.ToString("0.###") + ", " + origin.Y.ToString("0.###") + ")");
        ctx.SaveSnapshot("editor-window-100pct", window);

        // ---- middle-drag pans (the runner cannot move the mouse, so check the routing)
        var surface = h.Surface;
        var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle) { RoutedEvent = UIElement.MouseDownEvent };
        try
        {
            surface.RaiseEvent(down);
            ctx.Check(c.IsPanning, "a middle-button press on the canvas starts panning");
            ctx.Check(c.Document.Items.Count == items.Length, "a middle-button press draws nothing");
        }
        finally
        {
            surface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Middle) { RoutedEvent = UIElement.MouseUpEvent });
        }
        ctx.Check(!c.IsPanning, "releasing the middle button ends panning");

        // ---- text editing: tool keys must not fire while typing (fit first, so the label is in view)
        h.Surface.ZoomToFit();
        EditorTestKit.Settle(ctx);
        c.SetTool(EditorTool.Text);
        c.BeginNewText(new PointD(230, 560));
        EditorTestKit.Settle(ctx);
        var box = c.TextEditor;
        ctx.Require(box != null, "a text box opens for new text");
        var source = PresentationSource.FromVisual(box!);
        if (source != null)
        {
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.R) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            box!.RaiseEvent(key);
            ctx.Check(c.Tool == EditorTool.Text && c.IsEditingText, "the R key does not switch tools while typing");
        }
        box!.Text = "Typed label";
        // The caret is as tall as the line box and blinks; hide it so only glyph ink is measured.
        box.CaretBrush = System.Windows.Media.Brushes.Transparent;
        EditorTestKit.Settle(ctx);
        ctx.SaveSnapshot("editor-window-text-editing", window);
        var labelArea = new RectD(200, 530, 220, 50);
        var editing = EditorTestKit.RedInk(h, labelArea);
        c.CommitText();
        c.Select(0);
        EditorTestKit.Settle(ctx);
        ctx.SaveSnapshot("editor-window-text-committed", window);
        var committed = EditorTestKit.RedInk(h, labelArea);
        ctx.Note("text ink while editing: " + editing + "; after commit: " + committed + " (window pixels)");
        if (editing is RectI e1 && committed is RectI e2)
        {
            ctx.Check(Math.Abs(e1.X - e2.X) <= 2 && Math.Abs(e1.Y - e2.Y) <= 2 && Math.Abs(e1.Bottom - e2.Bottom) <= 2,
                "the text box shows the text where the committed label is drawn (left/top/bottom within 2 px)");
        }
        else ctx.Check(false, "the label text was found on screen while editing and after commit");
        var typed = c.Document.Items.OfType<TextAnnotation>().FirstOrDefault(t => t.Text == "Typed label");
        ctx.Check(typed != null && typed.Measured.X > 40, "the typed text became an annotation with a measured size");
        ctx.Check(!c.IsEditingText, "committing closes the text box");

        // ---- undo everything: export equals the original
        while (c.Stack.CanUndo) c.Undo();
        EditorTestKit.Settle(ctx);
        var reverted = h.Export();
        int left = ImageOps.CountDifferentPixels(original, reverted, 0);
        ctx.Check(left == 0, "after undoing everything the export equals the original (" + left + " pixels differ)");
        ctx.Check(c.Document.Items.Count == 0, "undo removed every annotation");
        while (c.Stack.CanRedo) c.Redo();
        ctx.Check(c.Document.Items.Count == items.Length + 1, "redo brings every annotation back");

        // ---- copy to the clipboard
        if (h.View.Copy(minimizeAfter: false))
        {
            var pasted = ClipboardService.GetImage();
            ctx.Check(pasted != null && pasted.Width == 960 && pasted.Height == 600, "Copy puts the flattened image on the clipboard");
        }
        else ctx.Check(false, "Copy succeeded");

        // ---- closing the window keeps the annotations (they live in the workspace, not the window)
        c.Add(new StepAnnotation { Center = new PointD(100, 100) });
        int count = c.Document.Items.Count;
        window.Close();
        ctx.DoEvents();
        h.Ui.Show();
        EditorTestKit.Settle(ctx);
        ctx.Check(h.Window != window && h.View.Session == h.Item.Session && h.Controller.Document.Items.Count == count,
            "closing and reopening the window shows the same image with its annotations");
        ctx.SaveSnapshot("editor-window-reopened", h.Window);
    }
}

/// <summary>A 2,000 x 30,000 scrolling capture: opens, redacts and exports at full size.</summary>
[SelfTestTimeout(240)]
internal sealed class EditorLargeImageSelfTest : ISelfTest
{
    public string Name => "Editor.LargeImage";

    public void Run(SelfTestContext ctx)
    {
        const int w = 2000, h = 30000;
        var original = new PixelBuffer(w, h);
        var row = new byte[w * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = x * 4;
                bool text = (y % 40) < 12 && (x % 90) < 70 && x > 100;
                row[i] = text ? (byte)40 : (byte)(200 + (y / 1000) % 50);
                row[i + 1] = text ? (byte)40 : (byte)(220 + (x / 100) % 30);
                row[i + 2] = text ? (byte)40 : (byte)240;
                row[i + 3] = 255;
            }
            Buffer.BlockCopy(row, 0, original.Data, y * row.Length, row.Length);
        }
        var sw = Stopwatch.StartNew();
        var harness = EditorTestKit.Open(ctx, original);
        var window = harness.Window;
        ctx.Note("opening a 2000 x 30000 image: " + sw.ElapsedMilliseconds + " ms");
        try
        {
            var c = harness.Controller;
            var redact = new RedactAnnotation { Rect = new RectD(100, 12000, 1800, 4000), Mode = RedactMode.Blur };
            var pixelate = new RedactAnnotation { Rect = new RectD(100, 200, 900, 300) };
            var arrow = new ArrowAnnotation { Start = new PointD(300, 29700), End = new PointD(900, 29300), Size = 3 };
            var highlight = new HighlightAnnotation { Rect = new RectD(100, 20000, 1800, 2000) };
            c.Add(redact);
            c.Add(pixelate);
            c.Add(arrow);
            c.Add(highlight);
            EditorTestKit.Settle(ctx);
            ctx.SaveSnapshot("editor-large-window", window);

            sw.Restart();
            var exported = harness.Export();
            ctx.Note("export of 2000 x 30000: " + sw.ElapsedMilliseconds + " ms");
            ctx.Require(exported.Width == w && exported.Height == h, "large export keeps the image size (got " + exported.Width + " x " + exported.Height + ")");
            ctx.Check(EditorTestKit.Changed(original, exported, arrow.Bounds.ToOuterRectI()) > 500, "the arrow near the bottom is in the export");
            ctx.Check(EditorTestKit.Changed(original, exported, new RectI(100, 13000, 1800, 100)) > 10000, "the large blur is in the export");
            ctx.Check(EditorTestKit.Changed(original, exported, new RectI(100, 20500, 1800, 50)) > 10000, "the large highlight is in the export");
            ctx.Check(EditorTestKit.Changed(original, exported, new RectI(0, 25000, 2000, 2000)) == 0, "unannotated rows are untouched");
            ctx.Check(EditorTestKit.Changed(original, exported, new RectI(0, 0, 2000, 150)) == 0, "rows above the redaction are untouched");
            ctx.SaveSnapshot("editor-large-export-preview", ImageOps.ScaleBilinear(exported, 200, 3000));
            ctx.SaveSnapshot("editor-large-export-bottom", exported.Crop(new RectI(0, 29000, 1200, 1000)));
            c.Crop(new RectI(0, 29000, 2000, 1000));
            var cropped = harness.Export();
            ctx.Check(cropped.Width == 2000 && cropped.Height == 1000, "cropping the tall image exports the crop");
        }
        finally
        {
            EditorTestKit.Close(ctx, harness);
            GC.Collect();
        }
    }
}

/// <summary>Opening a file through the editor service loads it into the main window, which
/// opens within the work area at least at its minimum size; Save writes over the file.</summary>
internal sealed class EditorFileAndPlacementSelfTest : ISelfTest
{
    public string Name => "Editor.FileAndPlacement";

    public void Run(SelfTestContext ctx)
    {
        var service = EditorTestKit.Service(ctx);
        string path = Path.Combine(ctx.WorkDir, "open-me.png");
        var original = EditorTestKit.Screenshot(640, 400, seed: 3);
        ImageCodec.SavePng(original, path);
        int before = service.Workspace.Items.Count;
        service.OpenFile(path);
        EditorTestKit.Settle(ctx);
        ctx.Require(service.Workspace.Items.Count == before + 1 && service.Window != null, "OpenFile loaded the image into the main window");
        var item = service.Workspace.Current!;
        var h = new EditorHarness(service, item);
        try
        {
            ctx.Check(string.Equals(h.View.FilePath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase), "the editor knows the file it opened");
            ctx.Check(h.View.Session == item.Session && h.Window.IsVisible, "the opened image is the one shown");
            var monitor = WindowUtil.GetMonitor(h.Window);
            var bounds = WindowUtil.GetBoundsPhysical(h.Window);
            ctx.Note("main window bounds: " + bounds + " on a monitor at " + monitor.Dpi + " dpi");
            ctx.Check(bounds.Width >= (int)(HomeWindow.MinimumWidth * monitor.Scale) - 2 && bounds.Height >= (int)(HomeWindow.MinimumHeight * monitor.Scale) - 2,
                "the window is at least its minimum size (" + bounds + ")");
            ctx.Check(bounds.Intersect(monitor.WorkArea).Width >= bounds.Width / 2, "the window opens on the work area");
            service.OpenFile(path);
            ctx.Check(service.Workspace.Items.Count == before + 1 && service.Workspace.Current == item, "opening the same file again shows the same item");
            h.Controller.Add(new ArrowAnnotation { Start = new PointD(50, 50), End = new PointD(300, 200) });
            h.View.Save();
            var saved = ImageCodec.Load(path);
            ctx.Check(ImageOps.CountDifferentPixels(saved, h.Export(), 0) == 0, "Save overwrote the file with the export");
            ctx.Check(!h.Controller.Stack.IsDirty && !item.Session!.ChangedSinceWrite, "saving clears the unsaved state");
            ctx.SaveSnapshot("editor-saved-file", saved);
        }
        finally
        {
            EditorTestKit.Close(ctx, h);
        }
    }
}
