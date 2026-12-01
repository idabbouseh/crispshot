using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using Image = System.Windows.Controls.Image;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrispShot.Core.Geometry;
using CrispShot.Core.Gif;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;
using CrispShot.Features.Recording.MediaFoundation;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Recording;

/// <summary>Helpers shared by the recording self-tests.</summary>
internal static class RecordingTestKit
{
    /// <summary>Runs work on a fresh MTA thread (Media Foundation's home) while the UI thread keeps
    /// pumping; rethrows its exception here.</summary>
    public static T RunMta<T>(SelfTestContext ctx, TimeSpan timeout, Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        bool done = false;
        var thread = new Thread(() =>
        {
            try
            {
                result = work();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                Volatile.Write(ref done, true);
            }
        }) { IsBackground = true, Name = "RecordingSelfTestMta" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        ctx.Require(ctx.WaitUntil(() => Volatile.Read(ref done), timeout), "background work finished within " + timeout.TotalSeconds + " s");
        if (error != null) throw new InvalidOperationException(error.Message, error);
        return result;
    }

    public static bool StartsWithFtyp(string path)
    {
        var head = new byte[8];
        using (var fs = File.OpenRead(path))
            if (fs.Read(head, 0, 8) < 8) return false;
        return head[4] == 'f' && head[5] == 't' && head[6] == 'y' && head[7] == 'p';
    }

    /// <summary>The first frame through WPF's GIF decoder, an implementation independent of ours.</summary>
    public static PixelBuffer DecodeGifFirstFrame(string path)
    {
        using var fs = File.OpenRead(path);
        var decoder = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return ImageCodec.FromBitmapSource(decoder.Frames[0]);
    }

    public static string CopyToOutput(SelfTestContext ctx, string source, string name)
    {
        string target = Path.Combine(ctx.OutputDir, name);
        File.Copy(source, target, overwrite: true);
        ctx.Note("Wrote " + name + " (" + new FileInfo(target).Length / 1024 + " KB).");
        return target;
    }

    /// <summary>Checks a decoded frame against the test pattern, recording the result.</summary>
    public static void CheckPattern(SelfTestContext ctx, PixelBuffer frame, string what)
    {
        string? problem = TestPattern.Check(frame);
        ctx.Check(problem == null, what + " shows the test pattern upright with correct colours" + (problem != null ? ": " + problem : ""));
    }
}

/// <summary>Pure layout rules and the pattern checker itself (so a pass elsewhere means something).</summary>
internal sealed class RecordingLayoutSelfTest : ISelfTest
{
    public string Name => "Recording.Layout";

    public void Run(SelfTestContext ctx)
    {
        var work = new RectI(0, 0, 1920, 1040);
        var bar = new SizeI(220, 44);
        var middle = new RectI(600, 300, 640, 360);
        var placed = RecordingLayout.PlaceBar(middle, bar, work, 10);
        ctx.Check(placed.Top >= middle.Bottom + 10 && work.Contains(placed), "bar goes below a region in the middle: " + placed);

        var atBottom = new RectI(600, 700, 640, 340);
        placed = RecordingLayout.PlaceBar(atBottom, bar, work, 10);
        ctx.Check(placed.Bottom <= atBottom.Top - 10 && work.Contains(placed), "bar goes above a region touching the bottom edge: " + placed);

        var tall = new RectI(0, 0, 1500, 1040);
        placed = RecordingLayout.PlaceBar(tall, bar, work, 10);
        ctx.Check(placed.Left >= tall.Right + 10 && work.Contains(placed), "bar goes beside a full-height region: " + placed);

        placed = RecordingLayout.PlaceBar(work, bar, work, 10);
        ctx.Check(work.Contains(placed), "bar stays on screen for a full-screen region: " + placed);

        var odd = RecordingLayout.PlanMp4(new RectI(10, 10, 641, 361), RecordingLayout.Mp4Max);
        ctx.Check(odd.Output == new SizeI(640, 360) && odd.Source.Size == odd.Output && odd.Note != null, "MP4 trims odd sides to even and says so");
        var huge = RecordingLayout.PlanMp4(new RectI(0, 0, 7680, 2160), RecordingLayout.Mp4Max);
        ctx.Check(huge.IsScaled && huge.Output.Width <= 4096 && huge.Output.Width % 2 == 0 && huge.Output.Height % 2 == 0, "MP4 scales oversized regions to even sizes within the limit: " + huge.Output.Width + "x" + huge.Output.Height);
        var gif = RecordingLayout.PlanGif(new RectI(0, 0, 3840, 2160));
        ctx.Check(gif.IsScaled && (long)gif.Output.Width * gif.Output.Height <= RecordingLayout.GifMaxPixels, "GIF scales 4K down");

        var pattern = TestPattern.Render(320, 240, 5);
        ctx.SaveSnapshot("recording-test-pattern", pattern);
        ctx.Check(TestPattern.Check(pattern) == null, "the checker accepts the pattern");
        var flipped = new PixelBuffer(320, 240);
        for (int y = 0; y < 240; y++) Buffer.BlockCopy(pattern.Data, y * pattern.Stride, flipped.Data, (239 - y) * pattern.Stride, pattern.Stride);
        string? flipProblem = TestPattern.Check(flipped);
        ctx.Check(flipProblem != null && flipProblem.Contains("upside down"), "the checker reports an upside-down frame");
        var swapped = pattern.Clone();
        for (int i = 0; i < swapped.Data.Length; i += 4) (swapped.Data[i], swapped.Data[i + 2]) = (swapped.Data[i + 2], swapped.Data[i]);
        ctx.Check(TestPattern.Check(swapped)?.Contains("swatch") == true, "the checker reports swapped red and blue");
    }
}

/// <summary>GIF from synthetic frames through the file sink, read back by our reader and by WPF.</summary>
internal sealed class GifSyntheticSelfTest : ISelfTest
{
    public string Name => "Recording.GifSynthetic";

    public void Run(SelfTestContext ctx)
    {
        string path = Path.Combine(ctx.WorkDir, "synthetic.gif");
        var size = new SizeI(320, 240);
        using (var sink = new GifFrameSink(path, size))
        {
            for (int i = 0; i < 30; i++) sink.WriteFrame(TestPattern.Render(size.Width, size.Height, i).Data, TimeSpan.FromMilliseconds(i * 1000.0 / 15));
            sink.Finish(TimeSpan.FromSeconds(2));
            ctx.Check(sink.FramesWritten == 30, "30 distinct frames written (" + sink.FramesWritten + ")");
        }
        RecordingTestKit.CopyToOutput(ctx, path, "recording-synthetic.gif");
        var info = GifReader.Read(path);
        ctx.Check(info.Version == "GIF89a" && info.Width == 320 && info.Height == 240, "header GIF89a 320x240");
        ctx.Check(info.LoopCount == 0, "loops forever");
        ctx.Check(info.HasTrailer, "has a trailer");
        ctx.Check(info.Frames.Count == 30, "30 frames (" + info.Frames.Count + ")");
        ctx.Check(info.TotalDelayCs == 200, "total delay 200 cs (" + info.TotalDelayCs + ")");
        var first = RecordingTestKit.DecodeGifFirstFrame(path);
        ctx.SaveSnapshot("recording-synthetic-gif-frame0", first);
        RecordingTestKit.CheckPattern(ctx, first, "GIF frame 0 decoded by WPF");
    }
}

/// <summary>MP4 from synthetic frames through the writer, decoded back with the Source Reader.</summary>
[SelfTestTimeout(120)]
internal sealed class Mp4SyntheticSelfTest : ISelfTest
{
    public string Name => "Recording.Mp4Synthetic";

    public void Run(SelfTestContext ctx)
    {
        string path = Path.Combine(ctx.WorkDir, "synthetic.mp4");
        var size = new SizeI(320, 240);
        string description;
        try
        {
            description = RecordingTestKit.RunMta(ctx, TimeSpan.FromSeconds(60), () =>
            {
                using var writer = Mp4Writer.Create(path, size, 30, Mp4Writer.BitrateFor(size, 30, RecordingQuality.High));
                for (int i = 0; i < 60; i++) writer.WriteFrame(TestPattern.Render(size.Width, size.Height, i).Data, TimeSpan.FromTicks(i * TimeSpan.TicksPerSecond / 30));
                writer.Finish(TimeSpan.FromSeconds(2));
                return writer.Description + ", " + writer.FramesWritten + " samples";
            });
        }
        catch (InvalidOperationException ex) when (ex.InnerException is DllNotFoundException)
        {
            ctx.Skip("Media Foundation is not installed (" + ex.Message + ").");
            return;
        }
        ctx.Note("Writer: " + description + ".");
        ctx.Require(File.Exists(path), "the MP4 file exists");
        RecordingTestKit.CopyToOutput(ctx, path, "recording-synthetic.mp4");
        ctx.Check(new FileInfo(path).Length > 2000, "the MP4 has a plausible size");
        ctx.Check(RecordingTestKit.StartsWithFtyp(path), "the MP4 starts with an ftyp box");

        var read = RecordingTestKit.RunMta(ctx, TimeSpan.FromSeconds(60), () => Mp4Reader.Read(path, 2));
        ctx.Note("Decoded " + read.FrameCount + " frames, " + read.Width + "x" + read.Height + ", last at " + read.LastTimestamp.TotalMilliseconds + " ms, stride " + (read.Stride?.ToString() ?? "not reported") + ".");
        ctx.Check(read.Width == 320 && read.Height == 240, "decoded size 320x240");
        ctx.Check(read.FrameCount >= 55 && read.FrameCount <= 62, "about 60 frames decoded (" + read.FrameCount + ")");
        ctx.Check(read.LastTimestamp.TotalSeconds > 1.8 && read.LastTimestamp.TotalSeconds < 2.1, "last frame near 1.97 s");
        ctx.Require(read.Frames.Count > 0, "a frame was decoded");
        ctx.SaveSnapshot("recording-synthetic-mp4-frame0", read.Frames[0]);
        if (read.Stride.HasValue) RecordingTestKit.CheckPattern(ctx, read.Frames[0], "MP4 frame 0");
        else ctx.Note("Decoder did not report a stride; orientation check result: " + (TestPattern.Check(read.Frames[0]) ?? "upright") + ".");
    }
}

/// <summary>The control bar in each state and theme.</summary>
internal sealed class ControlBarSnapshotSelfTest : ISelfTest
{
    public string Name => "Recording.ControlBar";

    public void Run(SelfTestContext ctx)
    {
        bool? previous = ThemeManager.Preference;
        try
        {
            foreach (bool dark in new[] { false, true })
            {
                ThemeManager.SetPreference(dark);
                ctx.DoEvents();
                string theme = dark ? "dark" : "light";
                Snap(ctx, "recording-bar-" + theme, RecordingBarState.Recording, TimeSpan.FromSeconds(42));
                Snap(ctx, "recording-bar-paused-" + theme, RecordingBarState.Paused, TimeSpan.FromSeconds(83));
                Snap(ctx, "recording-bar-countdown-" + theme, RecordingBarState.Countdown, TimeSpan.FromSeconds(3));
            }
        }
        finally
        {
            ThemeManager.SetPreference(previous);
        }
        ctx.Check(RecordingControlBar.FormatElapsed(TimeSpan.FromSeconds(3725)) == "1:02:05", "elapsed time over an hour shows hours");
    }

    private static void Snap(SelfTestContext ctx, string name, RecordingBarState state, TimeSpan value)
    {
        var bar = new RecordingControlBar();
        try
        {
            bar.SetState(state, value);
            ctx.SaveSnapshot(name, bar.Visual);
        }
        finally
        {
            bar.Close();
        }
    }
}

/// <summary>
/// End to end through the real flow: the tools.record action, the Record selection handler (with
/// a fixed region instead of the overlay), the recorder with border and bar, pause and resume,
/// stop through the action again, the save into the captures folder and the toast. Records an
/// animated test-pattern window for about two seconds in each format and checks the files.
/// </summary>
[SelfTestTimeout(240)]
internal sealed class RecordingEndToEndSelfTest : ISelfTest
{
    public string Name => "Recording.EndToEnd";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var controller = RecordingController.Current;
        ctx.Require(controller != null, "the recording module is initialised");
        ctx.Require(services.Capture.AvailableModes.Contains(SelectionMode.Record), "Record mode is available");
        ctx.Require(services.FindAction(ActionIds.Record) != null, "the tools.record action exists");

        var work = Monitors.Primary.WorkArea;
        var rect = new RectI(work.X + (work.Width - 480) / 2, work.Y + (work.Height - 272) / 2 - 60, 480, 272);
        var settings = services.Settings;
        var savedSettings = SettingsSerializer.ToJson(settings);
        var savedSelector = services.RegionSelector;
        var window = PatternWindow.Open(ctx, rect);
        try
        {
            services.RegionSelector = new FixedRegionSelector(rect);
            settings.Capture.DelaySeconds = 0;
            settings.Recording.CountdownSeconds = 0;
            settings.Recording.CaptureCursor = false;
            settings.Recording.Mp4Fps = 30;
            settings.Recording.GifFps = 15;
            RecordOnce(ctx, controller!, RecordingFormat.Mp4, rect);
            RecordOnce(ctx, controller!, RecordingFormat.Gif, rect);
        }
        finally
        {
            if (controller!.IsActive) controller.Discard();
            ctx.WaitUntil(() => !controller.IsActive, TimeSpan.FromSeconds(20));
            services.RegionSelector = savedSelector;
            var restored = SettingsSerializer.FromJson(savedSettings);
            CopySettings(restored, settings);
            window.Close();
        }
    }

    private static void CopySettings(AppSettings from, AppSettings to)
    {
        to.Capture.DelaySeconds = from.Capture.DelaySeconds;
        to.Recording.CountdownSeconds = from.Recording.CountdownSeconds;
        to.Recording.CaptureCursor = from.Recording.CaptureCursor;
        to.Recording.Mp4Fps = from.Recording.Mp4Fps;
        to.Recording.GifFps = from.Recording.GifFps;
        to.Recording.Format = from.Recording.Format;
    }

    private static void RecordOnce(SelfTestContext ctx, RecordingController controller, RecordingFormat format, RectI rect)
    {
        var services = ctx.Services;
        string ext = format == RecordingFormat.Mp4 ? "mp4" : "gif";
        services.Settings.Recording.Format = format;
        var before = controller.LastResult;

        services.FindAction(ActionIds.Record)!.Execute();
        ctx.Require(ctx.WaitUntil(() => controller.Session?.IsCapturing == true, TimeSpan.FromSeconds(15)), ext + ": recording started through the action");
        ctx.Check(services.Tray.IsRecording, ext + ": tray shows the recording state");
        ctx.Check(services.Capture.IsBusy && services.Capture.BusyReason == "recording", ext + ": coordinator is busy with the recording");
        var overlay = controller.Overlay!;
        ctx.Check(!overlay.BarBounds.IntersectsWith(rect), ext + ": control bar is outside the region (" + overlay.BarBounds + ")");
        var barActual = WindowUtil.GetBoundsPhysical(overlay.Bar);
        ctx.Note(ext + ": bar placed at " + overlay.BarBounds + ", actual " + barActual + ".");
        ctx.Check(!barActual.IntersectsWith(rect), ext + ": control bar window really is outside the region");

        ctx.PumpFor(TimeSpan.FromSeconds(1));
        controller.TogglePause();
        ctx.Check(controller.Session?.IsPaused == true, ext + ": pause works");
        if (format == RecordingFormat.Mp4) ctx.SaveSnapshot("recording-bar-live-paused", overlay.Bar.Visual);
        ctx.PumpFor(TimeSpan.FromMilliseconds(700));
        controller.TogglePause();
        ctx.Check(controller.Session?.IsPaused == false, ext + ": resume works");
        ctx.PumpFor(TimeSpan.FromSeconds(1.1));
        if (format == RecordingFormat.Mp4) ctx.SaveSnapshot("recording-bar-live", overlay.Bar.Visual);

        services.FindAction(ActionIds.Record)!.Execute();
        ctx.Require(ctx.WaitUntil(() => controller.LastResult != before && !controller.IsActive, TimeSpan.FromSeconds(60)), ext + ": recording finished after the stop action");
        var result = controller.LastResult!;
        var o = result.Outcome;
        ctx.Note(ext + ": " + o.Encoder + "; " + o.FramesCaptured + " frames captured, " + o.FramesWritten + " written, " + o.FramesDropped
            + " dropped, " + o.SlotsMissed + " slots missed, duration " + o.Duration.TotalMilliseconds.ToString("0") + " ms" + (o.Note != null ? "; note: " + o.Note : "") + ".");
        ctx.Require(o.Error == null, ext + ": no error" + (o.Error != null ? ": " + o.Error.Message : ""));
        ctx.Check(o.Format == format, ext + ": recorded in the requested format (got " + o.Format + ")");
        ctx.Check(!services.Tray.IsRecording && !services.Capture.IsBusy, ext + ": tray and coordinator are back to idle");
        ctx.Check(o.Duration.TotalSeconds > 1.8 && o.Duration.TotalSeconds < 2.6, ext + ": paused time is excluded (recorded " + o.Duration.TotalSeconds.ToString("0.00") + " s)");
        ctx.Require(result.SavedPath != null && File.Exists(result.SavedPath), ext + ": the file was saved in the captures folder");
        string saved = result.SavedPath!;
        ctx.Check(Path.GetFileName(saved).StartsWith("Recording ", StringComparison.Ordinal) && saved.EndsWith("." + o.Format.ToString().ToLowerInvariant(), StringComparison.Ordinal),
            ext + ": file name follows the recording pattern");
        ctx.Check(new FileInfo(saved).Length > 4096, ext + ": file has a plausible size");
        string copy = RecordingTestKit.CopyToOutput(ctx, saved, "recording-test." + o.Format.ToString().ToLowerInvariant());

        if (o.Format == RecordingFormat.Mp4)
        {
            ctx.Check(RecordingTestKit.StartsWithFtyp(copy), "mp4: starts with an ftyp box");
            var read = RecordingTestKit.RunMta(ctx, TimeSpan.FromSeconds(60), () => Mp4Reader.Read(copy, 1));
            ctx.Note("mp4: decoded " + read.FrameCount + " frames " + read.Width + "x" + read.Height + ", last at " + read.LastTimestamp.TotalMilliseconds.ToString("0") + " ms.");
            ctx.Check(read.Width == rect.Width && read.Height == rect.Height, "mp4: decoded size matches the region");
            ctx.Check(read.FrameCount >= 20, "mp4: at least 20 frames in about 2 s at 30 fps (" + read.FrameCount + ")");
            if (read.Frames.Count > 0)
            {
                ctx.SaveSnapshot("recording-test-mp4-frame0", read.Frames[0]);
                if (read.Stride.HasValue) RecordingTestKit.CheckPattern(ctx, read.Frames[0], "mp4: recorded frame 0");
            }
        }
        else
        {
            var info = GifReader.Read(copy);
            ctx.Check(info.Version == "GIF89a" && info.Width == rect.Width && info.Height == rect.Height, "gif: header and size match the region");
            ctx.Check(info.LoopCount == 0 && info.HasTrailer, "gif: loops forever and is complete");
            ctx.Check(info.Frames.Count >= 10, "gif: at least 10 frames in about 2 s at 15 fps (" + info.Frames.Count + ")");
            ctx.Check(Math.Abs(info.TotalDelayCs * 10 - o.Duration.TotalMilliseconds) <= 30, "gif: delays add up to the recorded time (" + info.TotalDelayCs + " cs)");
            var first = RecordingTestKit.DecodeGifFirstFrame(copy);
            ctx.SaveSnapshot("recording-test-gif-frame0", first);
            RecordingTestKit.CheckPattern(ctx, first, "gif: recorded frame 0");
        }
    }

    private sealed class FixedRegionSelector : IRegionSelector
    {
        private readonly RectI _rect;

        public FixedRegionSelector(RectI rect) => _rect = rect;

        public SelectionResult? Select(SelectionRequest request) =>
            new SelectionResult(_rect, request.Mode, new PixelBuffer(_rect.Width, _rect.Height), _rect, null);
    }
}

/// <summary>A topmost window showing the animated test pattern at physical-pixel bounds.</summary>
internal sealed class PatternWindow : Window
{
    private readonly WriteableBitmap _bitmap;
    private readonly DispatcherTimer _timer;
    private int _frame;

    private PatternWindow(RectI bounds)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Title = "Recording test pattern";
        _bitmap = new WriteableBitmap(bounds.Width, bounds.Height, 96, 96, PixelFormats.Bgra32, null);
        Content = new Image { Source = _bitmap, Stretch = Stretch.Fill };
        Draw();
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => Draw();
        Closed += (_, _) => _timer.Stop();
    }

    public static PatternWindow Open(SelfTestContext ctx, RectI bounds)
    {
        var w = new PatternWindow(bounds);
        WindowUtil.MakeNoActivate(w);
        WindowUtil.SetBoundsPhysical(w, bounds, topmost: true);
        w.Show();
        WindowUtil.SetBoundsPhysical(w, bounds, topmost: true);
        w._timer.Start();
        ctx.DoEvents();
        ctx.PumpFor(TimeSpan.FromMilliseconds(400));
        ctx.Note("Test window requested at " + bounds + ", actual " + WindowUtil.GetBoundsPhysical(w) + ".");
        return w;
    }

    private void Draw()
    {
        var frame = TestPattern.Render(_bitmap.PixelWidth, _bitmap.PixelHeight, _frame++);
        _bitmap.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Data, frame.Stride, 0);
    }
}
