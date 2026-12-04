using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Core.Packaging;
using CrispShot.Core.Settings;
using CrispShot.Features.Home;
using CrispShot.Features.Settings;
using CrispShot.Platform;
using CrispShot.SelfTest.Foundation;
using CrispShot.Shell;

namespace CrispShot.SelfTest;

/// <summary>
/// The Microsoft Store (MSIX) edition, run from the installed package by CI (PLAN 11.3):
/// <c>crispshot.exe --selftest &lt;dir&gt; --filter Store.Packaged</c> through the app execution alias.
/// Skipped for the portable exe.
/// </summary>
[SelfTestTimeout(120)]
internal sealed class StorePackagedSelfTest : ISelfTest
{
    public string Name => "Store.Packaged";

    public void Run(SelfTestContext ctx)
    {
        if (!PackageInfo.IsPackaged) ctx.Skip("Not running from the Store package (this is the portable exe).");
        var services = ctx.Services;
        ctx.Note("Package: " + PackageInfo.FullName);

        // Package detected, and every portable behaviour is off.
        var edition = PackageInfo.Edition;
        ctx.Check(edition.IsPackaged && edition.UsesStartupTask && !edition.UsesRunKey && !edition.OffersStartMenuShortcut &&
                  !edition.TakesOverOlderCopies && !edition.AllowsPortableSettings, "the package is detected and the Store behaviour applies");
        ctx.Check(!Paths.IsPortable, "portable mode is off");
        ctx.Check(AppIdentity.Current == null, "the package's own AppUserModelID is kept (none set by the app: " + (AppIdentity.Current ?? "none") + ")");
        ctx.Check(edition.EditionLabel == "Microsoft Store edition", "About shows the Microsoft Store edition");

        // The startup task from the manifest is reachable and reports a state.
        string? runBefore = Autostart.RunValue;
        StartupTaskState state = StartupTaskState.Disabled;
        try
        {
            state = PackagedStartup.GetState();
            ctx.Note("Startup task " + PackagedStartup.TaskId + " state: " + state + ".");
        }
        catch (Exception ex)
        {
            ctx.Require(false, "the startup task is reachable (" + ex.GetType().Name + ": " + ex.Message + ")");
        }
        var toggle = Autostart.Toggle;
        ctx.Check(toggle.IsOn == (state == StartupTaskState.Enabled || state == StartupTaskState.EnabledByPolicy), "the switch mirrors the startup task");
        if (state == StartupTaskState.Disabled)
        {
            // Enable then disable through the same path the settings switch takes.
            ctx.Check(Autostart.Set(true), "Start with Windows turns on through the startup task");
            ctx.Check(PackagedStartup.GetState() == StartupTaskState.Enabled && Autostart.IsEnabled, "the startup task reports Enabled");
            ctx.Check(Autostart.RunValue == null, "turning it on wrote no HKCU Run value");
            ctx.Check(Autostart.Set(false), "Start with Windows turns off again");
            ctx.Check(PackagedStartup.GetState() == StartupTaskState.Disabled && !Autostart.IsEnabled, "the startup task reports Disabled");
        }
        else
        {
            ctx.Note("The startup task was not toggled: Windows reports " + state + ".");
        }
        ctx.Check(Autostart.RunValue == null, "no HKCU Run value exists" + (runBefore != null ? " (one existed before the test)" : ""));
        ctx.Check(Autostart.RegisteredCommand == null && Autostart.PointsToThisExe, "the Run value is ignored by the package");

        StartMenuOfferHidden(ctx, services);
        SettingsHideStartMenu(ctx, services);
        RegionCaptureToFile(ctx, services);
    }

    private static void StartMenuOfferHidden(SelfTestContext ctx, AppServices services)
    {
        if (!(services.MainWindow is HomeUi ui))
        {
            ctx.Check(false, "the Home module provides the main window");
            return;
        }
        var general = services.Settings.General;
        bool offerDone = general.StartMenuOfferDone;
        bool inStart = general.ShowInStartMenu;
        try
        {
            // The state in which the portable exe shows the offer.
            general.StartMenuOfferDone = false;
            general.ShowInStartMenu = false;
            ui.Show();
            ctx.DoEvents();
            var window = ui.Window;
            ctx.Require(window != null && window.IsVisible, "the main window opens");
            services.Store.Save();
            ctx.DoEvents();
            ctx.Check(!window!.StartMenuOffer.IsOpen, "the Add to Start menu offer is hidden");
            ctx.SaveSnapshot("store-main-window", window);
        }
        finally
        {
            general.StartMenuOfferDone = offerDone;
            general.ShowInStartMenu = inStart;
            ui.Window?.Close();
            ctx.DoEvents();
        }
        ctx.Check(!StartMenuShortcut.Exists(StartMenuShortcut.DefaultPath), "no Start menu shortcut file was written");
    }

    private static void SettingsHideStartMenu(SelfTestContext ctx, AppServices services)
    {
        if (!(services.SettingsUi is SettingsUi ui))
        {
            ctx.Check(false, "the settings module provides the settings window");
            return;
        }
        try
        {
            ui.Show("General");
            ctx.DoEvents();
            var window = ui.Window;
            ctx.Require(window != null && window.IsVisible, "the settings window opens");
            var general = window!.Pages.OfType<SectionPage>().FirstOrDefault(p => p.Section.SectionType == typeof(GeneralSettings));
            ctx.Require(general != null, "the General page exists");
            _ = general!.Content;
            ctx.DoEvents();
            ctx.Check(general.FindEditor(nameof(GeneralSettings.ShowInStartMenu)) == null, "Settings has no Show in Start menu switch");
            ctx.Check(general.FindEditor(nameof(GeneralSettings.StartWithWindows)) != null, "Settings has the Start with Windows switch");
            ui.Show("about");
            ctx.DoEvents();
            ctx.SaveSnapshot("store-about", window);
        }
        finally
        {
            ui.Window?.Close();
            ctx.DoEvents();
        }
    }

    private static void RegionCaptureToFile(SelfTestContext ctx, AppServices services)
    {
        var capture = services.Settings.Capture;
        bool oldToast = capture.ShowToast;
        capture.ShowToast = false;
        var colour = Color.FromRgb(0x2E, 0x8B, 0x57);
        var rect = TestWindows.CentredRect(240, 160);
        Window? solid = null;
        try
        {
            solid = TestWindows.ShowSolid(ctx, rect, colour);
            var image = services.Capture.CaptureScreen(rect, includeCursor: false);
            ctx.Check(image.Width == rect.Width && image.Height == rect.Height, "the region capture has the region's size");
            ctx.Check(TestWindows.Near(image.GetPixel(rect.Width / 2, rect.Height / 2), colour, 12), "the region capture shows the screen");
            var result = new CaptureResult(image, CaptureKind.Region, rect);
            services.Capture.Complete(result);
            ctx.Require(ctx.WaitUntil(() => result.WhenSaved.IsCompleted, TimeSpan.FromSeconds(10)), "the save finishes");
            string? path = result.WhenSaved.Result;
            string folder = Paths.ResolveCaptureFolder(capture);
            ctx.Require(path != null && File.Exists(path), "the capture is saved to a file");
            ctx.Check(path!.StartsWith(folder, StringComparison.OrdinalIgnoreCase), "saved in the captures folder (" + folder + ")");
            var saved = ImageCodec.Load(path);
            ctx.Check(saved.Width == rect.Width && saved.Height == rect.Height, "the saved file holds the capture");
            ctx.Note("Saved " + Path.GetFileName(path) + " (" + new FileInfo(path).Length + " bytes).");
        }
        finally
        {
            solid?.Close();
            capture.ShowToast = oldToast;
            ctx.DoEvents();
        }
    }
}
