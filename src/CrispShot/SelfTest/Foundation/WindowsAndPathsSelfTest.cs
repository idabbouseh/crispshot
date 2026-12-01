using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using CrispShot.Core.Naming;
using CrispShot.Platform;

namespace CrispShot.SelfTest.Foundation;

internal sealed class WindowFinderSelfTest : ISelfTest
{
    public string Name => "Foundation.WindowFinder";

    public void Run(SelfTestContext ctx)
    {
        var window = TestWindows.ShowSolid(ctx, TestWindows.CentredRect(200, 120), Colors.SteelBlue);
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var windows = WindowFinder.TopLevelWindows();
            ctx.Note(windows.Count + " top-level windows of other apps enumerated in " + sw.ElapsedMilliseconds + " ms.");
            ctx.Check(windows.All(w => !w.Bounds.IsEmpty), "every window has non-empty bounds");
            ctx.Check(windows.All(w => w.ProcessId != System.Diagnostics.Process.GetCurrentProcess().Id), "own windows are excluded");
            ctx.Check(windows.Select(w => w.Handle).Distinct().Count() == windows.Count, "no duplicate windows");
            var own = WindowFinder.FromHandle(WindowUtil.EnsureHandle(window));
            ctx.Check(own != null && own.Bounds == WindowUtil.GetBoundsPhysical(window), "FromHandle describes our test window");
            var fg = WindowFinder.Foreground();
            ctx.Note("Foreground window of another app: " + (fg == null ? "none" : fg.ProcessName + " " + fg.Bounds));

            ctx.Check(WindowUtil.ExcludeFromCapture(window) || Environment.OSVersion.Version.Build < 19041,
                "SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE) works on Windows 10 2004+");
            using (CaptureExclusion.HideFallbackWindows()) { }
        }
        finally
        {
            window.Close();
        }
    }
}

internal sealed class PathsSelfTest : ISelfTest
{
    public string Name => "Foundation.Paths";

    public void Run(SelfTestContext ctx)
    {
        ctx.Note("Exe: " + Paths.ExePath);
        ctx.Note("Settings file: " + Paths.SettingsFile + (Paths.IsPortable ? " (portable)" : ""));
        ctx.Note("Default captures folder: " + Paths.DefaultCaptureDir);
        ctx.Check(Paths.SettingsFile.StartsWith(ctx.OutputDir, StringComparison.OrdinalIgnoreCase), "self-test settings live in the output folder");
        ctx.Check(Paths.LogDir.StartsWith(ctx.OutputDir, StringComparison.OrdinalIgnoreCase), "self-test logs live in the output folder");

        string temp = Paths.NewTempFile(".png");
        ctx.Check(Directory.Exists(Path.GetDirectoryName(temp)) && !File.Exists(temp), "temp path is in an existing folder and unused");

        var capture = new Core.Settings.CaptureSettings { SaveFolder = ctx.WorkDir };
        var when = new DateTime(2026, 5, 7, 14, 3, 9);
        string first = Paths.ResolveSavePath(capture, new FileNameContext { Time = when }, ".png");
        ctx.Check(first == Path.Combine(ctx.WorkDir, "2026-05", "Screenshot 2026-05-07 140309.png"), "save path follows folder, month and pattern");
        Directory.CreateDirectory(Path.GetDirectoryName(first)!);
        File.WriteAllBytes(first, new byte[] { 1 });
        string second = Paths.ResolveSavePath(capture, new FileNameContext { Time = when }, ".png");
        ctx.Check(second.EndsWith("Screenshot 2026-05-07 140309 (2).png", StringComparison.Ordinal), "an existing file gets a (2) suffix");
        string recording = Paths.ResolveSavePath(capture, new FileNameContext { Time = when }, ".mp4", FileNameTemplate.DefaultRecordingPattern);
        ctx.Check(Path.GetFileName(recording) == "Recording 2026-05-07 140309.mp4", "recordings use the same resolver");

        ctx.Note("Start with Windows is " + (Autostart.IsEnabled ? "on" : "off") + " (registry not modified by the self-test).");
    }
}
