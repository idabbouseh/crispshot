using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CrispShot.Core.Imaging;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Toast;

/// <summary>
/// A small card at the bottom-right of the work area (PLAN 5.3): a preview with actions that
/// appear on hover, a title and a detail line. Never takes focus and never appears in captures.
/// The content is set by <see cref="ToastService"/>; this class only knows how to look and behave.
/// </summary>
public partial class ToastWindow : Window
{
    /// <summary>Largest thumbnail, in device-independent pixels.</summary>
    public const double ThumbnailMaxWidth = 260;
    public const double ThumbnailMaxHeight = 160;

    private readonly DispatcherTimer _timer;
    private int _pauses;
    private bool _hoverActions;
    private bool _hovered;
    private Point _pressPoint;
    private bool _pressed;

    internal ToastWindow()
    {
        InitializeComponent();
        Title = AppInfo.Name + " preview";
        ThemeManager.ApplyWindowChrome(this, isFlyout: true);
        CloseButton.Content = Glyphs.Close;
        CloseButton.Click += (_, _) => Close();
        _timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Close();
        };
        MouseEnter += (_, _) => SetHover(true);
        MouseLeave += (_, _) => SetHover(false);
        // ClipToBounds clips square: round the thumbnail's corners to match the preview's radius.
        Preview.SizeChanged += (_, e) =>
        {
            double r = Preview.CornerRadius.TopLeft;
            Preview.Clip = new RectangleGeometry(new Rect(e.NewSize), r, r);
        };
        Preview.MouseLeftButtonDown += OnPreviewDown;
        Preview.MouseMove += OnPreviewMove;
        Preview.MouseLeftButtonUp += OnPreviewUp;
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>Raised when the preview is clicked (not dragged).</summary>
    internal event EventHandler? PreviewClicked;

    /// <summary>Supplies the file to drag out of the preview; null disables dragging.</summary>
    internal Func<string?>? DragFile { get; set; }

    /// <summary>The monitor the toast is stacked on.</summary>
    internal MonitorInfo? Monitor { get; set; }

    /// <summary>How long the toast stays when not hovered.</summary>
    internal TimeSpan CloseAfter { get; set; } = TimeSpan.FromSeconds(5);

    internal bool IsHovered => _hovered;

    internal bool ActionsVisible => ActionBar.Visibility == Visibility.Visible;

    internal FrameworkElement Card => Root;

    /// <summary>Shows a thumbnail fitted into 260 × 160, or a large glyph when there is none.</summary>
    internal void SetPreview(PixelBuffer? image, string glyph)
    {
        Preview.Visibility = Visibility.Visible;
        if (image != null)
        {
            var fit = ImageOps.FitWithin(image.Size, (int)ThumbnailMaxWidth, (int)ThumbnailMaxHeight);
            Thumbnail.Source = ImageCodec.ToBitmapSource(image);
            Thumbnail.Width = fit.Width;
            Thumbnail.Height = fit.Height;
            // Small images are shown at their size; nearest neighbour keeps them crisp when the
            // monitor scale enlarges them.
            RenderOptions.SetBitmapScalingMode(Thumbnail, fit.Width >= image.Width ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            Thumbnail.Visibility = Visibility.Visible;
            PreviewGlyph.Visibility = Visibility.Collapsed;
            Preview.MinHeight = Math.Min(ThumbnailMaxHeight, Math.Max(64, fit.Height));
        }
        else
        {
            Thumbnail.Source = null;
            Thumbnail.Visibility = Visibility.Collapsed;
            PreviewGlyph.Text = glyph;
            PreviewGlyph.Visibility = Visibility.Visible;
            // Tall enough that the glyph stays clear of the action bar that appears on hover.
            Preview.MinHeight = 128;
        }
    }

    /// <summary>What a click on the preview does (self-test; the runner cannot click).</summary>
    internal void ClickPreview() => PreviewClicked?.Invoke(this, EventArgs.Empty);

    internal void HidePreview() => Preview.Visibility = Visibility.Collapsed;

    internal void SetText(string title, string detail)
    {
        TitleText.Text = title;
        DetailText.Text = detail;
        DetailText.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        // Messages wrap; capture and file toasts keep to one line.
        bool oneLine = Preview.Visibility == Visibility.Visible;
        TitleText.TextWrapping = oneLine ? TextWrapping.NoWrap : TextWrapping.Wrap;
        DetailText.TextWrapping = Preview.Visibility == Visibility.Visible ? TextWrapping.NoWrap : TextWrapping.Wrap;
        DetailText.TextTrimming = Preview.Visibility == Visibility.Visible ? TextTrimming.CharacterEllipsis : TextTrimming.None;
    }

    internal void SetDetail(string detail)
    {
        DetailText.Text = detail;
        DetailText.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void SetStatus(ToastKind kind)
    {
        StatusGlyph.Visibility = Visibility.Visible;
        switch (kind)
        {
            case ToastKind.Success:
                StatusGlyph.Text = Glyphs.Completed;
                StatusGlyph.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
                break;
            case ToastKind.Warning:
                StatusGlyph.Text = Glyphs.Warning;
                StatusGlyph.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
                break;
            case ToastKind.Error:
                StatusGlyph.Text = Glyphs.Error;
                StatusGlyph.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                break;
            default:
                StatusGlyph.Text = Glyphs.Info;
                StatusGlyph.SetResourceReference(TextBlock.ForegroundProperty, "InfoBrush");
                break;
        }
    }

    /// <summary>Message toasts show their close button all the time; preview toasts show actions on hover.</summary>
    internal void ShowCloseButton() => CloseButton.Visibility = Visibility.Visible;

    internal Button AddAction(string glyph, string name, Action run)
    {
        var button = new Button { Content = glyph, ToolTip = name };
        button.SetResourceReference(StyleProperty, "IconButtonStyle");
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => run();
        Actions.Children.Add(button);
        _hoverActions = true;
        return button;
    }

    /// <summary>Hover reveals the actions and pauses the close timer. Public to self-tests so the
    /// hover state can be snapshot without a mouse.</summary>
    internal void SetHover(bool hovered)
    {
        if (_hovered == hovered) return;
        _hovered = hovered;
        if (_hoverActions) ActionBar.Visibility = hovered ? Visibility.Visible : Visibility.Collapsed;
        if (hovered) Pause();
        else Resume();
    }

    /// <summary>Stops the close timer until a matching <see cref="Resume"/> (hover, dialogs, drags).</summary>
    internal void Pause()
    {
        _pauses++;
        _timer.Stop();
    }

    internal void Resume()
    {
        if (_pauses > 0) _pauses--;
        if (_pauses == 0 && IsVisible) RestartTimer();
    }

    internal void RestartTimer()
    {
        _timer.Stop();
        if (_pauses > 0) return;
        _timer.Interval = CloseAfter;
        _timer.Start();
    }

    internal bool TimerRunning => _timer.IsEnabled;

    /// <summary>The card's size in device-independent pixels.</summary>
    internal Size MeasureCard()
    {
        Root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Root.DesiredSize;
    }

    /// <summary>Fades and slides the content in (the card itself appears at once, so a window
    /// without a backdrop never flashes an empty frame).</summary>
    internal void PlayEntrance()
    {
        var duration = (Duration)FindResource("NormalDuration");
        var ease = FindResource("StandardEase") as IEasingFunction;
        Body.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, duration) { EasingFunction = ease });
    }

    private void OnPreviewDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = true;
        _pressPoint = e.GetPosition(Preview);
        Preview.CaptureMouse();
        e.Handled = true;
    }

    private void OnPreviewMove(object sender, MouseEventArgs e)
    {
        if (!_pressed || e.LeftButton != MouseButtonState.Pressed || DragFile == null) return;
        var p = e.GetPosition(Preview);
        if (Math.Abs(p.X - _pressPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _pressPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        _pressed = false;
        Preview.ReleaseMouseCapture();
        Pause();
        try
        {
            string? file = DragFile();
            if (file == null) return;
            var data = new DataObject(DataFormats.FileDrop, new[] { file });
            var effect = DragDrop.DoDragDrop(Preview, data, DragDropEffects.Copy);
            Log.Info("Dragged the capture out of the preview (" + effect + ").");
        }
        catch (Exception ex)
        {
            Log.Warn("Dragging the capture out failed.", ex);
        }
        finally
        {
            Resume();
        }
    }

    private void OnPreviewUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        Preview.ReleaseMouseCapture();
        e.Handled = true;
        PreviewClicked?.Invoke(this, EventArgs.Empty);
    }
}
