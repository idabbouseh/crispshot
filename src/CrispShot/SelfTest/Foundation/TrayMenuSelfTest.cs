using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Platform;
using CrispShot.Core.Settings;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.SelfTest.Foundation;

internal sealed class TrayMenuSelfTest : ISelfTest
{
    private const double MenuAt = 100;
    private static readonly Color Backdrop = Color.FromRgb(0x9A, 0xB4, 0xC8);

    public string Name => "Foundation.TrayMenu";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var menu = services.Tray.CreateMenu();
        var items = menu.Items.OfType<MenuItem>().ToList();
        int separators = menu.Items.OfType<Separator>().Count();
        ctx.Check(items.Count == services.Actions.Count(a => a.ShowInTray), "one menu item per tray action");
        bool hasOpen = services.FindAction(ActionIds.OpenMainWindow)?.ShowInTray == true;
        ctx.Check(separators == (hasOpen ? 3 : 2), "Open, Capture, Tools and App groups are separated");
        var expectedOrder = new List<string>();
        if (hasOpen) expectedOrder.Add(ActionIds.OpenMainWindow);
        expectedOrder.AddRange(new[]
        {
            ActionIds.CaptureRegion, ActionIds.CaptureWindow, ActionIds.CaptureFullScreen,
            ActionIds.CaptureScroll, ActionIds.CaptureRegionEdit, ActionIds.Record, ActionIds.GrabText, ActionIds.GuideStart, ActionIds.PinClipboard, ActionIds.EditClipboard,
            ActionIds.OpenImage, ActionIds.OpenCapturesFolder, ActionIds.Settings, ActionIds.Exit,
        });
        ctx.Check(items.Select(i => (string)i.Tag).SequenceEqual(expectedOrder), "menu order matches PLAN 5.1");
        ctx.Check(items.All(i => i.Icon is string s && s.Length > 0), "every item has a glyph icon");
        var region = items.First(i => (string)i.Tag == ActionIds.CaptureRegion);
        ctx.Note("Capture region shows hotkey text \"" + region.InputGestureText + "\".");

        // Snapshot the opened menu in both themes for the visual review: rendered, and as it really
        // appears on screen over a known colour (transparent shadow margin, no black corners).
        var scale = Monitors.Primary.Scale;
        var backdropRect = new RectI(WindowUtil.ToPhysical(MenuAt - 40, scale), WindowUtil.ToPhysical(MenuAt - 40, scale),
            WindowUtil.ToPhysical(480, scale), WindowUtil.ToPhysical(620, scale));
        var backdrop = TestWindows.ShowSolid(ctx, backdropRect, Backdrop, topmost: false);
        try
        {
            foreach (bool dark in new[] { true, false })
            {
                ThemeManager.SetPreference(dark);
                ctx.DoEvents();
                SnapshotOpenMenu(ctx, services.Tray.CreateMenu(), "tray-menu-" + (dark ? "dark" : "light"));
            }
        }
        finally
        {
            backdrop.Close();
            var theme = services.Settings.General.Theme;
            ThemeManager.SetPreference(theme == ThemePreference.System ? (bool?)null : theme == ThemePreference.Dark);
        }

        foreach (int size in new[] { 16, 20, 24, 32, 48 })
        {
            using var icon = TrayIcon.LoadAppIcon(size);
            ctx.Check(icon.Width == size, "app.ico has a " + size + " px frame");
        }
        ctx.Note("Tray icon size in use: " + services.Tray.IconSize + " px.");

        bool stopped = false;
        services.Tray.SetRecording(true, () => stopped = true);
        ctx.Check(services.Tray.IsRecording, "SetRecording(true) shows the recording state");
        services.Tray.SetRecording(false, null);
        ctx.Check(!services.Tray.IsRecording && !stopped, "SetRecording(false) restores the icon");
    }

    private static void SnapshotOpenMenu(SelfTestContext ctx, ContextMenu menu, string name)
    {
        menu.Placement = PlacementMode.AbsolutePoint;
        menu.HorizontalOffset = MenuAt;
        menu.VerticalOffset = MenuAt;
        try
        {
            // Inside the try: if the template throws while opening, the half-open popup must still be closed.
            menu.IsOpen = true;
            ctx.WaitUntil(() => PresentationSource.FromVisual(menu) != null, TimeSpan.FromSeconds(2));
            ctx.DoEvents();
            ctx.PumpFor(TimeSpan.FromMilliseconds(300));
            var root = PresentationSource.FromVisual(menu)?.RootVisual;
            ctx.Require(root != null, "the opened menu has a presentation source");
            ctx.SaveSnapshot(name, root!);

            if (PresentationSource.FromVisual(menu) is HwndSource popup)
            {
                var bounds = WindowFinder.GetBounds(popup.Handle);
                var shot = ScreenCapturer.Capture(bounds.Inflate(8, 8));
                ctx.SaveSnapshot(name + "-screen", shot);
                // The popup's top-left pixel lies in the transparent shadow margin.
                uint corner = shot.GetPixel(8, 8);
                ctx.Check(TestWindows.Near(corner, Backdrop, 24),
                    name + ": the menu's shadow margin is transparent on screen (got #" + (corner & 0xFFFFFF).ToString("X6") + ")");
            }
            else ctx.Check(false, name + ": the opened menu has an HWND");
        }
        finally
        {
            menu.IsOpen = false;
            ctx.DoEvents();
        }
    }
}
