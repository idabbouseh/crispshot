using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Features.Ocr;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.Features.Scrolling;

/// <summary>
/// The small progress card shown outside the region during a scrolling capture: "Capturing…
/// 6 frames", "Esc to stop" and a Stop button. Never takes focus and is excluded from captures.
/// </summary>
internal sealed class ScrollHud : Window
{
    private readonly TextBlock _status;
    private readonly TextBlock _hint;
    private readonly Button _stop;
    private RectI _region;
    private bool _placed;

    public ScrollHud()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "Scrolling capture";

        var icon = new TextBlock { Text = Glyphs.Scroll, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.Style = (Style)FindResource("IconTextStyle");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");

        _status = new TextBlock { Text = "Starting…", MinWidth = 150 };
        _status.Style = (Style)FindResource("BodyStrongTextStyle");
        _hint = new TextBlock { Text = "Esc to stop" };
        _hint.Style = (Style)FindResource("CaptionSecondaryTextStyle");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(_status);
        text.Children.Add(_hint);

        var stopIcon = new TextBlock { Text = Glyphs.Stop, Margin = new Thickness(0, 0, 8, 0) };
        stopIcon.Style = (Style)FindResource("SmallIconTextStyle");
        stopIcon.VerticalAlignment = VerticalAlignment.Center;
        var stopContent = new StackPanel { Orientation = Orientation.Horizontal };
        stopContent.Children.Add(stopIcon);
        stopContent.Children.Add(new TextBlock { Text = "Stop", VerticalAlignment = VerticalAlignment.Center });
        _stop = new Button { Content = stopContent, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Stop and keep what was captured (Esc)" };
        System.Windows.Automation.AutomationProperties.SetName(_stop, "Stop");
        _stop.Click += (_, _) => RequestStop();

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        row.Children.Add(_stop);

        var card = new Border { Child = row };
        card.Style = (Style)FindResource("FlyoutStyle");
        card.Padding = new Thickness(16, 10, 10, 10);
        Content = card;

        SizeChanged += (_, _) =>
        {
            if (_placed) Place();
        };
        ThemeManager.ApplyWindowChrome(this, isFlyout: true);
    }

    /// <summary>Raised on the UI thread when the user clicks Stop.</summary>
    public event Action? StopRequested;

    /// <summary>The card itself, for snapshots.</summary>
    public FrameworkElement Card => (FrameworkElement)Content;

    public void SetProgress(int frames, int heightPx)
    {
        _status.Text = "Capturing… " + frames + (frames == 1 ? " frame" : " frames");
        _stop.ToolTip = "Stop and keep what was captured (" + heightPx + " px so far)";
    }

    public void SetEscAvailable(bool available) => _hint.Text = available ? "Esc to stop" : "Click Stop to end";

    public void SetFinishing()
    {
        _status.Text = "Finishing…";
        _stop.IsEnabled = false;
    }

    /// <summary>Shows the card next to the region (physical pixels), outside it where there is room.</summary>
    /// <param name="region">The capture region.</param>
    /// <param name="excludeFromCapture">False only for self-test screenshots of the HUD.</param>
    public void ShowNear(RectI region, bool excludeFromCapture = true)
    {
        _region = region;
        WindowUtil.MakeNoActivate(this);
        if (excludeFromCapture && !WindowUtil.ExcludeFromCapture(this)) Log.Info("The scrolling HUD is hidden around each frame instead.");
        Place();
        Show();
        _placed = true;
        Place();
    }

    private void Place() => FlyoutPositioning.PlaceNear(this, Card, _region);

    private void RequestStop()
    {
        if (!_stop.IsEnabled) return;
        SetFinishing();
        StopRequested?.Invoke();
    }
}
