using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using CrispShot.Core.Geometry;
using CrispShot.Platform;

namespace CrispShot.Features.Recording;

/// <summary>
/// The accent frame just outside the recorded region (four thin windows, so nothing covers the
/// region itself) and the control bar next to it. All windows are placed in physical pixels,
/// never take focus and are excluded from capture.
/// </summary>
internal sealed class RecordingOverlay : IDisposable
{
    private readonly List<Window> _border = new List<Window>();

    public RecordingOverlay(RectI region)
    {
        Region = region;
        var monitor = Monitors.FromRect(region);
        Thickness = Math.Max(2, (int)Math.Round(2 * monitor.Scale));
        int t = Thickness;
        foreach (var strip in new[]
        {
            new RectI(region.X - t, region.Y - t, region.Width + 2 * t, t),
            new RectI(region.X - t, region.Bottom, region.Width + 2 * t, t),
            new RectI(region.X - t, region.Y, t, region.Height),
            new RectI(region.Right, region.Y, t, region.Height),
        })
        {
            _border.Add(CreateStrip(strip));
        }

        Bar = new RecordingControlBar();
        Prepare(Bar);
        // Measure in DIPs, then size and place in the target monitor's physical pixels.
        var content = (UIElement)Bar.Content;
        content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = new SizeI(WindowUtil.ToPhysical(content.DesiredSize.Width, monitor.Scale) + 1,
            WindowUtil.ToPhysical(content.DesiredSize.Height, monitor.Scale) + 1);
        int gap = t + WindowUtil.ToPhysical(8, monitor.Scale);
        BarBounds = RecordingLayout.PlaceBar(region, size, monitor.WorkArea, gap);
        Bar.SizeToContent = SizeToContent.Manual;
    }

    public RectI Region { get; }
    public int Thickness { get; }
    public RecordingControlBar Bar { get; }
    public RectI BarBounds { get; }

    public void Show()
    {
        foreach (var w in _border) ShowAt(w, (RectI)w.Tag);
        ShowAt(Bar, BarBounds);
    }

    public void Dispose()
    {
        foreach (var w in _border) w.Close();
        _border.Clear();
        Bar.Close();
    }

    private static Window CreateStrip(RectI bounds)
    {
        var w = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            Width = 1,
            Height = 1,
            Tag = bounds,
            Title = "Recording frame",
        };
        w.SetResourceReference(Control.BackgroundProperty, "AccentBrush");
        Prepare(w);
        return w;
    }

    private static void Prepare(Window w)
    {
        WindowUtil.MakeNoActivate(w);
        if (!WindowUtil.ExcludeFromCapture(w))
            Log.Warn("Recording frame or bar could not be excluded from capture; it stays outside the region instead.");
    }

    private static void ShowAt(Window w, RectI bounds)
    {
        WindowUtil.SetBoundsPhysical(w, bounds, topmost: true);
        w.Show();
        // Showing can move the window across a DPI boundary; place it again.
        WindowUtil.SetBoundsPhysical(w, bounds, topmost: true);
    }
}
