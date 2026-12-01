using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.Themes;

namespace CrispShot.Features.Editor;

/// <summary>Shared helpers for the editor self-tests.</summary>
internal static class EditorTestKit
{
    public static EditorService Service(SelfTestContext ctx)
    {
        if (ctx.Services.Editor is not EditorService service)
        {
            ctx.Skip("The editor service is not installed.");
            throw new InvalidOperationException();
        }
        return service;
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

    public static void Close(SelfTestContext ctx, EditorWindow window)
    {
        window.Controller.Stack.MarkSaved();
        window.Close();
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
        var service = EditorTestKit.Service(ctx);
        var original = EditorTestKit.Screenshot(960, 600);
        var window = service.Show(original.Clone(), Monitors.Primary, null, null);
        var preference = ThemeManager.Preference;
        try
        {
            RunChecks(ctx, window, original);
        }
        finally
        {
            ThemeManager.SetPreference(preference);
            EditorTestKit.Close(ctx, window);
        }
        ctx.Check(!service.OpenWindows.Contains(window), "the closed editor is released by the service");
    }

    private static void RunChecks(SelfTestContext ctx, EditorWindow window, PixelBuffer original)
    {
        var c = window.Controller;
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
        ThemeManager.SetPreference(false);
        EditorTestKit.Settle(ctx);
        ctx.SaveSnapshot("editor-window-light", window);

        // ---- export
        var sw = Stopwatch.StartNew();
        var exported = window.Export();
        ctx.Note("export of 960 x 600 with " + items.Length + " annotations: " + sw.ElapsedMilliseconds + " ms");
        ctx.SaveSnapshot("editor-export-all-types", exported);
        ctx.Require(exported.Width == 960 && exported.Height == 600, "export has the image size (got " + exported.Width + " x " + exported.Height + ")");
        foreach (var (name, a) in items)
        {
            int n = EditorTestKit.Changed(original, exported, a.Bounds.ToOuterRectI());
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
        var cropped = window.Export();
        ctx.Check(cropped.Width == 500 && cropped.Height == 400, "crop exports 500 x 400 (got " + cropped.Width + " x " + cropped.Height + ")");
        ctx.Check(EditorTestKit.Changed(original.Crop(new RectI(40, 30, 500, 400)), cropped, new RectI(0, 0, 140, 40)) == 0,
            "cropped export starts at the crop origin");
        ctx.SaveSnapshot("editor-export-cropped", cropped);
        ctx.SaveSnapshot("editor-window-cropped", window);
        c.Undo();
        ctx.Check(window.Export().Width == 960, "undoing the crop restores the full image");

        // ---- 100%: one image pixel per device pixel
        window.Surface.ZoomTo(1);
        EditorTestKit.Settle(ctx);
        double dpi = window.Surface.DpiScale;
        var origin = window.Surface.EffectivePan + window.Surface.DeviceOrigin;
        ctx.Check(Math.Abs(window.Surface.ElementScale * dpi - 1) < 1e-9, "at 100% one image pixel is one device pixel (scale " + dpi + ")");
        ctx.Check(Math.Abs(origin.X - Math.Round(origin.X)) < 1e-6 && Math.Abs(origin.Y - Math.Round(origin.Y)) < 1e-6,
            "the image origin is on a device pixel (" + origin.X.ToString("0.###") + ", " + origin.Y.ToString("0.###") + ")");
        ctx.SaveSnapshot("editor-window-100pct", window);

        // ---- text editing: tool keys must not fire while typing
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
        ctx.SaveSnapshot("editor-window-text-editing", window);
        c.CommitText();
        var typed = c.Document.Items.OfType<TextAnnotation>().FirstOrDefault(t => t.Text == "Typed label");
        ctx.Check(typed != null && typed.Measured.X > 40, "the typed text became an annotation with a measured size");
        ctx.Check(!c.IsEditingText, "committing closes the text box");

        // ---- undo everything: export equals the original
        while (c.Stack.CanUndo) c.Undo();
        EditorTestKit.Settle(ctx);
        var reverted = window.Export();
        int left = ImageOps.CountDifferentPixels(original, reverted, 0);
        ctx.Check(left == 0, "after undoing everything the export equals the original (" + left + " pixels differ)");
        ctx.Check(c.Document.Items.Count == 0, "undo removed every annotation");
        while (c.Stack.CanRedo) c.Redo();
        ctx.Check(c.Document.Items.Count == items.Length + 1, "redo brings every annotation back");

        // ---- copy to the clipboard
        if (window.Copy(closeAfter: false))
        {
            var pasted = ClipboardService.GetImage();
            ctx.Check(pasted != null && pasted.Width == 960 && pasted.Height == 600, "Copy puts the flattened image on the clipboard");
        }
        else ctx.Check(false, "Copy succeeded");

        // ---- closing with unsaved changes asks once, inline
        c.Add(new StepAnnotation { Center = new PointD(100, 100) });
        window.Close();
        ctx.DoEvents();
        ctx.Check(window.IsVisible && window.IsAskingToClose, "closing with unsaved annotations asks inline first");
        ctx.SaveSnapshot("editor-window-close-question", window);
    }
}

/// <summary>A 2,000 x 30,000 scrolling capture: opens, redacts and exports at full size.</summary>
[SelfTestTimeout(240)]
internal sealed class EditorLargeImageSelfTest : ISelfTest
{
    public string Name => "Editor.LargeImage";

    public void Run(SelfTestContext ctx)
    {
        var service = EditorTestKit.Service(ctx);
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
        var window = service.Show(original, Monitors.Primary, null, null);
        EditorTestKit.Settle(ctx);
        ctx.Note("opening a 2000 x 30000 image: " + sw.ElapsedMilliseconds + " ms");
        try
        {
            var c = window.Controller;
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
            var exported = window.Export();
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
            var cropped = window.Export();
            ctx.Check(cropped.Width == 2000 && cropped.Height == 1000, "cropping the tall image exports the crop");
        }
        finally
        {
            EditorTestKit.Close(ctx, window);
            GC.Collect();
        }
    }
}

/// <summary>Opening a file, saving over it, and window placement rules.</summary>
internal sealed class EditorFileAndPlacementSelfTest : ISelfTest
{
    public string Name => "Editor.FileAndPlacement";

    public void Run(SelfTestContext ctx)
    {
        var service = EditorTestKit.Service(ctx);
        var monitor = Monitors.Primary;
        var work = monitor.WorkArea;
        var small = EditorService.ComputeBounds(new SizeI(100, 80), monitor, 0);
        ctx.Check(small.Width >= Math.Min((int)(work.Width * 0.9), (int)Math.Round(720 * monitor.Scale)) && work.Contains(small),
            "a small image gets at least the minimum size, inside the work area (" + small + ")");
        var huge = EditorService.ComputeBounds(new SizeI(20000, 20000), monitor, 0);
        ctx.Check(huge.Width <= work.Width * 0.9 + 1 && huge.Height <= work.Height * 0.9 + 1 && work.Contains(huge),
            "a huge image is limited to 90% of the work area (" + huge + ")");

        string path = Path.Combine(ctx.WorkDir, "open-me.png");
        var original = EditorTestKit.Screenshot(640, 400, seed: 3);
        ImageCodec.SavePng(original, path);
        int before = service.OpenWindows.Count;
        service.OpenFile(path);
        EditorTestKit.Settle(ctx);
        ctx.Require(service.OpenWindows.Count == before + 1, "OpenFile opened an editor");
        var window = service.OpenWindows[service.OpenWindows.Count - 1];
        try
        {
            ctx.Check(string.Equals(window.FilePath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase), "the editor knows the file it opened");
            var bounds = WindowUtil.GetBoundsPhysical(window);
            ctx.Note("editor window bounds: " + bounds + " on a monitor at " + monitor.Dpi + " dpi");
            window.Controller.Add(new ArrowAnnotation { Start = new PointD(50, 50), End = new PointD(300, 200) });
            window.Save();
            var saved = ImageCodec.Load(path);
            ctx.Check(ImageOps.CountDifferentPixels(saved, window.Export(), 0) == 0, "Save overwrote the file with the export");
            ctx.Check(!window.Controller.Stack.IsDirty, "saving clears the unsaved state");
            ctx.SaveSnapshot("editor-saved-file", saved);
        }
        finally
        {
            EditorTestKit.Close(ctx, window);
        }
    }
}
