using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CrispShot.Themes;

namespace CrispShot.Features.Recording;

internal enum RecordingBarState { Countdown, Recording, Paused, Saving }

/// <summary>
/// The small flyout next to the recorded region: timer, pause/resume, stop, discard. It never
/// takes focus (so Esc and other keys keep going to the recorded app) and is excluded from
/// capture by the controller.
/// </summary>
internal partial class RecordingControlBar : Window
{
    public RecordingControlBar()
    {
        InitializeComponent();
        // Not a flyout: no acrylic backdrop, which would let the recorded content show through.
        ThemeManager.ApplyWindowChrome(this);
        TimeText.Width = WidestText("Starting in 10", "88:88:88 paused", "Saving\u2026");
    }

    // The bar is sized and placed once, before it shows anything but "0:00". The time slot gets
    // the width of its widest text so later states neither clip the buttons nor make the bar jump.
    private double WidestText(params string[] samples)
    {
        var typeface = new Typeface(TimeText.FontFamily, TimeText.FontStyle, TimeText.FontWeight, TimeText.FontStretch);
        double widest = 0;
        foreach (string text in samples)
        {
            var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface,
                TimeText.FontSize, Brushes.Black, 1.0);
            widest = Math.Max(widest, formatted.WidthIncludingTrailingWhitespace);
        }
        return Math.Ceiling(widest) + 2;
    }

    public event EventHandler? PauseClicked;
    public event EventHandler? StopClicked;
    public event EventHandler? DiscardClicked;

    public RecordingBarState State { get; private set; } = RecordingBarState.Recording;

    /// <summary>Updates what the bar shows. <paramref name="value"/> is the elapsed time, or the
    /// seconds left during the countdown.</summary>
    public void SetState(RecordingBarState state, TimeSpan value)
    {
        State = state;
        switch (state)
        {
            case RecordingBarState.Countdown:
                TimeText.Text = "Starting in " + Math.Max(1, (int)Math.Ceiling(value.TotalSeconds));
                break;
            case RecordingBarState.Saving:
                TimeText.Text = "Saving…";
                break;
            default:
                TimeText.Text = FormatElapsed(value) + (state == RecordingBarState.Paused ? " paused" : "");
                break;
        }
        bool paused = state == RecordingBarState.Paused;
        PauseButton.Content = paused ? Glyphs.Play : Glyphs.Pause;
        string pauseLabel = paused ? "Resume" : "Pause";
        PauseButton.ToolTip = pauseLabel;
        System.Windows.Automation.AutomationProperties.SetName(PauseButton, pauseLabel);
        PauseButton.IsEnabled = state == RecordingBarState.Recording || paused;
        StopButton.IsEnabled = state != RecordingBarState.Saving;
        DiscardButton.IsEnabled = state != RecordingBarState.Saving;
        Dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,
            state == RecordingBarState.Recording ? "DangerBrush" : "TextTertiaryBrush");
    }

    public static string FormatElapsed(TimeSpan t) =>
        t.TotalHours >= 1 ? ((int)t.TotalHours) + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00")
            : ((int)t.TotalMinutes) + ":" + t.Seconds.ToString("00");

    /// <summary>The bar's content root, for snapshots.</summary>
    public FrameworkElement Visual => Root;

    private void OnPause(object sender, RoutedEventArgs e) => PauseClicked?.Invoke(this, EventArgs.Empty);

    private void OnStop(object sender, RoutedEventArgs e) => StopClicked?.Invoke(this, EventArgs.Empty);

    private void OnDiscard(object sender, RoutedEventArgs e) => DiscardClicked?.Invoke(this, EventArgs.Empty);
}
