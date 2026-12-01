using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Ocr;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.Shell;
using CrispShot.Themes;
using SelectionMode = CrispShot.Shell.SelectionMode;

namespace CrispShot.Features.Ocr;

/// <summary>Recognises text rendered with WPF through the late-bound Windows OCR and compares it
/// loosely with what was rendered. Skips when Windows has no OCR language.</summary>
[SelfTestTimeout(180)]
internal sealed class OcrRecognitionSelfTest : ISelfTest
{
    private static readonly string[] Lines =
    {
        "The quick brown fox jumps over the lazy dog",
        "CrispShot grabs text from 12345 pixels",
        "Offline text recognition works",
    };

    public string Name => "Ocr.Recognize";

    public void Run(SelfTestContext ctx)
    {
        ctx.Require(ctx.Services.Capture.AvailableModes.Contains(SelectionMode.Ocr), "the Ocr selection mode is registered");
        ctx.Check(ctx.Services.FindAction(ActionIds.GrabText)?.Title == "Grab text", "tools.ocr action is provided");

        string? unavailable = WindowsOcr.UnavailableReason;
        if (unavailable != null) ctx.Skip("Windows OCR could not be loaded: " + unavailable);
        var languages = WindowsOcr.GetLanguages();
        ctx.Note("OCR languages: " + (languages.Count == 0 ? "none" : string.Join(", ", languages.Select(l => l.Tag))) +
                 "; max image dimension " + WindowsOcr.MaxImageDimension + ".");
        if (languages.Count == 0) ctx.Skip("No OCR language is installed on this machine.");
        var english = languages.FirstOrDefault(l => l.Tag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        if (english == null) ctx.Skip("No English OCR language is installed, so the rendered English text cannot be checked.");

        var image = RenderText();
        ctx.SaveSnapshot("ocr-input", image);
        string expected = string.Join("\n", Lines);

        foreach (bool upscale in new[] { true, false })
        {
            var outcome = Recognize(ctx, image, english!.Tag, upscale);
            if (outcome == null) continue;
            string file = Path.Combine(ctx.WorkDir, "ocr-recognised" + (upscale ? "-upscaled" : "") + ".txt");
            File.WriteAllText(file, outcome.Text, new UTF8Encoding(false));
            double similarity = OcrTextComparison.Similarity(expected, outcome.Text);
            ctx.Note((upscale ? "Upscaled" : "Original size") + ": " + outcome.LineCount + " lines, similarity " + similarity.ToString("0.000") +
                     ", language " + outcome.LanguageTag + "; text saved to " + Path.GetFileName(file) + ".");
            ctx.Check(similarity >= 0.85, "recognised text matches the rendered text (" + (upscale ? "upscaled" : "original size") + ")");
            ctx.Check(outcome.LineCount >= Lines.Length - 1 && outcome.Text.Count(c => c == '\n') >= Lines.Length - 1,
                "line breaks are kept (" + (upscale ? "upscaled" : "original size") + ")");
        }

        // The default language path (user profile languages) must work too.
        var auto = Recognize(ctx, image, "", upscale: true);
        if (auto != null) ctx.Note("Automatic language picked " + auto.LanguageTag + ".");
    }

    private static OcrOutcome? Recognize(SelfTestContext ctx, PixelBuffer image, string language, bool upscale)
    {
        var task = Task.Run(() => WindowsOcr.Recognize(image, language, upscale));
        if (!ctx.WaitUntil(() => task.IsCompleted, TimeSpan.FromSeconds(60)))
        {
            ctx.Check(false, "recognition finished within 60 s");
            return null;
        }
        if (task.Status == TaskStatus.RanToCompletion) return task.Result;
        ctx.Check(false, "recognition succeeded: " + task.Exception?.GetBaseException().Message);
        return null;
    }

    private static PixelBuffer RenderText()
    {
        var panel = new StackPanel { Background = Brushes.White, Width = 560 };
        foreach (var line in Lines)
        {
            panel.Children.Add(new TextBlock
            {
                Text = line,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 18,
                Foreground = Brushes.Black,
                Margin = new Thickness(16, 6, 16, 6),
            });
        }
        panel.Measure(new Size(560, double.PositiveInfinity));
        panel.Arrange(new Rect(panel.DesiredSize));
        panel.UpdateLayout();
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth), (int)Math.Ceiling(panel.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(panel);
        rtb.Freeze();
        var buffer = ImageCodec.FromBitmapSource(rtb);
        ImageOps.MakeOpaque(buffer);
        return buffer;
    }
}

/// <summary>Snapshots of the result window in both themes, placed next to a selection.</summary>
internal sealed class OcrResultWindowSnapshotSelfTest : ISelfTest
{
    public string Name => "Ocr.ResultWindowSnapshots";

    public void Run(SelfTestContext ctx)
    {
        var before = ThemeManager.Preference;
        var work = Monitors.Primary.WorkArea;
        var selection = new RectI(work.X + work.Width / 3, work.Y + work.Height / 5, work.Width / 3, work.Height / 6);
        var languages = new[] { new OcrLanguage("en-US", "English (United States)"), new OcrLanguage("de-DE", "Deutsch (Deutschland)") };
        try
        {
            foreach (bool dark in new[] { true, false })
            {
                ThemeManager.SetPreference(dark);
                ctx.DoEvents();
                var backdrop = FlyoutScreenshots.ShowBackdrop(ctx, selection.Inflate(selection.Width / 4, selection.Height * 2), dark);
                var window = new OcrResultWindow();
                try
                {
                    window.SetText("Invoice 2024-117\tDue 30 June\n\nThank you for your order.", "3 lines, copied to the clipboard.");
                    window.SetLanguages(languages, "en-US");
                    window.ShowNear(selection);
                    ctx.DoEvents();
                    var placed = WindowUtil.GetBoundsPhysical(window);
                    string theme = dark ? "dark" : "light";
                    ctx.Check(!placed.IntersectsWith(selection), "the result window sits outside the selection (" + theme + ")");
                    ctx.Check(work.Contains(placed), "the result window stays in the work area (" + theme + ")");
                    FlyoutScreenshots.CaptureShown(ctx, window, "ocr-result-" + theme + "-screen");
                    ctx.SaveSnapshot("ocr-result-" + theme, window.Card);
                }
                finally
                {
                    window.Close();
                    backdrop.Close();
                }
            }
        }
        finally
        {
            ThemeManager.SetPreference(before);
        }
    }
}
