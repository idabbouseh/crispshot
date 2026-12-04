using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CrispShot.Core.Geometry;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Settings;

/// <summary>First-run flyout above the notification area: the default shortcuts, where the icon
/// lives, and the Start with Windows switch.</summary>
internal sealed class WelcomeFlyout : Window
{
    private const double EdgeMarginDip = 12;

    private readonly AppServices _services;
    private readonly CheckBox _autostart;
    private bool _loading;

    public WelcomeFlyout(AppServices services, Action openSettings)
    {
        _services = services;
        Title = "Welcome to " + AppInfo.Name;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // Rough DIP placement for the first frame; ShowNearTray corrects it in physical pixels.
        var work = SystemParameters.WorkArea;
        Left = work.Right - 400;
        Top = work.Bottom - 480;

        var body = new StackPanel { Width = 360 };

        var header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        titles.Children.Add(Ui.Text(AppInfo.Name + " is ready", "SubtitleTextStyle"));
        var lead = Ui.Text("It runs in the notification area of the taskbar. These shortcuts work in every app:", "BodySecondaryTextStyle");
        lead.Margin = new Thickness(0, 4, 0, 0);
        titles.Children.Add(lead);
        header.Children.Add(titles);
        var close = new Button { Content = Glyphs.Close, ToolTip = "Close", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, -4, -4, 0) };
        close.SetResourceReference(StyleProperty, "IconButtonStyle");
        AutomationProperties.SetName(close, "Close");
        close.Click += (_, _) => Close();
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        body.Children.Add(header);

        var shortcuts = new StackPanel();
        foreach (var action in services.Actions.Where(a => a.AllowHotkey && !string.IsNullOrEmpty(a.DefaultHotkey)))
        {
            string keys = services.GetHotkey(action.Id)?.ToDisplayString() ?? "";
            UIElement value = keys.Length > 0 ? Ui.KeyCaps(keys) : Ui.Text("Not set", "CaptionSecondaryTextStyle");
            var row = Ui.Row(action.Title, "", value, action.Glyph);
            row.Margin = new Thickness(0, 2, 0, 2);
            shortcuts.Children.Add(row);
        }
        var shortcutCard = Ui.Card(shortcuts);
        shortcutCard.Padding = new Thickness(12, 8, 12, 8);
        shortcutCard.Margin = new Thickness(0, 0, 0, 12);
        body.Children.Add(shortcutCard);

        var tip = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        tip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var tipIcon = Ui.Icon(Glyphs.Info, "InfoBrush");
        tipIcon.Margin = new Thickness(0, 2, 12, 0);
        tipIcon.VerticalAlignment = VerticalAlignment.Top;
        tip.Children.Add(tipIcon);
        var tipText = Ui.Text("Tip: if the icon is hidden, select the arrow next to the clock and drag the " + AppInfo.Name +
                              " icon onto the taskbar so it is always one click away.", "CaptionSecondaryTextStyle");
        Grid.SetColumn(tipText, 1);
        tip.Children.Add(tipText);
        body.Children.Add(tip);

        _autostart = Ui.Switch("Start with Windows");
        _autostart.Checked += (_, _) => SetAutostart(true);
        _autostart.Unchecked += (_, _) => SetAutostart(false);
        var autostartRow = Ui.Row("Start with Windows", "Keep " + AppInfo.Name + " ready after you sign in.", _autostart);
        autostartRow.Margin = new Thickness(0, 0, 0, 16);
        body.Children.Add(autostartRow);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var settings = Ui.Button("Open settings");
        settings.Margin = new Thickness(0, 0, 8, 0);
        settings.Click += (_, _) =>
        {
            Close();
            openSettings();
        };
        var done = Ui.Button("Got it", null, "AccentButtonStyle");
        done.IsDefault = true;
        done.MinWidth = 96;
        done.Click += (_, _) => Close();
        buttons.Children.Add(settings);
        buttons.Children.Add(done);
        body.Children.Add(buttons);

        var root = new Border { Child = body, RenderTransform = new TranslateTransform() };
        root.SetResourceReference(StyleProperty, "FlyoutStyle");
        Content = root;

        ThemeManager.ApplyWindowChrome(this, isFlyout: true);
        RefreshAutostart();
        _services.Store.Changed += OnSettingsChanged;
        Closed += (_, _) => _services.Store.Changed -= OnSettingsChanged;
        Loaded += (_, _) => done.Focus();
    }

    internal CheckBox AutostartSwitch => _autostart;

    /// <summary>Shows the flyout at the bottom-right of the primary monitor's work area.</summary>
    public void ShowNearTray()
    {
        bool animate = !_services.IsSelfTest && SystemParameters.ClientAreaAnimation;
        if (animate) Opacity = 0;
        Show();
        try
        {
            PlaceNearTray();
        }
        catch (Exception ex)
        {
            Log.Warn("Could not place the welcome flyout near the tray.", ex);
        }
        if (animate) AnimateIn();
        else Opacity = 1;
        Activate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private void PlaceNearTray()
    {
        var work = Monitors.Primary.WorkArea;
        // Twice: moving onto a monitor with another DPI makes WPF resize the window once.
        for (int pass = 0; pass < 2; pass++)
        {
            UpdateLayout();
            var bounds = WindowUtil.GetBoundsPhysical(this);
            int margin = WindowUtil.ToPhysical(EdgeMarginDip, WindowUtil.GetScale(this));
            var target = new RectI(work.Right - bounds.Width - margin, work.Bottom - bounds.Height - margin, bounds.Width, bounds.Height);
            if (target.X == bounds.X && target.Y == bounds.Y) break;
            WindowUtil.SetBoundsPhysical(this, target, topmost: true);
        }
    }

    private void AnimateIn()
    {
        var duration = TryFindResource("NormalDuration") is Duration d ? d : new Duration(TimeSpan.FromMilliseconds(160));
        var ease = TryFindResource("StandardEase") as IEasingFunction;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        if (Content is FrameworkElement { RenderTransform: TranslateTransform slide })
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, duration) { EasingFunction = ease });
    }

    private void SetAutostart(bool enabled)
    {
        if (_loading) return;
        _services.Guard("Changing Start with Windows", () =>
        {
            _services.Settings.General.StartWithWindows = enabled;
            // The shell writes the Run value on Store.Changed (never in the self-test).
            _services.Store.Save();
        });
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => RefreshAutostart();

    private void RefreshAutostart()
    {
        _loading = true;
        try
        {
            if (_services.IsSelfTest)
            {
                _autostart.IsChecked = _services.Settings.General.StartWithWindows;
                return;
            }
            // The Store package's startup task can be locked by Windows settings or policy.
            var toggle = Autostart.Toggle;
            _autostart.IsChecked = toggle.IsOn;
            _autostart.IsEnabled = toggle.CanChange;
            _autostart.ToolTip = toggle.Explanation;
        }
        finally
        {
            _loading = false;
        }
    }
}
