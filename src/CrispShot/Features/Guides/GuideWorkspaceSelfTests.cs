using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Imaging;
using CrispShot.Features.Home;
using CrispShot.Features.Ocr;
using CrispShot.Features.Settings;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.SelfTest.Foundation;
using CrispShot.Shell;

namespace CrispShot.Features.Guides;

/// <summary>Builds guides whose steps are rendered text, and opens them in the main window.</summary>
internal static class GuideWorkspaceKit
{
    public const string Email = "anna.berg@example.com", Phone = "+1 425 555 0142", Number = "48213977", Term = "Bluefin";

    public static readonly string[][] SensitiveLines =
    {
        new[] { "Send the weekly report to " + Email, "Call " + Phone + " if the upload fails" },
        new[] { "Order number " + Number + " is ready to ship", "Project " + Term + " starts next week" },
        new[] { "Click Save to finish the task", "Nothing here needs hiding" },
    };

    public static PixelBuffer RenderLines(IEnumerable<string> lines)
    {
        var panel = new StackPanel { Background = Brushes.White, Width = 720 };
        foreach (var line in lines)
        {
            panel.Children.Add(new TextBlock
            {
                Text = line,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 22,
                Foreground = Brushes.Black,
                Margin = new Thickness(20, 10, 20, 10),
            });
        }
        panel.Measure(new Size(720, double.PositiveInfinity));
        panel.Arrange(new Rect(panel.DesiredSize));
        panel.UpdateLayout();
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth), (int)Math.Ceiling(panel.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(panel);
        rtb.Freeze();
        var buffer = ImageCodec.FromBitmapSource(rtb);
        ImageOps.MakeOpaque(buffer);
        return buffer;
    }

    /// <summary>Three image steps (the first with a click marker and a rectangle) and a note.</summary>
    public static GuideDocument Make(GuideMode mode = GuideMode.HowTo)
    {
        var guide = new Guide { Title = "Send the weekly report", Mode = mode, Created = new DateTime(2026, 12, 1, 9, 30, 0) };
        var content = new MemoryStepContent();
        string[] titles = { "Click **Send** to mail " + GuideWorkspaceKit.Email + ".", "Open the **Orders** list.", "Click **Save**." };
        for (int i = 0; i < SensitiveLines.Length; i++)
        {
            var image = RenderLines(SensitiveLines[i]);
            var step = new GuideStep { Title = titles[i], Time = guide.Created.AddSeconds(20 * i), ImageWidth = image.Width, ImageHeight = image.Height };
            guide.Steps.Add(step);
            content.SetPng(step.Id, ImageCodec.EncodePng(image));
            if (i == 0)
            {
                var doc = new AnnotationDocument(image.Size);
                new AddCommand(new ClickMarkerAnnotation { Center = new PointD(image.Width - 60.5, 30.5) }).Apply(doc);
                new AddCommand(new RectangleAnnotation { Rect = new RectD(10, 6, 200, 40) }).Apply(doc);
                content.SetAnnotationsJson(step.Id, AnnotationSerializer.ToJson(doc));
                step.Click = new PointI(image.Width - 61, 30);
            }
            if (i == 1) guide.Steps.Add(new GuideStep { IsNote = true, Title = "Check that the order is **complete**.", Time = step.Time });
        }
        return GuideDocument.From(guide, content);
    }

    public static GuideHost Host(SelfTestContext ctx)
    {
        var host = ctx.Services.GuideWorkspace as GuideHost;
        ctx.Require(host != null, "the Guide module installed the guide workspace");
        return host!;
    }

    public static void Wait(SelfTestContext ctx, Task task, string what, int seconds = 30)
    {
        ctx.Require(ctx.WaitUntil(() => task.IsCompleted, TimeSpan.FromSeconds(seconds)), what + " finishes");
        if (task.IsFaulted) ctx.Require(false, what + " failed: " + task.Exception?.GetBaseException().GetType().Name + " " + task.Exception?.GetBaseException().Message);
    }

    public static T Wait<T>(SelfTestContext ctx, Task<T> task, string what, int seconds = 30)
    {
        Wait(ctx, (Task)task, what, seconds);
        return task.Result;
    }

    /// <summary>Opens <paramref name="doc"/> in the main window at a fixed place over a backdrop.</summary>
    public static (HomeWindow Window, GuideView View) Open(SelfTestContext ctx, GuideDocument doc, RectI area, Window? backdrop = null)
    {
        var ui = HomeTestKit.Ui(ctx);
        var host = Host(ctx);
        Wait(ctx, host.OpenDocumentAsync(doc), "opening the guide");
        var window = HomeTestKit.Open(ctx, ui, new PointI(area.X + 40, area.Y + 40));
        if (backdrop != null) TestWindows.PlaceBehind(ctx, backdrop, window);
        var view = window.GuideView;
        ctx.Require(view != null, "the main window has a Guide view");
        ctx.DoEvents();
        return (window, view!);
    }

    public static void Close(SelfTestContext ctx)
    {
        var host = Host(ctx);
        host.Close();
        var ui = HomeTestKit.Ui(ctx);
        HomeTestKit.Close(ctx, ui);
        ctx.DoEvents();
    }

    /// <summary>Uses a test autosave folder for the duration of a test.</summary>
    public static IDisposable UseAutosaveFolder(SelfTestContext ctx)
    {
        string folder = Path.Combine(ctx.WorkDir, "autosave");
        Directory.CreateDirectory(folder);
        GuideFiles.AutosaveFolderOverride = folder;
        return new Restore(() => GuideFiles.AutosaveFolderOverride = null);
    }

    /// <summary>Pixels in <paramref name="r"/> (shrunk by 3) that are not black.</summary>
    public static int NotBlack(PixelBuffer image, RectI r)
    {
        var inner = r.Inflate(-3, -3).Intersect(new RectI(0, 0, image.Width, image.Height));
        int count = 0;
        for (int y = inner.Y; y < inner.Bottom; y++)
            for (int x = inner.X; x < inner.Right; x++)
                if ((image.GetPixel(x, y) & 0x00FFFFFF) > 0x00202020) count++;
        return inner.IsEmpty ? -1 : count;
    }

    private sealed class Restore : IDisposable
    {
        private readonly Action _action;
        public Restore(Action action) => _action = action;
        public void Dispose() => _action();
    }
}

/// <summary>The Guide view with a guide loaded, in both modes and both themes (rendered and on
/// screen); reorder, delete, insert note, edit a title, undo; evidence fields survive a save.</summary>
[SelfTestTimeout(180)]
internal sealed class GuideViewSelfTest : ISelfTest
{
    public string Name => "Guides.View";

    public void Run(SelfTestContext ctx)
    {
        var host = GuideWorkspaceKit.Host(ctx);
        var area = TestWindows.CentredRect(1240, 860);
        Window? backdrop = null;
        using var captures = HomeTestKit.UseCapturesFolder(ctx, Path.Combine(ctx.WorkDir, "captures"));
        using var autosave = GuideWorkspaceKit.UseAutosaveFolder(ctx);
        try
        {
            backdrop = TestWindows.ShowSolid(ctx, area, HomeTestKit.Backdrop, topmost: false);
            var doc = GuideWorkspaceKit.Make();
            var (window, view) = GuideWorkspaceKit.Open(ctx, doc, area, backdrop);
            var ids = doc.Guide.Steps.Select(s => s.Id).ToList();
            ctx.Check(window.GuideShown, "a finished or opened guide shows in the main window");
            ctx.Check(view.Steps.Items.Count == 4, "one list item per step and note (" + view.Steps.Items.Count + ")");
            ctx.Check(view.Session != null && view.SelectedId == ids[0], "the first step is selected and its image is in the editor");
            ctx.Check(view.Session?.Controller.Document.Items.OfType<ClickMarkerAnnotation>().Count() == 1, "the click marker is an editable annotation");
            ctx.Check(view.StepTitle.Markup == doc.Guide.Steps[0].Title, "the title box holds the step title");
            var firstItem = (ListBoxItem)view.Steps.Items[0];
            bool bold = FindAll<TextBlock>(firstItem).Any(t => t.Inlines.OfType<Run>().Any(r => r.Text == "Send" && r.FontWeight == FontWeights.SemiBold));
            ctx.Check(bold, "the step list shows the **bold** run as bold");
            var titleRuns = view.StepTitle.Document.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).ToList();
            ctx.Check(titleRuns.Any(r => r.Text == "Send" && r.FontWeight == FontWeights.Bold), "the title box shows the bold run as bold");

            Snapshots(ctx, window, "howto");
            view.EvidenceMode.IsChecked = true;
            ctx.DoEvents();
            ctx.Check(doc.Guide.Mode == GuideMode.TestEvidence, "the switch changes the guide to test evidence");
            ctx.Check(view.EvidencePanel.IsVisible && view.GuideFields.IsVisible, "test evidence shows the step and guide fields");
            Snapshots(ctx, window, "evidence");

            // Edits and undo.
            view.MoveStep(ids[2], 0);
            ctx.Check(doc.Guide.Steps[0].Id == ids[2], "a step moves to the top");
            view.Undo();
            ctx.Check(doc.Guide.Steps.Select(s => s.Id).SequenceEqual(ids), "undo puts it back");
            view.DeleteStep(ids[1]);
            ctx.Check(doc.Guide.Steps.Count == 3 && doc.Guide.IndexOf(ids[1]) < 0 && view.Steps.Items.Count == 3, "Delete removes the step");
            view.Undo();
            ctx.Check(doc.Guide.Steps.Select(s => s.Id).SequenceEqual(ids), "undo brings the deleted step back");
            view.InsertNote(ids[0], below: true);
            ctx.Check(doc.Guide.Steps.Count == 5 && doc.Guide.Steps[1].IsNote, "Insert note below adds a note after the step");
            view.Undo();
            view.InsertNote(ids[0], below: false);
            ctx.Check(doc.Guide.Steps[0].IsNote, "Insert note above adds a note before the step");
            view.Undo();
            ctx.Check(doc.Guide.Steps.Count == 4, "undo removes the inserted notes");
            view.Select(ids[0]);
            string original = doc.Guide.Steps[0].Title;
            view.StepTitle.Markup = "Click **OK** to close the dialog.";
            view.CommitAll();
            ctx.Check(doc.Guide.Steps[0].Title == "Click **OK** to close the dialog.", "editing the title box changes the step title");
            ctx.Check(doc.Stack.UndoName == "Edit step title", "the edit is one undo step (" + doc.Stack.UndoName + ")");
            view.Undo();
            ctx.Check(doc.Guide.Steps[0].Title == original && view.StepTitle.Markup == original, "undo restores the title");

            // Evidence fields survive save and open.
            view.Select(ids[3]);
            view.Expected.Text = "The dialog closes";
            view.Actual.Text = "The dialog closed";
            view.StatusBox.SelectedIndex = (int)StepStatus.Fail;
            view.Comment.Text = "Took 3 s";
            view.Tester.Text = "QA team";
            view.EnvironmentBox.Text = "Test VM";
            view.TestCase.Text = "TC-12";
            view.CommitAll();
            string path = Path.Combine(ctx.WorkDir, "evidence" + GuidePackage.Extension);
            ctx.Require(GuideWorkspaceKit.Wait(ctx, host.SaveToAsync(path), "saving the guide"), "the guide saves");
            var (loaded, _) = GuideFiles.Read(path);
            var s3 = loaded.Find(ids[3]);
            ctx.Check(loaded.Mode == GuideMode.TestEvidence && loaded.Tester == "QA team" && loaded.Environment == "Test VM" && loaded.TestCase == "TC-12", "guide-level evidence fields round-trip");
            ctx.Check(s3 != null && s3.Expected == "The dialog closes" && s3.Actual == "The dialog closed" && s3.Status == StepStatus.Fail && s3.Comment == "Took 3 s", "step evidence fields round-trip");
            ctx.Check(!doc.IsDirty, "saving clears the unsaved state");
            ctx.SaveSnapshot("guide-view-evidence-filled", window);
        }
        finally
        {
            GuideWorkspaceKit.Close(ctx);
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
            ctx.SaveSnapshot("guide-screen-" + state + "-" + theme, ScreenCapturer.Capture(bounds.Inflate(24, 24)));
            ctx.SaveSnapshot("guide-rendered-" + state + "-" + theme, window);
        });
    }

    internal static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in FindAll<T>(child)) yield return d;
        }
    }
}

/// <summary>Flow 5 and 7: the check finds an email, a phone number, a long number and an
/// always-hide term; Hide selected makes them solid in the flattened image and replaces the text
/// in titles; a saved and reopened guide has the hidden pixels burned in, no redaction left, and
/// its other markup still editable.</summary>
[SelfTestTimeout(180)]
internal sealed class GuideSensitiveDataSelfTest : ISelfTest
{
    public string Name => "Guides.SensitiveData";

    public void Run(SelfTestContext ctx)
    {
        if (WindowsOcr.UnavailableReason is string reason) ctx.Skip("Windows text recognition is not available: " + reason);
        if (WindowsOcr.GetLanguages().Count == 0) ctx.Skip("No text recognition language is installed.");
        var host = GuideWorkspaceKit.Host(ctx);
        var area = TestWindows.CentredRect(1240, 860);
        Window? backdrop = null;
        using var captures = HomeTestKit.UseCapturesFolder(ctx, Path.Combine(ctx.WorkDir, "captures"));
        using var autosave = GuideWorkspaceKit.UseAutosaveFolder(ctx);
        try
        {
            backdrop = TestWindows.ShowSolid(ctx, area, HomeTestKit.Backdrop, topmost: false);
            var doc = GuideWorkspaceKit.Make();
            doc.Guide.AlwaysHide.Add(GuideWorkspaceKit.Term);
            var (window, view) = GuideWorkspaceKit.Open(ctx, doc, area, backdrop);
            ctx.Check(!doc.CheckIsCurrent, "a new guide has not been checked");

            view.ShowPanel(true, run: true);
            var panel = view.Panel;
            ctx.Require(ctx.WaitUntil(() => !panel.IsRunning, TimeSpan.FromSeconds(90)), "the check finishes");
            ctx.Require(panel.Error == null, "the check runs: " + panel.Error);
            var found = panel.Findings;
            ctx.Note("Found: " + string.Join(", ", found.Select(f => f.Match.Kind + " in step " + f.StepNumber)));
            foreach (SensitiveKind kind in Enum.GetValues(typeof(SensitiveKind)))
                ctx.Check(found.Any(f => f.Match.Kind == kind), "the check finds the " + kind);
            ctx.Check(found.All(f => f.Preview != null), "every match has a preview");
            ctx.Check(doc.CheckIsCurrent, "the check counts as run");
            SettingsSelfTestSupport.ForEachTheme(ctx, theme =>
            {
                ctx.PumpFor(TimeSpan.FromMilliseconds(300));
                ctx.SaveSnapshot("guide-sensitive-panel-" + theme, window);
            });

            var boxes = found.Select(f => (f.StepId, f.Match.Bounds, f.Match.Boxes)).ToList();
            panel.ReplaceText.IsChecked = true;
            int hidden = panel.HideSelected();
            ctx.Check(hidden >= 4, "Hide selected adds a redaction per match box (" + hidden + ")");
            ctx.Check(!doc.Guide.Steps[0].Title.Contains(GuideWorkspaceKit.Email) && doc.Guide.Steps[0].Title.Contains(SensitiveText.DefaultReplacement),
                "the same text is replaced in the title");
            ctx.Check(doc.CheckIsCurrent, "hiding what the check found does not ask for another check");

            var flat = GuideWorkspaceKit.Wait(ctx, host.Rendering.FlattenAllAsync(doc), "flattening the steps");
            foreach (var (stepId, bounds, parts) in boxes)
            {
                var image = GuideRendering.Decode(flat.GetFlattenedPng(stepId)!);
                ctx.Check(parts.All(b => GuideWorkspaceKit.NotBlack(image, b) == 0), "the match at " + bounds + " is solid in the flattened image");
            }
            view.ShowPanel(false);

            string path = Path.Combine(ctx.WorkDir, "hidden" + GuidePackage.Extension);
            ctx.Require(GuideWorkspaceKit.Wait(ctx, host.SaveToAsync(path), "saving the guide"), "the guide saves");
            var (guide, content) = GuideFiles.Read(path);
            foreach (var (stepId, bounds, parts) in boxes)
            {
                var image = GuideRendering.Decode(content.GetPng(stepId)!);
                ctx.Check(parts.All(b => GuideWorkspaceKit.NotBlack(image, b) == 0), "the saved step image has the pixels at " + bounds + " burned in");
                string json = content.GetAnnotationsJson(stepId) ?? "";
                ctx.Check(!json.Contains("\"Redact\""), "no redaction annotation is left in the saved step");
            }
            string first = content.GetAnnotationsJson(guide.Steps[0].Id) ?? "";
            ctx.Check(first.Contains("\"ClickMarker\"") && first.Contains("\"Rectangle\""), "other annotations are saved as annotations");
            ctx.Check(doc.Guide.Steps.All(s => doc.GetAnnotationsJson(s.Id)?.Contains("\"Redact\"") != true), "the open guide no longer holds redactions either");

            GuideWorkspaceKit.Close(ctx);
            ctx.Require(GuideWorkspaceKit.Wait(ctx, host.OpenFileAsync(path), "reopening the guide"), "the saved guide opens");
            var reopened = HomeTestKit.Ui(ctx).Window?.GuideView;
            ctx.WaitUntil(() => reopened?.Session != null, TimeSpan.FromSeconds(5));
            var session = reopened?.Session;
            ctx.Check(session != null && session.Controller.Document.Items.Any(a => a is RectangleAnnotation) &&
                      session.Controller.Document.Items.Any(a => a is ClickMarkerAnnotation), "after reopening, the marker and rectangle are editable annotations");
        }
        finally
        {
            GuideWorkspaceKit.Close(ctx);
            backdrop?.Close();
            ctx.DoEvents();
        }
    }
}

/// <summary>Flow 6: every export format, with the warning when the check has not run. The Word and
/// PowerPoint files are validated by CI with python-docx and python-pptx.</summary>
[SelfTestTimeout(180)]
internal sealed class GuideExportSelfTest : ISelfTest
{
    public string Name => "Guides.Export";

    public void Run(SelfTestContext ctx)
    {
        var host = GuideWorkspaceKit.Host(ctx);
        var area = TestWindows.CentredRect(1240, 860);
        string folder = Path.Combine(ctx.OutputDir, "guide-exports");
        Directory.CreateDirectory(folder);
        using var captures = HomeTestKit.UseCapturesFolder(ctx, Path.Combine(ctx.WorkDir, "captures"));
        using var autosave = GuideWorkspaceKit.UseAutosaveFolder(ctx);
        try
        {
            var doc = GuideWorkspaceKit.Make();
            var (_, view) = GuideWorkspaceKit.Open(ctx, doc, area);

            // Through the view: the warning comes first.
            var asked = new List<string>();
            view.Ask = (title, message, primary, secondary) =>
            {
                asked.Add(title);
                return 1;
            };
            string viaView = Path.Combine(folder, "howto-via-view.html");
            view.ExportPath = f => viaView;
            view.Export(GuideExportFormat.WebPage);
            ctx.Check(ctx.WaitUntil(() => File.Exists(viaView), TimeSpan.FromSeconds(30)), "Export writes the web page");
            ctx.Check(asked.Count == 1, "Export warns when the sensitive data check has not run");
            doc.MarkChecked();
            asked.Clear();
            string again = Path.Combine(folder, "howto-checked.html");
            view.ExportPath = f => again;
            view.Export(GuideExportFormat.WebPage);
            ctx.Check(ctx.WaitUntil(() => File.Exists(again), TimeSpan.FromSeconds(30)) && asked.Count == 0, "no warning once the check is current");

            var expected = new StringBuilder("{");
            void Export(GuideExportFormat format, string name)
            {
                string path = Path.Combine(folder, name);
                string? written = GuideWorkspaceKit.Wait(ctx, host.ExportAsync(format, path), "exporting " + name, 60);
                bool ok = format == GuideExportFormat.Markdown
                    ? File.Exists(Path.Combine(path, "guide.md")) && Directory.GetFiles(Path.Combine(path, "images")).Length == 3
                    : File.Exists(path) && new FileInfo(path).Length > 1000;
                ctx.Check(ok && written == path, name + " is written");
            }
            Export(GuideExportFormat.Word, "howto.docx");
            Export(GuideExportFormat.PowerPoint, "howto.pptx");
            Export(GuideExportFormat.WebPage, "howto.html");
            Export(GuideExportFormat.Markdown, "howto-markdown");
            string html = File.ReadAllText(Path.Combine(folder, "howto.html"));
            ctx.Check(html.Contains("<strong>Send</strong>") || html.Contains("<b>Send</b>"), "bold runs are bold in the web page");
            ctx.Check(Count(html, "data:image/png;base64,") == 3, "the web page embeds the three step images");

            doc.Stack.Execute(new EditGuideCommand(g => g.Mode = GuideMode.TestEvidence, "Switch"));
            Export(GuideExportFormat.Word, "evidence.docx");
            Export(GuideExportFormat.PowerPoint, "evidence.pptx");
            File.WriteAllText(Path.Combine(folder, "expected.json"),
                "{\"howto.docx\": {\"images\": 3}, \"howto.pptx\": {\"slides\": 5, \"images\": 3}, " +
                "\"evidence.docx\": {\"images\": 3}, \"evidence.pptx\": {\"slides\": 6, \"images\": 3}}");

            GuideWorkspaceKit.Wait(ctx, host.ExportAsync(GuideExportFormat.Clipboard, null), "copying for Word or Outlook");
            string? rtf = ClipboardService.GetRtf();
            ctx.Check(rtf != null && rtf.StartsWith("{\\rtf1", StringComparison.Ordinal) && Count(rtf, "\\pngblip") == 3, "Copy for Word or Outlook puts RTF with the three pictures on the clipboard");
            ctx.Check((ClipboardService.GetText() ?? "").Contains("Open the Orders list."), "and a plain-text version");
            ctx.Check(GuideHost.RegionPageSize() == (System.Globalization.RegionInfo.CurrentRegion.IsMetric ? Core.Guides.ExportPageSize.A4 : Core.Guides.ExportPageSize.Letter), "the page size follows the region");
        }
        finally
        {
            GuideWorkspaceKit.Close(ctx);
        }
    }

    private static int Count(string text, string part)
    {
        int n = 0, i = 0;
        while ((i = text.IndexOf(part, i, StringComparison.Ordinal)) >= 0)
        {
            n++;
            i += part.Length;
        }
        return n;
    }
}

/// <summary>Flow 7: an open guide autosaves a working copy; a copy left by an earlier run is
/// offered for recovery and opens; closing the guide removes its working copy.</summary>
[SelfTestTimeout(120)]
internal sealed class GuideAutosaveSelfTest : ISelfTest
{
    public string Name => "Guides.Autosave";

    public void Run(SelfTestContext ctx)
    {
        var host = GuideWorkspaceKit.Host(ctx);
        var area = TestWindows.CentredRect(1240, 860);
        using var captures = HomeTestKit.UseCapturesFolder(ctx, Path.Combine(ctx.WorkDir, "captures"));
        using var autosave = GuideWorkspaceKit.UseAutosaveFolder(ctx);
        try
        {
            var doc = GuideWorkspaceKit.Make();
            var (window, view) = GuideWorkspaceKit.Open(ctx, doc, area);
            string working = GuideFiles.AutosavePath(doc);
            GuideWorkspaceKit.Wait(ctx, host.Autosaving, "the first autosave");
            ctx.Check(File.Exists(working), "an open guide has a working copy in the autosave folder");
            ctx.Check(host.Recoverable().Count == 0, "the open guide's own working copy is not offered for recovery");

            view.Select(doc.Guide.Steps[0].Id);
            view.StepTitle.Markup = "Edited before the crash";
            view.CommitAll();
            ctx.Check(ctx.WaitUntil(() => host.Autosaving.IsCompleted && FirstTitle(working) == "Edited before the crash",
                GuideHost.AutosaveDelay + TimeSpan.FromSeconds(15)), "an edit reaches the working copy within a few seconds");

            // What a crash leaves behind: a working copy that no open guide owns.
            string orphan = Path.Combine(GuideFiles.AutosaveFolder, "0123456789abcdef0123456789abcdef" + GuidePackage.Extension);
            File.Copy(working, orphan, overwrite: true);
            host.Close();
            ctx.DoEvents();
            ctx.Check(ctx.WaitUntil(() => !File.Exists(working), TimeSpan.FromSeconds(10)), "closing the guide removes its working copy");
            ctx.Check(host.Recoverable().SequenceEqual(new[] { orphan }), "a working copy left behind is found");
            HomeTestKit.Close(ctx, HomeTestKit.Ui(ctx));
            window = HomeTestKit.Open(ctx, HomeTestKit.Ui(ctx), new PointI(area.X + 40, area.Y + 40));
            ctx.Check(window.RecoverOffer.IsOpen, "the main window offers to recover it");
            ctx.SaveSnapshot("guide-recover-offer", window);
            ctx.Require(GuideWorkspaceKit.Wait(ctx, host.RecoverAsync(orphan), "recovering the guide"), "the guide is recovered");
            ctx.Check(host.Current != null && host.Current.Guide.Steps[0].Title == "Edited before the crash" && host.Current.IsDirty, "the recovered guide has the latest edit and is unsaved");
            ctx.Check(!File.Exists(orphan) && !window.RecoverOffer.IsOpen, "the recovered copy is removed and the offer goes away");
            GuideWorkspaceKit.Wait(ctx, host.Autosaving, "autosave of the recovered guide");
            host.Close();
            ctx.Check(ctx.WaitUntil(() => Directory.GetFiles(GuideFiles.AutosaveFolder, "*" + GuidePackage.Extension).Length == 0, TimeSpan.FromSeconds(10)), "nothing is left in the autosave folder after closing");
        }
        finally
        {
            GuideWorkspaceKit.Close(ctx);
        }
    }

    private static string? FirstTitle(string path)
    {
        try
        {
            return File.Exists(path) ? GuideFiles.Read(path).Guide.Steps[0].Title : null;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is GuidePackageException)
        {
            return null;
        }
    }
}

/// <summary>0.4.0 data-safety rule: an image opened from outside the captures folder is never
/// overwritten automatically; unsaved markup goes into a copy in the captures folder.</summary>
[SelfTestTimeout(90)]
internal sealed class OutsideFileSelfTest : ISelfTest
{
    public string Name => "Home.OutsideFileRule";

    public void Run(SelfTestContext ctx)
    {
        var ui = HomeTestKit.Ui(ctx);
        var ws = ui.Workspace;
        string capturesDir = Path.Combine(ctx.WorkDir, "captures");
        string outsideDir = Path.Combine(ctx.WorkDir, "elsewhere");
        Directory.CreateDirectory(capturesDir);
        Directory.CreateDirectory(outsideDir);
        string outside = Path.Combine(outsideDir, "diagram.png");
        string own = Path.Combine(capturesDir, "capture.png");
        var image = GuideWorkspaceKit.RenderLines(new[] { "An image that belongs to someone else" });
        ImageCodec.SavePng(image, outside);
        ImageCodec.SavePng(image, own);
        byte[] originalBytes = File.ReadAllBytes(outside);
        var added = new List<WorkspaceItem>();
        using var captures = HomeTestKit.UseCapturesFolder(ctx, capturesDir);
        try
        {
            ctx.Services.Editor.OpenFile(outside);
            var item = ws.Current!;
            added.Add(item);
            ctx.Check(!item.OwnsFile, "an image from outside the captures folder is not one of CrispShot's own");
            item.Session!.Controller.Add(new RectangleAnnotation { Rect = new RectD(10, 10, 120, 30) });
            ctx.Services.Editor.OpenFile(own);
            var ownItem = ws.Current!;
            added.Add(ownItem);
            ctx.Check(ownItem.OwnsFile, "a file in the captures folder is CrispShot's own");
            ctx.DoEvents();
            item.Writing.Wait(TimeSpan.FromSeconds(10));
            ctx.Check(File.ReadAllBytes(outside).SequenceEqual(originalBytes), "switching away does not write the outside file");
            ctx.Check(item.Session!.ChangedSinceWrite, "its markup is still unsaved");

            ownItem.Session!.Controller.Add(new RectangleAnnotation { Rect = new RectD(10, 10, 120, 30) });
            ws.Select(item);
            ownItem.Writing.Wait(TimeSpan.FromSeconds(10));
            ctx.Check(!ImageOps.ImagesEqual(ImageCodec.Load(own), image), "CrispShot's own capture is still written back with its markup");

            ws.FlushAll();
            ctx.Check(File.ReadAllBytes(outside).SequenceEqual(originalBytes), "exit does not write the outside file either");
            ctx.Check(item.FilePath != null && item.FilePath != outside && ws.IsCaptureFile(item.FilePath) && File.Exists(item.FilePath),
                "exit saves a marked-up copy in the captures folder");
            ctx.Check(item.FilePath != null && !ImageOps.ImagesEqual(ImageCodec.Load(item.FilePath), image), "the copy has the markup");
        }
        finally
        {
            foreach (var i in added) ws.Remove(i);
            HomeTestKit.Close(ctx, ui);
        }
    }
}
