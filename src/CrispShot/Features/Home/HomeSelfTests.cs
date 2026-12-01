using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using CrispShot.Core.CommandLine;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;
using CrispShot.Features.Settings;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.SelfTest.Foundation;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Home;

/// <summary>Shared steps of the main window self-tests.</summary>
internal static class HomeTestKit
{
    public static readonly Color Backdrop = Color.FromRgb(0x9A, 0xB4, 0xC8);

    public static HomeUi Ui(SelfTestContext ctx)
    {
        var ui = ctx.Services.MainWindow as HomeUi;
        ctx.Require(ui != null, "the Home module replaced the main window fallback");
        return ui!;
    }

    /// <summary>Opens the main window at its default size with its top-left corner at
    /// <paramref name="at"/> and waits for its first frame.</summary>
    public static HomeWindow Open(SelfTestContext ctx, HomeUi ui, PointI at)
    {
        ui.Show();
        var window = ui.Window!;
        WindowUtil.MovePhysical(window, at);
        window.Activate();
        ctx.DoEvents();
        var actual = WindowUtil.GetBoundsPhysical(window);
        // The bottom of the sidebar, under the last link, is the raised surface.
        var probe = new RectI(actual.X + 20, actual.Bottom - 6, 1, 1);
        var footer = ThemeManager.GetColor("SurfaceAltBrush");
        bool painted = ctx.WaitUntil(() => TestWindows.Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), footer, 10), TimeSpan.FromSeconds(5));
        ctx.Check(painted, "the main window paints on screen");
        return window;
    }

    /// <summary>Points the captures folder at a test folder for the duration of a test.</summary>
    public static IDisposable UseCapturesFolder(SelfTestContext ctx, string folder)
    {
        var capture = ctx.Services.Settings.Capture;
        string previous = capture.SaveFolder;
        capture.SaveFolder = folder;
        return new Restore(() => capture.SaveFolder = previous);
    }

    public static void Close(SelfTestContext ctx, HomeUi ui)
    {
        ui.Window?.Close();
        ctx.DoEvents();
    }

    private sealed class Restore : IDisposable
    {
        private readonly Action _action;

        public Restore(Action action) => _action = action;

        public void Dispose() => _action();
    }
}

/// <summary>The main window: the sidebar buttons match the actions and show their shortcuts, the
/// empty state, a loaded capture, the Recent row with its limit, badge and menu, and on-screen and
/// rendered snapshots in both themes, also at the minimum size.</summary>
[SelfTestTimeout(180)]
internal sealed class HomeWindowSelfTest : ISelfTest
{
    public string Name => "Home.Window";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var ui = HomeTestKit.Ui(ctx);
        string empty = Path.Combine(ctx.WorkDir, "empty");
        string captures = Path.Combine(ctx.WorkDir, "captures");
        Directory.CreateDirectory(empty);
        var expectedRecent = MakeCaptures(captures, 11);
        var area = TestWindows.CentredRect(1240, 860);
        Window? backdrop = null;
        WorkspaceItem? loaded = null;
        try
        {
            backdrop = TestWindows.ShowSolid(ctx, area, HomeTestKit.Backdrop, topmost: false);
            using (HomeTestKit.UseCapturesFolder(ctx, empty))
            {
                ui.Workspace.Select(null);
                var window = HomeTestKit.Open(ctx, ui, new PointI(area.X + 70, area.Y + 70));
                ctx.Check(window.Title == AppInfo.Name, "the window is titled with the app name");
                ctx.Check(window.ShowInTaskbar, "the main window has a taskbar button");
                ctx.Check(window.MinWidth >= 800 && window.MinHeight >= 520 && window.ResizeMode == ResizeMode.CanResize, "resizable with a minimum size");

                var large = window.Sidebar.LargeButtons;
                var expectedLarge = HomeSidebar.LargeIds.Where(id => services.FindAction(id) != null).ToList();
                ctx.Check(large.Select(b => (string)b.Tag).SequenceEqual(expectedLarge),
                    "large buttons: " + string.Join(", ", large.Select(b => (string)b.Tag)));
                ctx.Check(large.All(b => b.ActualHeight >= 54 && Math.Abs(b.ActualWidth - large[0].ActualWidth) < 0.5), "large buttons are full width and about 56 px high");
                ctx.Check(large.FirstOrDefault()?.Style == (Style)window.FindResource("AccentButtonStyle"), "Capture region is the accent button");
                var compact = window.Sidebar.CompactButtons.Select(b => (string)b.Tag).ToList();
                ctx.Check(HomeSidebar.CompactIds.Where(id => services.FindAction(id) != null).All(compact.Contains), "the compact list has open, paste, pin and quick capture");
                var all = services.Actions.Where(a => a.Group == ActionGroups.Capture || a.Group == ActionGroups.Tools).ToList();
                var tiles = window.Tiles;
                ctx.Check(tiles.Count == all.Count && all.All(a => tiles.Any(t => (string)t.Tag == a.Id)), "one button per capture and tool action (" + tiles.Count + " of " + all.Count + ")");
                ctx.Check(tiles.All(t => t.Focusable && t.IsTabStop), "every button is reachable with the keyboard");
                int withShortcut = tiles.Count(t => FindVisual<KeyCaps>(t) != null);
                int withHotkey = all.Count(a => a.AllowHotkey && services.GetHotkey(a.Id) != null);
                ctx.Check(withShortcut == withHotkey, "buttons show key caps exactly for actions with a shortcut (" + withShortcut + " of " + withHotkey + ")");
                var quick = services.FindAction(ActionIds.CaptureRegionEdit);
                ctx.Check(quick?.Title == "Quick capture" && quick.DefaultHotkey == "Ctrl+Shift+PrintScreen" && quick.Description.Length > 0,
                    "capture.region.edit is Quick capture on Ctrl+Shift+PrtScn, with a description");
                ctx.Check(window.ChangeShortcutsButton.IsVisible, "the sidebar offers Change shortcuts");
                ctx.Check(window.EmptyStateShown && !window.Editor.IsVisible, "with nothing loaded the empty state is shown");

                ctx.WaitUntil(() => window.RecentLoads > 0, TimeSpan.FromSeconds(5));
                Snapshots(ctx, window, "empty");

                window.DismissStartMenuOffer();
                ctx.DoEvents();
                ctx.Check(services.Settings.General.StartMenuOfferDone && !window.StartMenuOffer.IsOpen, "dismissing the Start menu offer closes it for good");

                services.Settings.Capture.SaveFolder = captures;
                int loads = window.RecentLoads;
                window.RefreshRecent();
                ctx.Require(ctx.WaitUntil(() => window.RecentLoads > loads, TimeSpan.FromSeconds(10)), "the recent captures load");
                var folderEntries = window.RecentItems.Select(b => (RecentEntry)b.Tag).Where(e => e.Item == null).ToList();
                var shown = folderEntries.Select(e => e.Path).ToList();
                ctx.Check(shown.SequenceEqual(expectedRecent), "the 8 newest captures are shown after this run's items, newest first, recordings included (got " + shown.Count + ")");
                ctx.Check(folderEntries.Count(e => e.IsRecording) == 1, "the recording is in the row, marked as one");
                ctx.Check(window.RecentItems.All(b => b.ContextMenu?.Items.OfType<MenuItem>().Any(m => (string)m.Header == "Delete") == true),
                    "every recent item offers Delete");
                ctx.Check(window.RecentItems.Where(b => !((RecentEntry)b.Tag).IsRecording).All(b =>
                    b.ContextMenu!.Items.OfType<MenuItem>().Select(m => (string)m.Header).SequenceEqual(new[] { "Copy", "Pin", "Show in folder", "Delete" })),
                    "an image has Copy, Pin, Show in folder and Delete");
                ctx.Check(window.RecentItems.All(b => b.ActualHeight >= 110), "thumbnails are large enough to recognise (" + window.RecentItems.FirstOrDefault()?.ActualHeight + " px)");

                var image = CrispShot.Features.Editor.EditorTestKit.Screenshot(1280, 760);
                loaded = ui.Workspace.AddImage(image, null);
                loaded.Session!.Controller.Add(new CrispShot.Core.Annotations.ArrowAnnotation { Start = new CrispShot.Core.Annotations.PointD(700, 500), End = new CrispShot.Core.Annotations.PointD(420, 220), Shadow = true });
                loaded.Session.Controller.Add(new CrispShot.Core.Annotations.StepAnnotation { Center = new CrispShot.Core.Annotations.PointD(380, 190) });
                ctx.PumpFor(TimeSpan.FromMilliseconds(300));
                ctx.Check(window.Editor.IsVisible && window.Editor.Session == loaded.Session && !window.EmptyStateShown, "a loaded capture shows in the editor pane");
                var first = window.RecentItems.FirstOrDefault();
                ctx.Check(first != null && ((RecentEntry)first.Tag).Item == loaded, "the loaded capture leads the Recent row, highlighted");
                Snapshots(ctx, window, "loaded");

                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                ctx.DoEvents();
                ctx.PumpFor(TimeSpan.FromMilliseconds(300));
                ctx.SaveSnapshot("home-minimum-size", ScreenCapturer.Capture(WindowUtil.GetBoundsPhysical(window)));
                ctx.Check(window.Editor.ActualHeight > 200, "at the minimum size the editor keeps room (" + window.Editor.ActualHeight + " px)");
                ui.Workspace.Select(null);
                ctx.DoEvents();
                ctx.SaveSnapshot("home-minimum-size-empty", ScreenCapturer.Capture(WindowUtil.GetBoundsPhysical(window)));
            }
        }
        finally
        {
            if (loaded != null) ui.Workspace.Remove(loaded);
            HomeTestKit.Close(ctx, ui);
            backdrop?.Close();
            ctx.DoEvents();
        }
    }

    private static void Snapshots(SelfTestContext ctx, HomeWindow window, string state)
    {
        SettingsSelfTestSupport.ForEachTheme(ctx, theme =>
        {
            ctx.PumpFor(TimeSpan.FromMilliseconds(300));
            var bounds = WindowUtil.GetBoundsPhysical(window);
            ctx.SaveSnapshot("home-screen-" + state + "-" + theme, ScreenCapturer.Capture(bounds.Inflate(24, 24)));
            ctx.SaveSnapshot("home-rendered-" + state + "-" + theme, window);
        });
    }

    /// <summary>Writes <paramref name="count"/> small PNGs, half in a monthly subfolder, plus a
    /// recording; returns the 8 newest capture paths (the recording first), newest first.</summary>
    private static List<string> MakeCaptures(string folder, int count)
    {
        string month = Path.Combine(folder, "2026-12");
        Directory.CreateDirectory(month);
        var paths = new List<string>();
        var start = DateTime.UtcNow.AddHours(-1);
        for (int i = 0; i < count; i++)
        {
            var image = new PixelBuffer(320, i % 3 == 0 ? 900 : 180);
            image.Fill(0xFF000000u | (uint)(0x203040 + i * 0x0F0A05));
            string path = Path.Combine(i % 2 == 0 ? folder : month, "Capture " + i.ToString("00") + ".png");
            ImageCodec.SavePng(image, path);
            File.SetLastWriteTimeUtc(path, start.AddMinutes(i));
            paths.Add(path);
        }
        string recording = Path.Combine(month, "Recording.mp4");
        File.WriteAllBytes(recording, new byte[16]);
        File.SetLastWriteTimeUtc(recording, start.AddMinutes(count + 1));
        paths.Add(recording);
        paths.Reverse();
        return paths.Take(8).ToList();
    }

    internal static T? FindVisual<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var found = FindVisual<T>(child);
            if (found != null) return found;
        }
        return null;
    }
}

/// <summary>A tile click hides the window, and the action starts only once the window is off the
/// screen: the screen there shows what is behind it.</summary>
internal sealed class HomeTileHidesSelfTest : ISelfTest
{
    public string Name => "Home.TileHidesFirst";

    public void Run(SelfTestContext ctx)
    {
        var ui = HomeTestKit.Ui(ctx);
        var area = TestWindows.CentredRect(820, 600);
        Window? backdrop = null;
        try
        {
            backdrop = TestWindows.ShowSolid(ctx, area, HomeTestKit.Backdrop, topmost: false);
            var window = HomeTestKit.Open(ctx, ui, new PointI(area.X + 20, area.Y + 20));
            var bounds = WindowUtil.GetBoundsPhysical(window);
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            string? ran = null;
            bool visibleWhenRun = true;
            uint pixelWhenRun = 0;
            var centre = new RectI(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2, 1, 1);
            window.ActionRunner = id =>
            {
                ran = id;
                visibleWhenRun = window.IsVisible || HomeNative.IsWindowVisible(hwnd);
                pixelWhenRun = ScreenCapturer.Capture(centre).GetPixel(0, 0);
            };
            ctx.Check(!TestWindows.Near(ScreenCapturer.Capture(centre).GetPixel(0, 0), HomeTestKit.Backdrop, 6), "before the click the window covers the backdrop");
            var tile = window.Tiles.First();
            tile.Focus();
            // Activate the tile the way the keyboard does, which raises Click.
            var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(tile);
            ((System.Windows.Automation.Provider.IInvokeProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
            ctx.Require(ctx.WaitUntil(() => ran != null, TimeSpan.FromSeconds(3)), "the tile runs its action");
            ctx.Check(ran == (string)tile.Tag, "the tile runs its own action");
            ctx.Check(!visibleWhenRun, "the window is hidden when the action starts");
            ctx.Check(TestWindows.Near(pixelWhenRun, HomeTestKit.Backdrop, 8),
                "the screen behind the window is visible when the action starts (got #" + (pixelWhenRun & 0xFFFFFF).ToString("X6") + ")");
            ctx.Check(ui.Window == window, "a tile hides the window without closing it");
            ui.Show();
            ctx.DoEvents();
            ctx.Check(window.IsVisible, "showing it again brings the same window back");
        }
        finally
        {
            HomeTestKit.Close(ctx, ui);
            backdrop?.Close();
            ctx.DoEvents();
        }
    }
}

/// <summary>What each kind of start shows (the decision is unit-tested in Core; this checks the
/// shell carries it out), the tray click choice and the close-to-tray hint.</summary>
internal sealed class HomeLaunchSelfTest : ISelfTest
{
    public string Name => "Home.Launch";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var ui = HomeTestKit.Ui(ctx);
        try
        {
            HomeTestKit.Close(ctx, ui);
            AppHost.Route(services, CommandLineParser.Parse(new[] { "--autostart" }));
            ctx.DoEvents();
            ctx.Check(ui.Window == null, "a sign-in start opens no window");

            // What a second start with no arguments delivers to the running instance.
            AppHost.Route(services, CommandLineParser.Parse(CommandLineRequest.None().ToArguments()));
            ctx.DoEvents();
            ctx.Check(ui.Window != null && ui.Window.IsVisible, "a start with no arguments shows the main window");
            var window = ui.Window;
            window?.Hide();
            AppHost.Route(services, CommandLineParser.Parse(new string[0]));
            ctx.DoEvents();
            ctx.Check(ui.Window == window && window?.IsVisible == true, "a start while it is hidden shows the same window again");

            ctx.Check(BuiltInActions.ForTrayClick(TrayClickAction.OpenMainWindow) == ActionIds.OpenMainWindow, "the tray click choice Open main window opens it");
            var menu = services.Tray.CreateMenu();
            ctx.Check(menu.Items.OfType<MenuItem>().FirstOrDefault()?.Tag as string == ActionIds.OpenMainWindow, "Open " + AppInfo.Name + " is the first tray menu item");

            services.Store.Update(s => s.General.CloseToTrayHintShown = false);
            HomeTestKit.Close(ctx, ui);
            ctx.Check(services.Settings.General.CloseToTrayHintShown, "closing the window the first time shows the still-running message once");
        }
        finally
        {
            HomeTestKit.Close(ctx, ui);
        }
    }
}

/// <summary>The AppUserModelID, the jump list and the Start menu shortcut (in a test folder,
/// never the real Start menu).</summary>
internal sealed class HomeTaskbarSelfTest : ISelfTest
{
    public string Name => "Home.Taskbar";

    public void Run(SelfTestContext ctx)
    {
        string? id = AppIdentity.Current;
        ctx.Check(id == AppInfo.AppUserModelId, "the process AppUserModelID is " + AppInfo.AppUserModelId + " (got " + (id ?? "none") + ")");

        var tasks = AppJumpList.Read(AppJumpList.Current);
        ctx.Check(tasks.Select(t => t.Key).SequenceEqual(AppJumpList.Tasks.Select(t => t.Key)),
            "the jump list holds " + string.Join(", ", AppJumpList.Tasks.Select(t => t.Key)) + " (got " + string.Join(", ", tasks.Select(t => t.Key)) + ")");
        ctx.Check(tasks.Select(t => t.Value).SequenceEqual(AppJumpList.Tasks.Select(t => (string?)t.Value)), "each jump list task starts its action's command verb");

        string link = Path.Combine(ctx.WorkDir, "Start Menu", "Programs", AppInfo.Name + ".lnk");
        ctx.Require(StartMenuShortcut.Create(link, Paths.ExePath, AppInfo.AppUserModelId), "the shortcut is written");
        ctx.Check(StartMenuShortcut.Exists(link), "the shortcut file exists");
        var info = StartMenuShortcut.Read(link);
        ctx.Require(info != null, "the shortcut reads back");
        ctx.Check(string.Equals(info!.Target, Paths.ExePath, StringComparison.OrdinalIgnoreCase), "the shortcut starts this exe");
        ctx.Check(info.AppUserModelId == AppInfo.AppUserModelId, "the shortcut carries the app's AppUserModelID (got " + (info.AppUserModelId ?? "none") + ")");
        ctx.Check(StartMenuShortcut.IsCurrent(link), "a shortcut to this exe needs no repair");

        string other = Path.Combine(ctx.WorkDir, "Other.exe");
        File.Copy(Paths.ExePath, other, true);
        ctx.Check(StartMenuShortcut.Create(link, other, AppInfo.AppUserModelId) && !StartMenuShortcut.IsCurrent(link), "a shortcut to a moved exe is detected");

        ctx.Check(StartMenuShortcut.Remove(link) && !StartMenuShortcut.Exists(link), "the shortcut is removed");
        ctx.Check(StartMenuShortcut.Read(link) == null, "a missing shortcut reads as none");
        ctx.Note("Real Start menu shortcut present: " + StartMenuShortcut.Exists(StartMenuShortcut.DefaultPath) + " (not modified by the self-test).");
    }
}
