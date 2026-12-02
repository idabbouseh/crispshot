using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;
using CrispShot.Core.Geometry;
using CrispShot.Features.Settings;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.Features.Guides;

/// <summary>
/// The bar shown while a guide is being recorded: "Guide · N steps", the title of the step just
/// captured, Add step (with its shortcut), Add note, Undo last, Pause or Resume, Finish. It never
/// takes focus, so the app being documented keeps it; it can be dragged anywhere and is excluded
/// from captures.
/// </summary>
internal partial class GuideHud : Window
{
    public static readonly TimeSpan FlashTime = TimeSpan.FromSeconds(4);

    private readonly DispatcherTimer _flashTimer;
    private string _idleDetail = "Recording";
    private bool _paused;

    /// <param name="shortcut">The Add step shortcut for display ("Ctrl+Alt+PrtScn"), or null.</param>
    public GuideHud(string? shortcut)
    {
        InitializeComponent();
        ThemeManager.ApplyWindowChrome(this);
        if (!string.IsNullOrEmpty(shortcut))
        {
            ShortcutHost.Content = Ui.KeyCaps(shortcut!);
            AddStepButton.ToolTip = "Capture a step now (" + shortcut + ")";
            AutomationProperties.SetHelpText(AddStepButton, "Shortcut " + shortcut);
        }
        else
        {
            AddStepButton.ToolTip = "Capture a step now";
        }
        _flashTimer = new DispatcherTimer { Interval = FlashTime };
        _flashTimer.Tick += (_, _) =>
        {
            _flashTimer.Stop();
            DetailText.Text = _idleDetail;
        };
        Root.MouseLeftButtonDown += OnDragStart;
        Closed += (_, _) => _flashTimer.Stop();
    }

    public event EventHandler? AddStepClicked;
    public event EventHandler? AddNoteClicked;
    public event EventHandler? UndoClicked;
    public event EventHandler? PauseClicked;
    public event EventHandler? FinishClicked;

    /// <summary>The bar's content, for snapshots.</summary>
    public FrameworkElement Visual => Root;

    /// <summary>The count and detail lines as shown, for tests.</summary>
    public string CountLine => CountText.Text;
    public string DetailLine => DetailText.Text;

    /// <summary>The status area (not a button), where a click does nothing but start a drag.</summary>
    public FrameworkElement StatusArea => StatusPanel;

    public void SetState(int steps, bool paused, bool capturesClicks, bool canUndo)
    {
        CountText.Text = "Guide · " + steps + (steps == 1 ? " step" : " steps");
        _idleDetail = paused ? "Paused" : capturesClicks ? "Recording · every click is a step" : "Recording";
        // Pausing or resuming says so at once, over a step title still being shown.
        if (paused != _paused) _flashTimer.Stop();
        _paused = paused;
        if (!_flashTimer.IsEnabled) DetailText.Text = _idleDetail;
        PauseIcon.Text = paused ? Glyphs.Play : Glyphs.Pause;
        PauseText.Text = paused ? "Resume" : "Pause";
        AutomationProperties.SetName(PauseButton, PauseText.Text);
        PauseButton.ToolTip = paused ? "Continue recording" : "Stop capturing for now";
        AddStepButton.IsEnabled = !paused;
        UndoButton.IsEnabled = canUndo;
        Dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, paused ? "TextTertiaryBrush" : "DangerBrush");
    }

    /// <summary>Shows <paramref name="text"/> (a step title, plain) on the detail line for a few seconds.</summary>
    public void Flash(string text)
    {
        DetailText.Text = text;
        _flashTimer.Stop();
        _flashTimer.Start();
    }

    /// <summary>Shows the bar at the top centre of <paramref name="monitor"/>'s work area.</summary>
    /// <param name="excludeFromCapture">False only for self-test screenshots of the bar.</param>
    public void ShowOn(MonitorInfo monitor, bool excludeFromCapture = true)
    {
        WindowUtil.MakeNoActivate(this);
        if (excludeFromCapture && !WindowUtil.ExcludeFromCapture(this))
            Log.Info("The guide bar is hidden around each capture instead.");
        // Measure in DIPs, then place in the monitor's physical pixels.
        Root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        int width = WindowUtil.ToPhysical(Root.DesiredSize.Width, monitor.Scale);
        var work = monitor.WorkArea;
        var at = new PointI(work.X + Math.Max(0, (work.Width - width) / 2), work.Y + WindowUtil.ToPhysical(12, monitor.Scale));
        WindowUtil.MovePhysical(this, at, topmost: true);
        Show();
        WindowUtil.MovePhysical(this, at, topmost: true);
    }

    private void OnDragStart(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // The button was released before the drag started.
        }
    }

    private void OnAddStep(object sender, RoutedEventArgs e) => AddStepClicked?.Invoke(this, EventArgs.Empty);

    private void OnAddNote(object sender, RoutedEventArgs e) => AddNoteClicked?.Invoke(this, EventArgs.Empty);

    private void OnUndo(object sender, RoutedEventArgs e) => UndoClicked?.Invoke(this, EventArgs.Empty);

    private void OnPause(object sender, RoutedEventArgs e) => PauseClicked?.Invoke(this, EventArgs.Empty);

    private void OnFinish(object sender, RoutedEventArgs e) => FinishClicked?.Invoke(this, EventArgs.Empty);
}
