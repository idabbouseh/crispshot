using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CrispShot.Core.Geometry;
using CrispShot.Core.Settings;
using CrispShot.Features.Settings;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.SelfTest.Foundation;

namespace CrispShot.Features.Home;

/// <summary>The "What's new" note: it opens after an update to a version with a note, lists that
/// version's items, closes for good with "Got it" or its close button, and stays shut on a fresh
/// install. Snapshots in both themes.</summary>
[SelfTestTimeout(90)]
internal sealed class HomeWhatsNewSelfTest : ISelfTest
{
    public string Name => "Home.WhatsNew";

    public void Run(SelfTestContext ctx)
    {
        var general = ctx.Services.Settings.General;
        var release = WhatsNew.ToShow(AppInfo.Version, "", firstRunDone: true);
        if (release == null) ctx.Skip("Version " + AppInfo.Version + " has no What's new note.");

        var ui = HomeTestKit.Ui(ctx);
        var area = TestWindows.CentredRect(1240, 860);
        try
        {
            var window = HomeTestKit.Open(ctx, ui, new PointI(area.X + 70, area.Y + 70));
            var note = window.WhatsNewNote;
            ctx.Check(!note.IsOpen, "the note is closed when this version's note was already seen");

            // An update from 0.4.x: settings have no seen version.
            general.WhatsNewSeenVersion = "";
            window.UpdateWhatsNew();
            ctx.DoEvents();
            ctx.Check(note.IsOpen && note.IsVisible, "after an update the note opens in the main window");
            ctx.Check(note.Title == "What's new in " + AppInfo.Name + " " + release!.Version, "the title names the version: " + note.Title);
            var lines = note.Message.Split('\n');
            ctx.Check(lines.Length == release.Items.Count && lines.All(l => l.StartsWith("• ", StringComparison.Ordinal)),
                "one bullet per item (" + lines.Length + ")");
            ctx.Check(window.WhatsNewGotIt.IsVisible && (string)window.WhatsNewGotIt.Content == "Got it", "the note offers Got it");
            ctx.Check(note.ActualHeight < window.ActualHeight / 3, "the note leaves room for the window (" + (int)note.ActualHeight + " px)");
            SettingsSelfTestSupport.ForEachTheme(ctx, theme =>
            {
                ctx.PumpFor(TimeSpan.FromMilliseconds(300));
                ctx.SaveSnapshot("home-whats-new-" + theme, window);
            });

            window.WhatsNewGotIt.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            ctx.DoEvents();
            ctx.Check(!note.IsOpen && general.WhatsNewSeenVersion == AppInfo.Version, "Got it closes the note and records the version");
            window.UpdateWhatsNew();
            ctx.Check(!note.IsOpen, "a closed note stays closed");

            // The close button does the same.
            general.WhatsNewSeenVersion = "0.4.1";
            window.UpdateWhatsNew();
            ctx.DoEvents();
            var close = note.Template.FindName("PART_CloseButton", note) as Button;
            ctx.Require(note.IsOpen && close != null && close.IsVisible, "an older seen version opens the note, with a close button");
            close!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            ctx.DoEvents();
            ctx.Check(!note.IsOpen && general.WhatsNewSeenVersion == AppInfo.Version, "the close button closes the note for good");

            // A fresh install: the welcome runs instead and records the version.
            general.WhatsNewSeenVersion = "";
            general.FirstRunDone = false;
            window.UpdateWhatsNew();
            ctx.Check(!note.IsOpen, "a fresh install shows no note");
        }
        finally
        {
            general.FirstRunDone = true;
            general.WhatsNewSeenVersion = AppInfo.Version;
            HomeTestKit.Close(ctx, ui);
        }
    }
}
