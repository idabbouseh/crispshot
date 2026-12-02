using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CrispShot.Core.Guides;
using CrispShot.Core.Settings;
using CrispShot.Features.Settings;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Guides;

/// <summary>
/// The small window before a guide starts (GUIDE-BUILDER flow 1): title, mode, what each step
/// captures, and the automatic-capture switch, which starts off every time.
/// </summary>
internal sealed class GuideStartPanel : FluentWindow
{
    public const string ClickSwitchText = "Capture a step on every mouse click";
    public const string ClickPrivacyText = "While this guide is being recorded, " + AppInfo.Name + " sees mouse clicks. It never sees typing.";

    private readonly TextBox _title;
    private readonly RadioButton _howTo;
    private readonly RadioButton _evidence;
    private readonly RadioButton _window;
    private readonly RadioButton _screen;
    private readonly RadioButton _region;
    private readonly CheckBox _clicks;

    /// <param name="shortcut">The Add step shortcut for display, or null.</param>
    public GuideStartPanel(string? shortcut, GuideSettings? defaults = null)
    {
        Title = "New guide";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new StackPanel { Margin = new Thickness(24, 4, 24, 24) };
        var intro = Ui.Text("Record a task step by step. Each step is a screenshot with a click marker and a title written for you" +
            (string.IsNullOrEmpty(shortcut) ? "." : "; add one with Add step or " + shortcut + "."), "BodySecondaryTextStyle");
        intro.Margin = new Thickness(0, 0, 0, 16);
        root.Children.Add(intro);

        root.Children.Add(Label("Title"));
        _title = new TextBox { Margin = new Thickness(0, 0, 0, 16) };
        TextBoxHelper.SetPlaceholder(_title, "Untitled guide");
        AutomationProperties.SetName(_title, "Title");
        root.Children.Add(_title);

        root.Children.Add(Label("Mode"));
        _howTo = Segment("How-to", "mode", true);
        _evidence = Segment("Test evidence", "mode", false);
        var modes = new StackPanel { Orientation = Orientation.Horizontal };
        modes.Children.Add(_howTo);
        modes.Children.Add(_evidence);
        var segmented = new Border { Child = modes, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16) };
        segmented.SetResourceReference(StyleProperty, "SegmentedPanelStyle");
        AutomationProperties.SetName(modes, "Mode");
        root.Children.Add(segmented);

        root.Children.Add(Label("Each step captures"));
        _window = Choice("The active window", true);
        _screen = Choice("The full screen of the monitor under the pointer", false);
        _region = Choice("A region I choose now", false);
        foreach (var r in new[] { _window, _screen, _region }) root.Children.Add(r);

        var clickRow = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        clickRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        clickRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var clickText = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        clickText.Children.Add(Ui.Text(ClickSwitchText, "BodyTextStyle"));
        clickText.Children.Add(Ui.Text(ClickPrivacyText, "CaptionSecondaryTextStyle"));
        clickRow.Children.Add(clickText);
        _clicks = Ui.Switch(ClickSwitchText);
        _clicks.IsChecked = false;
        AutomationProperties.SetHelpText(_clicks, ClickPrivacyText);
        Grid.SetColumn(_clicks, 1);
        clickRow.Children.Add(_clicks);
        root.Children.Add(Ui.Card(clickRow));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
        StartButton = Ui.Button("Start", null, "AccentButtonStyle");
        StartButton.IsDefault = true;
        StartButton.MinWidth = 96;
        StartButton.Margin = new Thickness(0, 0, 8, 0);
        StartButton.Click += (_, _) => ErrorGuard.Run("Starting the guide", Start);
        var cancel = Ui.Button("Cancel");
        cancel.IsCancel = true;
        cancel.MinWidth = 96;
        buttons.Children.Add(StartButton);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        Content = root;
        Loaded += (_, _) => _title.Focus();
        if (defaults != null)
        {
            _evidence.IsChecked = defaults.DefaultMode == GuideMode.TestEvidence;
            _howTo.IsChecked = !_evidence.IsChecked;
            _screen.IsChecked = defaults.DefaultScope == GuideStepScope.FullScreen;
            _region.IsChecked = defaults.DefaultScope == GuideStepScope.Region;
            _window.IsChecked = defaults.DefaultScope == GuideStepScope.ActiveWindow;
        }
    }

    /// <summary>Raised when the user chooses Start, after the panel closed.</summary>
    public event Action<GuideStartOptions>? Started;

    public Button StartButton { get; }

    /// <summary>The choices as they stand.</summary>
    public GuideStartOptions Options => new GuideStartOptions
    {
        Title = _title.Text.Trim(),
        Mode = _evidence.IsChecked == true ? GuideMode.TestEvidence : GuideMode.HowTo,
        Scope = _screen.IsChecked == true ? StepScope.FullScreen : _region.IsChecked == true ? StepScope.Region : StepScope.ActiveWindow,
        CaptureClicks = _clicks.IsChecked == true,
    };

    private void Start()
    {
        var options = Options;
        Close();
        Started?.Invoke(options);
    }

    private static TextBlock Label(string text)
    {
        var label = Ui.Text(text, "BodyStrongTextStyle");
        label.Margin = new Thickness(0, 0, 0, 6);
        return label;
    }

    private static RadioButton Segment(string text, string group, bool isChecked)
    {
        var r = new RadioButton { Content = text, GroupName = group, IsChecked = isChecked };
        r.SetResourceReference(StyleProperty, "SegmentedRadioButtonStyle");
        AutomationProperties.SetName(r, text);
        return r;
    }

    private static RadioButton Choice(string text, bool isChecked)
    {
        var r = new RadioButton { Content = text, GroupName = "scope", IsChecked = isChecked, Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetName(r, text);
        return r;
    }
}

/// <summary>Asks for the text of a note (a step without a screenshot).</summary>
internal sealed class GuideNoteWindow : FluentWindow
{
    private readonly TextBox _text;

    public GuideNoteWindow()
    {
        Title = "Add note";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;

        var root = new StackPanel { Margin = new Thickness(24, 4, 24, 24) };
        root.Children.Add(Ui.Text("A note is a step with text only, for example a hint or a check to make.", "BodySecondaryTextStyle"));
        _text = new TextBox { Margin = new Thickness(0, 12, 0, 0) };
        TextBoxHelper.SetPlaceholder(_text, "Note");
        AutomationProperties.SetName(_text, "Note");
        root.Children.Add(_text);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
        var add = Ui.Button("Add note", null, "AccentButtonStyle");
        add.IsDefault = true;
        add.MinWidth = 96;
        add.Margin = new Thickness(0, 0, 8, 0);
        add.Click += (_, _) =>
        {
            string text = _text.Text.Trim();
            Close();
            if (text.Length > 0) Added?.Invoke(text);
        };
        var cancel = Ui.Button("Cancel");
        cancel.IsCancel = true;
        cancel.MinWidth = 96;
        buttons.Children.Add(add);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => _text.Focus();
    }

    public event Action<string>? Added;
}
