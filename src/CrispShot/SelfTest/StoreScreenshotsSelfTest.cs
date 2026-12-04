using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Hotkeys;
using CrispShot.Core.Imaging;
using CrispShot.Core.Selection;
using CrispShot.Core.Settings;
using CrispShot.Features.Guides;
using CrispShot.Features.Home;
using CrispShot.Features.Ocr;
using CrispShot.Features.Overlay;
using CrispShot.Features.Settings;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.SelfTest;

/// <summary>
/// Renders the Microsoft Store listing screenshots (1920 x 1080, light theme) into
/// <c>&lt;selftest dir&gt;/store-screenshots/</c>; CI publishes them to the ci-results branch
/// (docs/STORE-SUBMISSION.md lists their URLs). App windows are rendered with WPF, not grabbed
/// from the screen, so nothing else on the machine can appear in them. The content is the neutral
/// sample app from <see cref="StoreSamples"/>. Run alone with <c>--filter Screenshots</c>.
/// </summary>
[SelfTestTimeout(150)]
internal sealed class StoreScreenshotsSelfTest : ISelfTest
{
    public const string Folder = "store-screenshots";

    /// <summary>The files, in listing order.</summary>
    public static readonly string[] Files = { "01-editor", "02-capture-overlay", "03-guide-builder", "04-settings-shortcuts", "05-grab-text" };

    /// <summary>Main window and guide view size, in device-independent pixels (rendered 1:1).</summary>
    private const int MainWidth = 1500, MainHeight = 920;

    /// <summary>Vector-only content (settings, the sample app, the text card) is drawn like a 125% display.</summary>
    private const double Hi = 1.25;

    public string Name => "Store.Screenshots";

    public void Run(SelfTestContext ctx)
    {
        string dir = Path.Combine(ctx.OutputDir, Folder);
        Directory.CreateDirectory(dir);
        var general = ctx.Services.Settings.General;
        var previousTheme = ThemeManager.Preference;
        var (offerDone, hintShown) = (general.StartMenuOfferDone, general.CloseToTrayHintShown);
        try
        {
            ThemeManager.SetPreference(false);
            general.StartMenuOfferDone = true;
            general.CloseToTrayHintShown = true;
            ctx.DoEvents();
            Shoot(ctx, dir, Files[0], () => Editor(ctx));
            Shoot(ctx, dir, Files[1], () => Overlay(ctx));
            Shoot(ctx, dir, Files[2], () => GuideBuilder(ctx));
            Shoot(ctx, dir, Files[3], () => SettingsShortcuts(ctx));
            Shoot(ctx, dir, Files[4], () => GrabText(ctx));
        }
        finally
        {
            general.StartMenuOfferDone = offerDone;
            general.CloseToTrayHintShown = hintShown;
            ThemeManager.SetPreference(previousTheme);
            ctx.DoEvents();
        }
    }

    private static void Shoot(SelfTestContext ctx, string dir, string name, Func<BitmapSource> make)
    {
        BitmapSource image;
        try
        {
            image = make();
        }
        catch (SelfTestStopException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error("Store screenshot " + name + " failed.", ex);
            ctx.Check(false, name + ": " + ex.GetType().Name + ": " + ex.Message);
            return;
        }
        string path = Path.Combine(dir, name + ".png");
        StoreSamples.SavePng(image, path);
        var pixels = ImageCodec.FromBitmapSource(image);
        ctx.Check(pixels.Width == StoreSamples.CanvasWidth && pixels.Height == StoreSamples.CanvasHeight,
            name + " is 1920 x 1080 (got " + pixels.Width + " x " + pixels.Height + ")");
        int colours = DistinctColours(pixels, new RectI(pixels.Width / 4, pixels.Height / 4, pixels.Width / 2, pixels.Height / 2));
        ctx.Check(colours > 200, name + " shows content in its centre (" + colours + " colours)");
        ctx.Note(Folder + "/" + name + ".png: " + new FileInfo(path).Length / 1024 + " KB, " + colours + " colours in the centre");
    }

    private static int DistinctColours(PixelBuffer image, RectI area)
    {
        var seen = new HashSet<uint>();
        for (int y = area.Top; y < area.Bottom; y += 3)
            for (int x = area.Left; x < area.Right; x += 3)
                seen.Add(image.GetPixel(x, y) & 0xFFFFFF);
        return seen.Count;
    }

    // ------------------------------------------------------------------ (a) editor

    private static BitmapSource Editor(SelfTestContext ctx)
    {
        var ui = MainUi(ctx);
        string captures = Path.Combine(ctx.WorkDir, "captures");
        WriteRecentCaptures(captures);
        WorkspaceItem? item = null;
        using (HomeTestKit.UseCapturesFolder(ctx, captures))
        {
            try
            {
                var scene = StoreSamples.Reports(1040, 640, rounded: false);
                item = ui.Workspace.AddImage(scene.Capture(), null);
                var c = item.Session!.Controller;

                var row = scene.Bounds("row1");
                c.Add(new HighlightAnnotation { Rect = new RectD(row.Left + 6, row.Top + 6, row.Width - 12, row.Height - 12) });
                var key = scene.Bounds("accessKey");
                c.Add(new RedactAnnotation { Rect = new RectD(key.Left - 2, key.Top - 2, key.Width + 4, key.Height + 4), Mode = RedactMode.Blur });

                var table = scene.Bounds("table");
                var callout = new TextAnnotation { Position = new PointD(table.Left + 24, table.Bottom + 14), Text = "Blocked since Monday", FontSize = 18, Filled = true, Shadow = true };
                c.Add(callout);
                var pill = scene.Bounds("status4");
                var label = callout.Bounds;
                c.Add(new ArrowAnnotation { Start = new PointD(label.Right + 6, label.Top + label.Height / 2), End = new PointD(pill.Left - 4, pill.Bottom + 2), Shadow = true });

                var export = scene.Bounds("export");
                c.Add(new ArrowAnnotation { Start = new PointD(export.Left - 150, export.Bottom + 36), End = new PointD(export.Left + 8, export.Bottom + 2), Shadow = true });
                c.Select(0);

                // Images earlier self-tests left open would show their test patterns in the Recent
                // row; they are only released from memory (their files stay).
                var others = ui.Workspace.Items.Where(i => i != item).ToList();
                foreach (var other in others) ui.Workspace.Remove(other);
                if (others.Count > 0) ctx.Note("Released " + others.Count + " image(s) earlier tests left in the main window.");

                var window = OpenMain(ctx, ui);
                int loads = window.RecentLoads;
                window.RefreshRecent();
                ctx.Check(ctx.WaitUntil(() => window.RecentLoads > loads, TimeSpan.FromSeconds(10)), "editor: the Recent row loads the sample captures");
                Settle(ctx);
                ctx.Check(window.Editor.IsVisible && window.Editor.Session == item.Session, "editor: the sample capture is in the editor");
                return StoreSamples.Compose(new[] { StoreSamples.Layer.Centred(StoreSamples.RenderWindow(window, 1.0), 8) });
            }
            finally
            {
                if (item != null) ui.Workspace.Remove(item);
                ui.Window?.Close();
                ctx.DoEvents();
            }
        }
    }

    /// <summary>A few sample captures for the Recent row.</summary>
    private static void WriteRecentCaptures(string folder)
    {
        Directory.CreateDirectory(folder);
        var app = StoreSamples.Reports(1040, 640, rounded: false).Capture();
        var shots = new List<PixelBuffer>
        {
            StoreSamples.Dialog(new SampleDialogState { Name = "Q4 summary", Period = "Last quarter", Charts = true }).Capture(),
            app.Crop(new RectI(220, 40, 820, 240)),
            app.Crop(new RectI(240, 250, 520, 390)),
            StoreSamples.Dialog(new SampleDialogState()).Capture(),
            app.Crop(new RectI(700, 250, 340, 380)),
        };
        var start = DateTime.UtcNow.AddHours(-2);
        for (int i = 0; i < shots.Count; i++)
        {
            string path = Path.Combine(folder, "Screenshot 2026-12-0" + (i + 1) + " 10" + (10 + i) + "00.png");
            ImageCodec.SavePng(shots[i], path);
            File.SetLastWriteTimeUtc(path, start.AddMinutes(-10 * i));
        }
    }

    // ------------------------------------------------------------------ (b) capture overlay

    private static BitmapSource Overlay(SelfTestContext ctx)
    {
        var (scene, app, origin) = Desktop();
        var frozen = ImageCodec.FromBitmapSource(StoreSamples.Compose(new[] { new StoreSamples.Layer(app, origin.X, origin.Y, 8 * Hi) }));
        ImageOps.MakeOpaque(frozen);
        var monitor = new RectI(0, 0, StoreSamples.CanvasWidth, StoreSamples.CanvasHeight);
        var layout = new ScreenLayout(new[] { new ScreenMonitor(monitor, Hi) });
        var windows = new[] { new RectI(origin.X, origin.Y, app.PixelWidth, app.PixelHeight) };
        // From above the stat cards to the corner of the chart's last bar, so the magnifier shows
        // the bar's edge and reads its colour.
        var cards = ToScreen(scene.Bounds("cards"), origin);
        var bar = ToScreen(scene.Bounds("lastBar"), origin);
        var start = new PointI(cards.X - 10, cards.Y - 10);
        var end = new PointI(bar.Right - 3, bar.Y + 3);
        var machine = new SelectionMachine(layout, windows, new SelectionOptions
        {
            AvailableModes = new[] { OverlayMode.Capture, OverlayMode.Edit, OverlayMode.Text, OverlayMode.Record, OverlayMode.Scroll },
            InitialMode = OverlayMode.Capture,
        }, start);
        machine.PointerMove(start);
        machine.PointerDown(start, PointerButton.Left);
        machine.PointerMove(new PointI((start.X + end.X) / 2, (start.Y + end.Y) / 2));
        machine.PointerMove(end);
        ctx.Check(machine.Phase == SelectionPhase.Dragging, "overlay: the selection is being dragged");
        var state = OverlayState.From(machine, true, OverlayColors.FromTheme());
        ctx.Check(state.ShowSizeLabel && state.ShowMagnifier, "overlay: the size label and the magnifier are shown");
        using var renderer = new OverlayRenderer();
        using var surface = new OverlaySurface(frozen, monitor);
        var frame = renderer.Compute(state, surface);
        ctx.Check(frame.Readout != null, "overlay: the magnifier has its X, Y and colour readout");
        return ImageCodec.ToBitmapSource(renderer.RenderToBuffer(state, surface));
    }

    /// <summary>The sample app as a window on a desktop, drawn like a 125% display.</summary>
    private static (SampleScene Scene, BitmapSource App, PointI Origin) Desktop()
    {
        var scene = StoreSamples.Reports(1180, 700, rounded: true);
        var app = scene.Render(Hi);
        return (scene, app, new PointI((StoreSamples.CanvasWidth - app.PixelWidth) / 2, 64));
    }

    private static RectI ToScreen(Rect r, PointI origin) => new RectI(
        origin.X + (int)Math.Round(r.X * Hi), origin.Y + (int)Math.Round(r.Y * Hi),
        (int)Math.Round(r.Width * Hi), (int)Math.Round(r.Height * Hi));

    // ------------------------------------------------------------------ (c) guide builder

    private static BitmapSource GuideBuilder(SelfTestContext ctx)
    {
        var ui = MainUi(ctx);
        var host = ctx.Services.GuideWorkspace as GuideHost;
        ctx.Require(host != null, "the Guide module installed the guide workspace");
        using var autosave = GuideWorkspaceKit.UseAutosaveFolder(ctx);
        using var captures = HomeTestKit.UseCapturesFolder(ctx, Path.Combine(ctx.WorkDir, "captures"));
        try
        {
            var (doc, selected) = SampleGuide();
            GuideWorkspaceKit.Wait(ctx, host!.OpenDocumentAsync(doc), "opening the sample guide");
            var window = OpenMain(ctx, ui);
            var view = window.GuideView;
            ctx.Require(view != null && window.GuideShown, "guide: the guide shows in the main window");
            view!.Select(selected);
            int loads = window.RecentLoads;
            window.RefreshRecent();
            ctx.WaitUntil(() => window.RecentLoads > loads, TimeSpan.FromSeconds(10));
            Settle(ctx);
            ctx.Check(view.Steps.Items.Count == doc.Guide.Steps.Count, "guide: every step is listed (" + view.Steps.Items.Count + ")");
            ctx.Check(view.Session?.Controller.Document.Items.OfType<ClickMarkerAnnotation>().Count() == 1, "guide: the selected step shows its click marker");
            return StoreSamples.Compose(new[] { StoreSamples.Layer.Centred(StoreSamples.RenderWindow(window, 1.0), 8) });
        }
        finally
        {
            GuideWorkspaceKit.Close(ctx);
        }
    }

    /// <summary>Five recorded steps of the sample app, titled the way the recorder writes them
    /// (<see cref="StepText.Describe"/>), each with its click marker. Returns the step to show.</summary>
    private static (GuideDocument Doc, string Selected) SampleGuide()
    {
        var guide = new Guide { Title = "Create a quarterly report", Mode = GuideMode.HowTo, Created = new DateTime(2026, 12, 1, 9, 30, 0) };
        var content = new MemoryStepContent();
        var steps = new (SampleScene Scene, string Part, TargetKind Kind, string Target)[]
        {
            (StoreSamples.Reports(1040, 640, rounded: false), "newReport", TargetKind.Button, "New report"),
            (StoreSamples.Dialog(new SampleDialogState()), "name", TargetKind.Field, "Report name"),
            (StoreSamples.Dialog(new SampleDialogState { Name = "Q4 summary", NameFocused = true }), "period", TargetKind.List, "Period"),
            (StoreSamples.Dialog(new SampleDialogState { Name = "Q4 summary", PeriodOpen = true }), "lastQuarter", TargetKind.ListItem, "Last quarter"),
            (StoreSamples.Dialog(new SampleDialogState { Name = "Q4 summary", Period = "Last quarter", Charts = true }), "chartsBox", TargetKind.CheckBox, "Include charts"),
        };
        string selected = "";
        for (int i = 0; i < steps.Length; i++)
        {
            var (scene, part, kind, target) = steps[i];
            var image = scene.Capture();
            var at = scene.Bounds(part);
            var click = new PointI((int)Math.Round(at.X + at.Width / 2), (int)Math.Round(at.Y + at.Height / 2));
            var step = new GuideStep
            {
                Title = StepText.Describe(new ClickTarget { Action = ClickAction.Click, Kind = kind, Name = target }, i + 1),
                Time = guide.Created.AddSeconds(14 * i),
                ImageWidth = image.Width,
                ImageHeight = image.Height,
                Click = click,
            };
            guide.Steps.Add(step);
            content.SetPng(step.Id, ImageCodec.EncodePng(image));
            var annotations = new AnnotationDocument(image.Size);
            new AddCommand(new ClickMarkerAnnotation { Center = new PointD(click.X + 0.5, click.Y + 0.5) }).Apply(annotations);
            content.SetAnnotationsJson(step.Id, AnnotationSerializer.ToJson(annotations));
            if (i == 3) selected = step.Id;
        }
        return (GuideDocument.From(guide, content), selected);
    }

    // ------------------------------------------------------------------ (d) settings, shortcuts page

    private static BitmapSource SettingsShortcuts(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var ui = services.SettingsUi as SettingsUi;
        ctx.Require(ui != null, "the settings module provides the settings window");
        // Earlier self-tests rebind shortcuts, and another app on the machine may hold one; the
        // listing shows the page as a user normally sees it, so a shortcut Windows refused here is
        // shown as registered for the duration of the snapshot (Resume registers it for real again).
        services.Hotkeys.RetryConflicts();
        var refused = services.Actions.Where(a => services.GetHotkeyStatus(a.Id) == HotkeyStatus.Conflict).ToList();
        if (refused.Count > 0)
        {
            services.Hotkeys.Suspend();
            foreach (var action in refused)
            {
                var gesture = services.GetHotkey(action.Id);
                string id = action.Id;
                if (gesture != null) services.Hotkeys.Register(id, gesture, () => services.Execute(id));
            }
            ctx.Note("Shortcuts held by another app on this machine, shown as active: " + string.Join(", ", refused.Select(a => a.Id)));
        }
        try
        {
            ui!.Show("Hotkeys");
            var window = ui.Window;
            ctx.Require(window != null, "the settings window opens");
            window!.Width = 1040;
            window.Height = 720;
            Settle(ctx);
            ctx.Check(window.CurrentPage is HotkeysPage, "settings: the shortcuts page is shown");
            return StoreSamples.Compose(new[] { StoreSamples.Layer.Centred(StoreSamples.RenderWindow(window, Hi), 8 * Hi) });
        }
        finally
        {
            ui!.Window?.Close();
            ctx.DoEvents();
            if (refused.Count > 0) services.Hotkeys.Resume();
        }
    }

    // ------------------------------------------------------------------ (e) grab text

    private static BitmapSource GrabText(SelfTestContext ctx)
    {
        var (scene, app, origin) = Desktop();
        var table = ToScreen(scene.Bounds("table"), origin);
        var selection = new RectI(table.X - 6, table.Y - 6, table.Width + 12, table.Height + 12);
        var lines = new List<string> { "Task Team Status Due" };
        lines.AddRange(StoreSamples.Rows.Select(r => string.Join(" ", r)));
        var window = new OcrResultWindow();
        try
        {
            window.SetText(string.Join("\n", lines), lines.Count + " lines, copied to the clipboard.");
            window.SetLanguages(new[] { new OcrLanguage("en-US", "English (United States)") }, "en-US");
            window.ShowNear(TestArea());
            Settle(ctx);
            var flyout = ThemeManager.GetColor("FlyoutBackgroundBrush");
            double radius = (window.Card as Border)?.CornerRadius.TopLeft ?? 8;
            var card = StoreSamples.RenderElement(window.Card, Hi, new SolidColorBrush(Color.FromRgb(flyout.R, flyout.G, flyout.B)), radius);
            int x = Math.Min(selection.Right + 28, StoreSamples.CanvasWidth - card.PixelWidth - 40);
            int y = Math.Max(40, Math.Min(selection.Y + 40, StoreSamples.CanvasHeight - card.PixelHeight - 40));
            var outline = new Border
            {
                Width = selection.Width,
                Height = selection.Height,
                BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(ThemeManager.Accent),
                Background = new SolidColorBrush(Color.FromArgb(0x14, ThemeManager.Accent.R, ThemeManager.Accent.G, ThemeManager.Accent.B)),
            };
            Canvas.SetLeft(outline, selection.X);
            Canvas.SetTop(outline, selection.Y);
            return StoreSamples.Compose(new[]
            {
                new StoreSamples.Layer(app, origin.X, origin.Y, 8 * Hi),
                new StoreSamples.Layer(card, x, y, 8 * Hi, shadow: true, outline: false),
            }, outline);
        }
        finally
        {
            window.Close();
            ctx.DoEvents();
        }
    }

    /// <summary>Where the text card is shown while it is rendered (its place on screen does not matter).</summary>
    private static RectI TestArea()
    {
        var work = Monitors.Primary.WorkArea;
        return new RectI(work.X + work.Width / 3, work.Y + work.Height / 5, work.Width / 3, work.Height / 6);
    }

    // ------------------------------------------------------------------ helpers

    private static HomeUi MainUi(SelfTestContext ctx)
    {
        var ui = ctx.Services.MainWindow as HomeUi;
        ctx.Require(ui != null, "the Home module provides the main window");
        return ui!;
    }

    /// <summary>Shows the main window centred on the primary monitor at the screenshot size.</summary>
    private static HomeWindow OpenMain(SelfTestContext ctx, HomeUi ui)
    {
        ui.Show();
        var window = ui.Window;
        ctx.Require(window != null, "the main window opens");
        var work = Monitors.Primary.WorkArea;
        double scale = Monitors.Primary.Scale;
        int w = Math.Min((int)Math.Round(MainWidth * scale), work.Width), h = Math.Min((int)Math.Round(MainHeight * scale), work.Height);
        WindowUtil.SetBoundsPhysical(window!, new RectI(work.X + (work.Width - w) / 2, work.Y + (work.Height - h) / 2, w, h));
        window!.DismissStartMenuOffer();
        Settle(ctx);
        return window;
    }

    private static void Settle(SelfTestContext ctx)
    {
        ctx.DoEvents();
        ctx.PumpFor(TimeSpan.FromMilliseconds(400));
        ctx.DoEvents();
    }
}
