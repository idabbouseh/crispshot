using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrispShot.Core.Imaging;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.SelfTest;

/// <summary>Thrown by <see cref="SelfTestContext.Skip"/> and <see cref="SelfTestContext.Require"/>.</summary>
public sealed class SelfTestStopException : Exception
{
    public SelfTestStopException(string message, bool skipped) : base(message) => Skipped = skipped;

    public bool Skipped { get; }
}

/// <summary>What a self-test gets: output locations, the running services, checks and snapshots.</summary>
public sealed class SelfTestContext
{
    private readonly List<string> _notes = new List<string>();
    private readonly List<string> _failures = new List<string>();
    private readonly List<string> _snapshots = new List<string>();

    internal SelfTestContext(string testName, string outputDir, AppServices services)
    {
        TestName = testName;
        OutputDir = outputDir;
        Services = services;
        SnapshotDir = Path.Combine(outputDir, "snapshots");
        Directory.CreateDirectory(SnapshotDir);
        WorkDir = Path.Combine(outputDir, "work", Sanitize(testName));
        Directory.CreateDirectory(WorkDir);
    }

    public string TestName { get; }
    /// <summary>The self-test output folder (report files live here).</summary>
    public string OutputDir { get; }
    public string SnapshotDir { get; }
    /// <summary>A scratch folder for this test's files.</summary>
    public string WorkDir { get; }
    public AppServices Services { get; }

    public IReadOnlyList<string> Notes => _notes;
    public IReadOnlyList<string> Failures => _failures;
    public IReadOnlyList<string> Snapshots => _snapshots;

    /// <summary>Adds a line to the report. Never put window titles, clipboard text or other user content here.</summary>
    public void Note(string text) => _notes.Add(text);

    /// <summary>Records a failed check and continues; the test fails at the end.</summary>
    public bool Check(bool condition, string what)
    {
        if (!condition) _failures.Add(what);
        return condition;
    }

    /// <summary>Like <see cref="Check"/>, but stops the test when it fails.</summary>
    public void Require(bool condition, string what)
    {
        if (condition) return;
        _failures.Add(what);
        throw new SelfTestStopException(what, skipped: false);
    }

    /// <summary>Stops the test as skipped. The reason appears in the report.</summary>
    public void Skip(string reason) => throw new SelfTestStopException(reason, skipped: true);

    /// <summary>Saves snapshots/&lt;name&gt;.png from a WPF visual, a bitmap or a pixel buffer.
    /// A visual that is not in a shown window is measured and arranged first. Returns the path.</summary>
    public string SaveSnapshot(string name, object image)
    {
        BitmapSource bitmap = image switch
        {
            PixelBuffer buffer => ImageCodec.ToBitmapSource(buffer),
            BitmapSource source => source,
            Visual visual => RenderVisual(visual),
            _ => throw new ArgumentException("Unsupported snapshot type " + image?.GetType().Name, nameof(image)),
        };
        string path = Path.Combine(SnapshotDir, Sanitize(name) + ".png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var fs = File.Create(path)) encoder.Save(fs);
        _snapshots.Add(Path.GetFileName(path));
        return path;
    }

    /// <summary>Processes dispatcher work until everything at or above <paramref name="priority"/>
    /// has run (layout, render, input). Use after showing a window.</summary>
    public void DoEvents(DispatcherPriority priority = DispatcherPriority.ApplicationIdle)
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(priority, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Keeps the dispatcher running for a while (animations, timers, background results).</summary>
    public void PumpFor(TimeSpan duration) => WaitUntil(() => false, duration);

    /// <summary>Pumps the dispatcher until the condition holds or the timeout passes. Returns the condition.</summary>
    public bool WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed >= timeout) return false;
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        return true;
    }

    private BitmapSource RenderVisual(Visual visual)
    {
        if (visual is UIElement element)
        {
            if (PresentationSource.FromVisual(element) == null)
            {
                element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                element.Arrange(new Rect(element.DesiredSize));
            }
            element.UpdateLayout();
            DoEvents(DispatcherPriority.Render);
        }
        // Descendant bounds leave out empty margins and effects (a popup's drawn shadow lives in its
        // margin), so an element is rendered at least at its own layout size.
        var bounds = VisualTreeHelper.GetDescendantBounds(visual);
        double right = bounds.IsEmpty ? 1 : bounds.Right, bottom = bounds.IsEmpty ? 1 : bounds.Bottom;
        if (visual is UIElement laidOut)
        {
            right = Math.Max(right, laidOut.RenderSize.Width);
            bottom = Math.Max(bottom, laidOut.RenderSize.Height);
        }
        double scale = 1.0;
        var source = PresentationSource.FromVisual(visual);
        if (source?.CompositionTarget != null) scale = source.CompositionTarget.TransformToDevice.M11;
        int w = Math.Max(1, (int)Math.Ceiling(right * scale));
        int h = Math.Max(1, (int)Math.Ceiling(bottom * scale));
        var rtb = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    internal static string Sanitize(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name) sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' ? c : '-');
        return sb.ToString();
    }
}
