using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CrispShot.Core.Settings;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.SelfTest.Foundation;

internal sealed class TrayMenuSelfTest : ISelfTest
{
    public string Name => "Foundation.TrayMenu";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var menu = services.Tray.CreateMenu();
        var items = menu.Items.OfType<MenuItem>().ToList();
        int separators = menu.Items.OfType<Separator>().Count();
        ctx.Check(items.Count == services.Actions.Count(a => a.ShowInTray), "one menu item per tray action");
        ctx.Check(separators == 2, "Capture, Tools and App groups are separated");
        string[] expectedOrder =
        {
            ActionIds.CaptureRegion, ActionIds.CaptureRegionEdit, ActionIds.CaptureWindow, ActionIds.CaptureFullScreen,
            ActionIds.CaptureScroll, ActionIds.Record, ActionIds.GrabText, ActionIds.PinClipboard, ActionIds.EditClipboard,
            ActionIds.OpenImage, ActionIds.OpenCapturesFolder, ActionIds.Settings, ActionIds.Exit,
        };
        ctx.Check(items.Select(i => (string)i.Tag).SequenceEqual(expectedOrder), "menu order matches PLAN 5.1");
        ctx.Check(items.All(i => i.Icon is string s && s.Length > 0), "every item has a glyph icon");
        var region = items.First(i => (string)i.Tag == ActionIds.CaptureRegion);
        ctx.Note("Capture region shows hotkey text \"" + region.InputGestureText + "\".");

        // Snapshot the opened menu in both themes for the visual review.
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
        menu.HorizontalOffset = 100;
        menu.VerticalOffset = 100;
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
        }
        finally
        {
            menu.IsOpen = false;
            ctx.DoEvents();
        }
    }
}
