using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Selection;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.SelfTest.Foundation;
using CrispShot.Shell;
using WinForms = System.Windows.Forms;

namespace CrispShot.Features.Overlay;

/// <summary>Synthetic desktops for overlay snapshots: a gradient with a few window-like blocks.</summary>
internal static class OverlayScenes
{
    public static PixelBuffer Desktop(RectI bounds, IEnumerable<RectI> windows)
    {
        var image = new PixelBuffer(bounds.Width, bounds.Height);
        for (int y = 0; y < image.Height; y++)
        {
            uint c = (uint)(0x30 + y * 0x60 / Math.Max(1, image.Height));
            image.Fill(new RectI(0, y, image.Width, 1), 0xFF000000 | (c / 2) << 16 | (c * 3 / 4) << 8 | c);
        }
        uint[] tints = { 0xFFF3F3F3, 0xFFFFFFFF, 0xFF2B2B2B, 0xFFE8F0FF };
        int n = 0;
        foreach (var w in windows.Reverse())
        {
            var r = w.Offset(-bounds.X, -bounds.Y);
            uint tint = tints[n++ % tints.Length];
            bool dark = tint == 0xFF2B2B2B;
            image.Fill(r, tint);
            image.Fill(new RectI(r.X, r.Y, r.Width, Math.Min(32, r.Height)), dark ? 0xFF202020 : 0xFFDADADA);
            for (int line = r.Y + 48; line + 6 < r.Bottom - 8; line += 14)
            {
                int len = (int)((r.Width - 40) * (0.4 + 0.5 * ((line * 7919) % 97) / 97.0));
                image.Fill(new RectI(r.X + 16, line, Math.Max(1, len), 6), dark ? 0xFFB0B0B0 : 0xFF4A5A6A);
            }
            image.Fill(new RectI(r.X + 16, r.Y + 48, 6, 6), 0xFFE5484D);
        }
        return image;
    }

    public static uint Dimmed(uint argb)
    {
        uint keep = (uint)Math.Round((1 - OverlaySurface.DimAmount) * 256);
        uint r = ((argb >> 16) & 0xFF) * keep >> 8, g = ((argb >> 8) & 0xFF) * keep >> 8, b = (argb & 0xFF) * keep >> 8;
        return 0xFF000000 | r << 16 | g << 8 | b;
    }

    public static bool Near(uint a, uint b, int tolerance = 2) =>
        Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF)) <= tolerance &&
        Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF)) <= tolerance &&
        Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) <= tolerance;

    public static uint ToArgb(System.Drawing.Color c) => (uint)c.ToArgb() | 0xFF000000;
}

/// <summary>Off-screen snapshots of every overlay state (PLAN 5.2, 7), with pixel checks.</summary>
[SelfTestTimeout(120)]
internal sealed class OverlaySnapshotSelfTest : ISelfTest
{
    private static readonly OverlayMode[] AllModes =
        { OverlayMode.Capture, OverlayMode.Edit, OverlayMode.Text, OverlayMode.Record, OverlayMode.Scroll };

    public string Name => "Overlay.Snapshots";

    public void Run(SelfTestContext ctx)
    {
        using var renderer = new OverlayRenderer();
        var colors = OverlayColors.FromTheme();
        var monitor = new RectI(0, 0, 1280, 800);
        var windows = new[] { new RectI(160, 120, 560, 400), new RectI(620, 260, 520, 380), new RectI(80, 60, 1100, 640) };
        var layout = new ScreenLayout(new[] { new ScreenMonitor(monitor, 1.0) });
        var frozen = OverlayScenes.Desktop(monitor, windows);
        using var surface = new OverlaySurface(frozen, monitor);

        CheckDimmedCopy(ctx, renderer, surface, layout, frozen);
        Hover(ctx, renderer, surface, layout, frozen, windows, colors);
        Drag(ctx, renderer, surface, layout, frozen, windows, colors);
        Hints(ctx, renderer, surface, layout, windows, colors);
        Adjust(ctx, renderer, surface, layout, windows, colors);
        TwoMonitors(ctx, renderer, colors);
    }

    private static SelectionMachine Machine(ScreenLayout layout, IReadOnlyList<RectI> windows, PointI cursor, bool adjust = false,
        bool allowSwitch = true, OverlayMode initial = OverlayMode.Capture) =>
        new SelectionMachine(layout, windows, new SelectionOptions
        {
            AdjustBeforeCapture = adjust,
            AllowModeSwitch = allowSwitch,
            AvailableModes = AllModes,
            InitialMode = initial,
        }, cursor);

    private static void CheckDimmedCopy(SelfTestContext ctx, OverlayRenderer renderer, OverlaySurface surface, ScreenLayout layout, PixelBuffer frozen)
    {
        var plain = new OverlayState { Layout = layout, Highlight = RectI.Empty, Cursor = new PointI(10, 10) };
        var output = renderer.RenderToBuffer(plain, surface);
        ctx.Check(ImageOps.ImagesEqual(output, ImageOps.Dim(frozen, OverlaySurface.DimAmount)),
            "with nothing highlighted the overlay is exactly the frozen screen dimmed by " + OverlaySurface.DimAmount);
    }

    private static void Hover(SelfTestContext ctx, OverlayRenderer renderer, OverlaySurface surface, ScreenLayout layout,
        PixelBuffer frozen, RectI[] windows, OverlayColors colors)
    {
        var m = Machine(layout, windows, new PointI(300, 300));
        m.PointerMove(new PointI(320, 330));
        ctx.Check(m.Highlight == windows[0], "hover highlights the front window");
        var state = OverlayState.From(m, true, colors);
        var image = renderer.RenderToBuffer(state, surface);
        ctx.SaveSnapshot("overlay-hover-window", image);

        var inside = new PointI(windows[0].Right - 20, windows[0].Bottom - 20);
        ctx.Check(image.GetPixel(inside.X, inside.Y) == frozen.GetPixel(inside.X, inside.Y), "the hovered window is shown bright");
        var outside = new PointI(1240, 760);
        ctx.Check(image.GetPixel(outside.X, outside.Y) == OverlayScenes.Dimmed(frozen.GetPixel(outside.X, outside.Y)), "outside the window is dimmed");
        var border = new PointI(windows[0].X - 2, windows[0].Y + windows[0].Height / 2);
        ctx.Check(OverlayScenes.Near(image.GetPixel(border.X, border.Y), OverlayScenes.ToArgb(colors.Accent)), "the accent border sits outside the window");
        var hairline = new PointI(windows[0].X - 3, windows[0].Y + windows[0].Height / 2);
        uint h = image.GetPixel(hairline.X, hairline.Y);
        ctx.Check(((h >> 16) & 0xFF) < 0x40 && ((h >> 8) & 0xFF) < 0x40 && (h & 0xFF) < 0x40, "a dark hairline runs outside the accent border");
    }

    private static void Drag(SelfTestContext ctx, OverlayRenderer renderer, OverlaySurface surface, ScreenLayout layout,
        PixelBuffer frozen, RectI[] windows, OverlayColors colors)
    {
        var m = Machine(layout, windows, new PointI(300, 250));
        m.PointerDown(new PointI(300, 250), PointerButton.Left);
        m.PointerMove(new PointI(500, 400));
        m.PointerMove(new PointI(700, 520));
        ctx.Check(m.Phase == SelectionPhase.Dragging, "moving with the button down drags");
        var state = OverlayState.From(m, true, colors);
        var frame = renderer.Compute(state, surface);
        var image = renderer.RenderToBuffer(state, surface);
        ctx.SaveSnapshot("overlay-drag-label-magnifier", image);
        ctx.Check(frame.SizeText == OverlayText.Size(401, 271), "the size label reads 401 × 271");
        ctx.Check(frame.SizeLabel.Bottom <= m.Selection.Top, "the size label sits above the selection");
        ctx.Check(!frame.Magnifier.IsEmpty && !frame.Magnifier.IntersectsWith(new RectI(700, 520, 1, 1)), "the magnifier is shown next to the cursor");
        int half = OverlayRenderer.MagnifierCells / 2;
        var centre = new PointI(frame.MagnifierGrid.X + half * frame.MagnifierCell + frame.MagnifierCell / 2,
            frame.MagnifierGrid.Y + half * frame.MagnifierCell + frame.MagnifierCell / 2);
        ctx.Check(OverlayScenes.Near(image.GetPixel(centre.X, centre.Y), frozen.GetPixel(700, 520), 0),
            "the magnifier's centre cell shows the pixel under the cursor");
        var readout = frame.Readout;
        ctx.Check(readout != null && readout.Coordinates == "X 700  Y 520", "the magnifier's readout labels the position X 700  Y 520");
        ctx.Check(readout != null && readout.ColorText == OverlayText.Color(frozen.GetPixel(700, 520)), "the magnifier shows the colour code");
        ctx.Check(readout != null && readout.Hint == OverlayText.CopyColorHint, "the readout shows the copy hint");
        var sw = frame.ReadoutSwatch;
        ctx.Check(!sw.IsEmpty && OverlayScenes.Near(image.GetPixel(sw.X + sw.Width / 2, sw.Y + sw.Height / 2), frozen.GetPixel(700, 520) | 0xFF000000, 0),
            "the readout's swatch is filled with the pixel's colour");
        ctx.Check(!sw.IsEmpty && OverlayScenes.Near(image.GetPixel(sw.X - 1, sw.Y + sw.Height / 2), OverlayText.ContrastOutline(frozen.GetPixel(700, 520)), 0),
            "the swatch has a contrasting 1 px outline");

        // Near the bottom-right corner the magnifier flips to the other side, and at the top edge
        // the label moves inside the selection.
        var edge = Machine(layout, windows, new PointI(1270, 790));
        edge.PointerDown(new PointI(1000, 4), PointerButton.Left);
        edge.PointerMove(new PointI(1270, 790));
        var edgeState = OverlayState.From(edge, true, colors);
        var edgeFrame = renderer.Compute(edgeState, surface);
        ctx.SaveSnapshot("overlay-drag-edges", renderer.RenderToBuffer(edgeState, surface));
        ctx.Check(edgeFrame.Magnifier.Right <= 1270 && edgeFrame.Magnifier.Bottom <= 790, "the magnifier flips away from the screen corner");
        ctx.Check(edgeFrame.SizeLabel.Top >= edge.Selection.Top, "with no room above, the size label moves inside");
    }

    private static void Hints(SelfTestContext ctx, OverlayRenderer renderer, OverlaySurface surface, ScreenLayout layout,
        RectI[] windows, OverlayColors colors)
    {
        var keys = new Dictionary<OverlayMode, OverlayKey?>
        {
            [OverlayMode.Capture] = null,
            [OverlayMode.Edit] = OverlayKey.E,
            [OverlayMode.Text] = OverlayKey.T,
            [OverlayMode.Record] = OverlayKey.R,
            [OverlayMode.Scroll] = OverlayKey.S,
        };
        foreach (var pair in keys)
        {
            var m = Machine(layout, windows, new PointI(640, 300));
            if (pair.Value.HasValue) m.KeyDown(pair.Value.Value, false);
            ctx.Check(m.Mode == pair.Key, "the " + pair.Key + " key selects that mode");
            var state = OverlayState.From(m, false, colors);
            var frame = renderer.Compute(state, surface);
            ctx.Check(frame.Hints.Count(h => h.Item.IsActive) == 1 && frame.Hints.Single(h => h.Item.IsActive).Item.Mode == pair.Key,
                "the hint bar highlights " + pair.Key);
            ctx.Check(frame.HintBar.Bottom <= 800 - 24 && Math.Abs(frame.HintBar.X + frame.HintBar.Width / 2 - 640) <= 1,
                "the hint bar is at the bottom centre");
            ctx.SaveSnapshot("overlay-hints-" + pair.Key.ToString().ToLowerInvariant(),
                renderer.RenderToBuffer(state, surface, frame.HintBar.Inflate(16, 16)));
        }
        var fixedMode = Machine(layout, windows, new PointI(640, 300), allowSwitch: false, initial: OverlayMode.Record);
        fixedMode.KeyDown(OverlayKey.E, false);
        var fixedState = OverlayState.From(fixedMode, false, colors);
        var fixedFrame = renderer.Compute(fixedState, surface);
        ctx.Check(fixedMode.Mode == OverlayMode.Record && fixedFrame.Hints.Count == 2, "without mode switching only the mode and Esc are listed");
        ctx.SaveSnapshot("overlay-hints-fixed-record", renderer.RenderToBuffer(fixedState, surface, fixedFrame.HintBar.Inflate(16, 16)));
    }

    private static void Adjust(SelfTestContext ctx, OverlayRenderer renderer, OverlaySurface surface, ScreenLayout layout,
        RectI[] windows, OverlayColors colors)
    {
        var m = Machine(layout, windows, new PointI(400, 300), adjust: true);
        m.PointerDown(new PointI(400, 300), PointerButton.Left);
        m.PointerMove(new PointI(899, 599));
        m.PointerUp(new PointI(899, 599), PointerButton.Left);
        ctx.Check(m.Phase == SelectionPhase.Adjusting, "with Adjust before capture the selection stays editable");
        m.PointerMove(new PointI(650, 450));
        var state = OverlayState.From(m, true, colors);
        var frame = renderer.Compute(state, surface);
        var image = renderer.RenderToBuffer(state, surface);
        ctx.SaveSnapshot("overlay-adjust-handles", image);
        ctx.Check(frame.Handles.Count == 8, "eight handles are shown");
        ctx.Check(frame.Magnifier.IsEmpty, "no magnifier while only hovering in adjust mode");
        var corner = frame.Handles[0];
        ctx.Check(OverlayScenes.Near(image.GetPixel(corner.X + corner.Width / 2, corner.Y + corner.Height / 2), 0xFFFFFFFF, 8),
            "the top-left handle is drawn at the corner");
        ctx.Check(frame.Hints.Any(h => h.Item.Key == "Enter"), "the hint bar says Enter captures");
    }

    private static void TwoMonitors(SelfTestContext ctx, OverlayRenderer renderer, OverlayColors colors)
    {
        // Left monitor at negative coordinates at 100%, right monitor at 200%.
        var left = new RectI(-1280, 160, 1280, 720);
        var right = new RectI(0, 0, 1600, 1000);
        var layout = new ScreenLayout(new[] { new ScreenMonitor(right, 2.0), new ScreenMonitor(left, 1.0) });
        var windows = new[] { new RectI(-900, 300, 700, 450), new RectI(200, 150, 900, 600) };
        var frozen = OverlayScenes.Desktop(layout.VirtualBounds, windows);
        using var surface = new OverlaySurface(frozen, layout.VirtualBounds);

        var m = Machine(layout, windows, new PointI(-600, 500));
        m.PointerDown(new PointI(-600, 500), PointerButton.Left);
        m.PointerMove(new PointI(700, 640));
        var onRight = OverlayState.From(m, true, colors);
        var rightFrame = renderer.Compute(onRight, surface);
        var sw = Stopwatch.StartNew();
        var image = renderer.RenderToBuffer(onRight, surface);
        ctx.Note("Full two-monitor render (" + layout.VirtualBounds.Width + "x" + layout.VirtualBounds.Height + ") took " + sw.ElapsedMilliseconds + " ms.");
        ctx.SaveSnapshot("overlay-two-monitors-mixed-dpi", image);

        var hover = Machine(layout, windows, new PointI(-500, 400));
        hover.PointerMove(new PointI(-500, 420));
        var onLeft = OverlayState.From(hover, true, colors);
        var leftFrame = renderer.Compute(onLeft, surface);
        ctx.SaveSnapshot("overlay-two-monitors-hover-left", renderer.RenderToBuffer(onLeft, surface));

        ctx.Check(right.Contains(rightFrame.HintBar.Location) && left.Contains(leftFrame.HintBar.Location),
            "the hint bar follows the monitor under the cursor");
        ctx.Check(Math.Abs(rightFrame.HintBar.Height - 2 * leftFrame.HintBar.Height) <= 2,
            "the hint bar on the 200% monitor is twice as tall as on the 100% one");
        ctx.Check(!rightFrame.HintBar.IntersectsWith(rightFrame.Magnifier), "the hint bar moves away from the magnifier");
        ctx.Check(Math.Abs(rightFrame.MagnifierCell - 2 * leftFrame.MagnifierCell) <= 1, "the magnifier scales with its monitor");
        ctx.Check(m.Selection == RectI.FromLTRB(-600, 500, 701, 641), "a drag across monitors keeps negative coordinates");
        int lx = -1000 - layout.VirtualBounds.X, ly = 820 - layout.VirtualBounds.Y;
        ctx.Check(image.GetPixel(lx, ly) == OverlayScenes.Dimmed(frozen.GetPixel(lx, ly)), "the left monitor outside the selection is dimmed");
    }
}

/// <summary>
/// The real overlay on the desktop: shows it over a known window, drives it through the same
/// handlers the mouse uses (no synthetic input), captures the screen while it is up, and checks
/// the returned <see cref="SelectionResult"/>.
/// </summary>
[SelfTestTimeout(90)]
internal sealed class OverlayLiveSelfTest : ISelfTest
{
    private static readonly Color TestColor = Color.FromRgb(0x3C, 0x8C, 0x5A);

    public string Name => "Overlay.Live";

    public void Run(SelfTestContext ctx)
    {
        if (!(ctx.Services.RegionSelector is OverlayRegionSelector selector))
        {
            ctx.Skip("The overlay is not the active region selector.");
            return;
        }
        var target = TestWindows.CentredRect(480, 320);
        var window = TestWindows.ShowSolid(ctx, target, TestColor);
        try
        {
            DragSelection(ctx, selector, target);
            Cancel(ctx, selector);
            EnterTakesMonitor(ctx, selector);
            ClickSelectsOwnWindow(ctx, selector, target, window);
            CopyColourKeepsOpen(ctx, selector, target);
        }
        finally
        {
            window.Close();
        }
    }

    private static SelectionResult? Drive(SelfTestContext ctx, OverlayRegionSelector selector, SelectionRequest request,
        Action<OverlayForm> steps)
    {
        Exception? failure = null;
        var result = selector.Select(request, form =>
        {
            // A safety net: whatever happens, the modal overlay must close.
            var guard = new WinForms.Timer { Interval = 15000 };
            guard.Tick += (_, _) =>
            {
                guard.Stop();
                failure ??= new TimeoutException("The overlay was still open after 15 s.");
                form.HandleKeyDown(OverlayKey.Escape, false);
            };
            guard.Start();
            form.FormClosed += (_, _) => guard.Dispose();
            try
            {
                steps(form);
            }
            catch (Exception ex)
            {
                failure = ex;
                form.HandleKeyDown(OverlayKey.Escape, false);
            }
        });
        if (failure != null) throw new InvalidOperationException("Driving the overlay failed: " + failure.Message, failure);
        return result;
    }

    private static void DragSelection(SelfTestContext ctx, OverlayRegionSelector selector, RectI target)
    {
        var start = new PointI(target.X + 60, target.Y + 50);
        var end = new PointI(target.X + 299, target.Y + 209);
        var expected = RectI.FromLTRB(start.X, start.Y, end.X + 1, end.Y + 1);
        long shownMs = -1;
        var result = Drive(ctx, selector, new SelectionRequest(SelectionMode.Capture), form =>
        {
            shownMs = form.ShownAfterMs;
            form.HandlePointerMove(start);
            form.HandlePointerDown(start, PointerButton.Left);
            form.HandlePointerMove(new PointI(start.X + 100, start.Y + 80));
            form.HandlePointerMove(end);
            ctx.Check(form.Machine.Phase == SelectionPhase.Dragging, "the overlay is dragging");
            ctx.Check(form.Machine.Selection == expected, "the drag rectangle matches the pointer path");
            ctx.PumpFor(TimeSpan.FromMilliseconds(400));

            // What the user sees right now.
            var screen = ctx.Services.Capture.CaptureScreen(target.Inflate(40, 40).Intersect(Monitors.VirtualScreen));
            ctx.SaveSnapshot("overlay-live-drag", screen);
            var origin = target.Inflate(40, 40).Intersect(Monitors.VirtualScreen).Location;
            uint testArgb = 0xFF000000 | (uint)TestColor.R << 16 | (uint)TestColor.G << 8 | TestColor.B;
            uint insideSel = screen.GetPixel(expected.X + 20 - origin.X, expected.Bottom - 20 - origin.Y);
            // Top-right corner: the magnifier and its taller readout sit below and right of the pointer.
            uint outsideSel = screen.GetPixel(target.Right - 20 - origin.X, target.Y + 20 - origin.Y);
            ctx.Check(OverlayScenes.Near(insideSel, testArgb, 6), "on screen, the selection shows the window at full brightness");
            ctx.Check(OverlayScenes.Near(outsideSel, OverlayScenes.Dimmed(testArgb), 6), "on screen, the rest of the window is dimmed");
            uint border = screen.GetPixel(expected.X - 2 - origin.X, expected.Y + expected.Height / 2 - origin.Y);
            ctx.Check(OverlayScenes.Near(border, OverlayScenes.ToArgb(form.CurrentState!.Colors.Accent), 12), "on screen, the accent border surrounds the selection");

            form.HandlePointerUp(end, PointerButton.Left);
        });
        ctx.Note("Overlay visible " + shownMs + " ms after the trigger (includes window enumeration and the screen freeze).");
        if (selector.LastTimings != null) ctx.Note("Breakdown: " + selector.LastTimings + ".");
        ctx.Require(result != null, "the drag returned a selection");
        ctx.Check(result!.Rect == expected, "the selection is " + expected + " (got " + result.Rect + ")");
        ctx.Check(result.Mode == SelectionMode.Capture, "the mode is Capture");
        ctx.Check(result.FrozenBounds == Monitors.VirtualScreen, "the frozen screen covers the virtual screen");
        var crop = result.CropImage();
        ctx.SaveSnapshot("overlay-live-result", crop);
        int off = 0;
        for (int y = 0; y < crop.Height; y += 7)
            for (int x = 0; x < crop.Width; x += 7)
                if (!TestWindows.Near(crop.GetPixel(x, y), TestColor)) off++;
        ctx.Check(off == 0, "the selected pixels are the test window (" + off + " samples differ)");
    }

    private static void Cancel(SelfTestContext ctx, OverlayRegionSelector selector)
    {
        var result = Drive(ctx, selector, new SelectionRequest(SelectionMode.Capture), form => form.HandleKeyDown(OverlayKey.Escape, false));
        ctx.Check(result == null, "Esc cancels");
        result = Drive(ctx, selector, new SelectionRequest(SelectionMode.Capture), form => form.HandlePointerDown(form.Machine.Cursor, PointerButton.Right));
        ctx.Check(result == null, "right-click with nothing selected cancels");
    }

    private static void EnterTakesMonitor(SelfTestContext ctx, OverlayRegionSelector selector)
    {
        PointI cursor = default;
        var result = Drive(ctx, selector, new SelectionRequest(SelectionMode.CaptureAndEdit), form =>
        {
            cursor = form.Machine.Cursor;
            form.HandleKeyDown(OverlayKey.Enter, false);
        });
        ctx.Require(result != null, "Enter returned a selection");
        ctx.Check(result!.Rect == Monitors.FromPoint(cursor).Bounds, "Enter with no selection takes the monitor under the cursor");
        ctx.Check(result.Mode == SelectionMode.CaptureAndEdit, "the requested mode is kept");
    }

    /// <summary>The copy-colour key (C) puts "#RRGGBB" on the clipboard as
    /// text, keeps the overlay open, and the readout says "Copied" for a moment.</summary>
    private static void CopyColourKeepsOpen(SelfTestContext ctx, OverlayRegionSelector selector, RectI target)
    {
        string expected = OverlayText.Color(0xFF000000 | (uint)TestColor.R << 16 | (uint)TestColor.G << 8 | TestColor.B);
        var point = target.Center;
        ClipboardService.SetText("before");
        var result = Drive(ctx, selector, new SelectionRequest(SelectionMode.Capture), form =>
        {
            form.HandlePointerMove(point);
            form.HandleKeyDown(OverlayKey.C, false);
            ctx.DoEvents();
            ctx.Check(!form.Machine.IsDone && form.Visible, "the copy-colour key keeps the overlay open");
            ctx.Check(ClipboardService.GetText() == expected, "the copy-colour key copies " + expected + " as text (got " + ClipboardService.GetText() + ")");
            var readout = form.CurrentFrame?.Readout;
            if (readout != null)
            {
                ctx.Check(readout.ColorText == "Copied " + expected, "the readout says Copied " + expected + " (" + readout.ColorText + ")");
                ctx.Check(readout.Hint.Length == 0, "the hint makes room for the copied message");
                ctx.PumpFor(OverlayForm.CopiedFeedback + TimeSpan.FromMilliseconds(600));
                ctx.Check(form.CurrentFrame?.Readout?.ColorText == expected, "after a moment the readout shows the colour code again");
            }
            else ctx.Note("The magnifier is off; the readout was not checked.");
            ctx.Check(!form.Machine.IsDone, "the overlay is still open after the message");
            form.HandleKeyDown(OverlayKey.Escape, false);
        });
        ctx.Check(result == null, "Esc still cancels after copying a colour");
    }

    private static void ClickSelectsOwnWindow(SelfTestContext ctx, OverlayRegionSelector selector, RectI target, System.Windows.Window window)
    {
        // The test window belongs to CrispShot, like a pinned image or an editor: the overlay must
        // offer it for hover and return it on a click.
        var point = target.Center;
        RectI hovered = default;
        bool hoveredWindow = false;
        var result = Drive(ctx, selector, new SelectionRequest(SelectionMode.Capture), form =>
        {
            form.HandlePointerMove(point);
            hovered = form.Machine.Hover.Bounds;
            hoveredWindow = form.Machine.Hover.IsWindow;
            form.HandleKeyDown(OverlayKey.R, false);
            form.HandleKeyDown(OverlayKey.R, false);
            form.HandlePointerDown(point, PointerButton.Left);
            form.HandlePointerMove(point.Offset(2, 1));
            form.HandlePointerUp(point.Offset(2, 1), PointerButton.Left);
        });
        var actual = WindowUtil.GetBoundsPhysical(window);
        ctx.Check(hoveredWindow && hovered == actual, "hovering CrispShot's own window highlights it (" + hovered + ", window " + actual + ")");
        ctx.Require(result != null, "a click returned a selection");
        ctx.Check(result!.Rect == actual, "a click takes the own window's bounds (" + result.Rect + ")");
        ctx.Check(result.Window != null && result.Window.Handle == WindowUtil.EnsureHandle(window),
            "the clicked own window is returned as the selection's window");
        ctx.Check(result.Mode == SelectionMode.Capture, "pressing R twice returns to Capture");
    }
}

/// <summary>The warm-up path runs without showing anything and leaves no window behind.</summary>
internal sealed class OverlayWarmUpSelfTest : ISelfTest
{
    public string Name => "Overlay.WarmUp";

    public void Run(SelfTestContext ctx)
    {
        if (!(ctx.Services.RegionSelector is OverlayRegionSelector selector))
        {
            ctx.Skip("The overlay is not the active region selector.");
            return;
        }
        int before = WinForms.Application.OpenForms.Count;
        var sw = Stopwatch.StartNew();
        selector.WarmUp();
        ctx.Note("Warm-up took " + sw.ElapsedMilliseconds + " ms.");
        ctx.Check(WinForms.Application.OpenForms.Count == before, "the warm-up leaves no form open");
    }
}
